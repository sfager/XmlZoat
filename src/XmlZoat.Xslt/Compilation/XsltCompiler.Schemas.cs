using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;

namespace XmlZoat.Xslt.Compilation;

internal sealed partial class XsltCompiler
{
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

    private readonly List<IImportedSchema> _importedSchemas = new();
    private readonly Dictionary<string, IImportedSchema> _schemasByLocation = new(StringComparer.Ordinal);
    private SchemaSetProvider? _hostSchemas;

    /// <summary>
    /// Makes the schema components of the <c>xsl:import-schema</c> declarations available to the whole stylesheet (XSLT 2.0 §3.14): a schema comes from
    /// an <c>xs:schema</c> child, from the host's <see cref="XsltOptions.Schemas"/>, or from <c>schema-location</c> through the resolver. "If two
    /// xsl:import-schema declarations specify the same namespace, or if both specify no namespace, then only the one with highest import precedence is
    /// used", and all of those at that precedence.
    /// A declaration that finds no schema is reported as XTSE0220, which the specification defines for a schema that is not valid rather than a missing one.
    /// </summary>
    private void ImportSchemas()
    {
        var declarations = new List<XslElement>();
        var highest = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (XslElement declaration in _declarations)
        {
            if (declaration.IsXslNamed("import-schema") && !IsXslt10(declaration))
            {
                // Every declaration is checked, including one that a higher precedence then leaves unused.
                CheckImportSchema(declaration);
                declarations.Add(declaration);
                if (NamespaceImportedBy(declaration) is { } key && (!highest.TryGetValue(key, out int precedence) || precedence < declaration.Precedence))
                {
                    highest[key] = declaration.Precedence;
                }
            }
        }

        foreach (XslElement declaration in declarations)
        {
            if (NamespaceImportedBy(declaration) is not { } key || declaration.Precedence == highest[key])
            {
                ImportSchema(declaration);
            }
        }
    }

    /// <summary>
    /// The namespace a declaration specifies: its <c>namespace</c> attribute, or else the target namespace of its schema child; empty for none. Null for
    /// a declaration with only <c>schema-location</c>: it is used whatever its precedence, because a document with a target namespace is accepted from it,
    /// so two such declarations may well be of different namespaces.
    /// </summary>
    private static string? NamespaceImportedBy(XslElement declaration)
    {
        if (declaration.Attr("namespace") is { } ns)
        {
            return ns.Trim();
        }

        foreach (XslNode child in declaration.Children)
        {
            if (child is XslElement { NamespaceUri: XsdNamespace, LocalName: "schema" } schema)
            {
                return schema.Attr("targetNamespace") ?? string.Empty;
            }
        }

        return declaration.Attr("schema-location") is null ? string.Empty : null;
    }

    /// <summary>The static errors of the form of a declaration (XSLT 2.0 §3.14); returns its <c>xs:schema</c> child, if it has one.</summary>
    private static XslElement? CheckImportSchema(XslElement declaration)
    {
        XslElement? inline = null;
        foreach (XslNode child in declaration.Children)
        {
            if (child is XslElement { NamespaceUri: XsdNamespace, LocalName: "schema" } schema && inline is null)
            {
                inline = schema;
            }
            else
            {
                throw XsltErrors.Error("XTSE0010", "xsl:import-schema can contain only one xs:schema element.");
            }
        }

        if (inline is not null && declaration.Attr("schema-location") is not null)
        {
            throw XsltErrors.Error("XTSE0215", "xsl:import-schema has both a schema-location attribute and an xs:schema child.");
        }

        if (inline is not null && declaration.Attr("namespace") is { } ns && (inline.Attr("targetNamespace") ?? string.Empty) != ns.Trim())
        {
            throw XsltErrors.Error("XTSE0215", "The xs:schema child of xsl:import-schema has a different target namespace from the namespace attribute (the code is the one import-schema-154 expects).");
        }

        return inline;
    }

    private void ImportSchema(XslElement declaration)
    {
        string? ns = declaration.Attr("namespace");
        string? location = declaration.Attr("schema-location");
        XslElement? inline = CheckImportSchema(declaration);
        IReadOnlyList<IImportedSchema> found;
        if (inline is not null)
        {
            found = new[] { Wrap(() => SchemaSet.Parse(SerializeSchema(inline), SchemaVersion.Xsd11, declaration.BaseUri, _resolver)) };
        }
        else
        {
            string? absolute = null;
            if (location is not null)
            {
                string baseUri = declaration.BaseUri ?? string.Empty;
                absolute = UriResolver.IsAbsolute(location.Trim()) ? location.Trim() : UriResolver.Resolve(location.Trim(), baseUri);
            }

            // A host set compiled from the document the declaration names is that schema, so the types of nodes it validated are the ones the stylesheet sees;
            // failing that the namespace picks the host sets, and last the document is compiled.
            // A URI of another scheme than file: is no path: the resolver is given it as it is.
            bool notAFile = absolute is not null && Uri.TryCreate(absolute, UriKind.Absolute, out Uri? uri) && !uri.IsFile;
            found = absolute is not null && !notAFile && _hostSchemas is not null ? _hostSchemas.ImportFromLocation(LocalPathOf(absolute)) : Array.Empty<IImportedSchema>();
            if (found.Count == 0 && _hostSchemas is not null && (ns is not null || location is null))
            {
                found = _hostSchemas.Import(ns?.Trim() ?? string.Empty, Array.Empty<string>(), declaration.BaseUri);
            }

            if (found.Count == 0 && location is not null)
            {
                string documentLocation = absolute!;
                if (!_schemasByLocation.TryGetValue(documentLocation, out IImportedSchema? loaded))
                {
                    loaded = notAFile
                        ? Wrap(() => SchemaSet.CompileFromUris(new[] { documentLocation }, _resolver)
                            ?? throw XsltErrors.Error("XTSE0220", "No schema could be read from '" + documentLocation + "'."))
                        : Wrap(() => SchemaSet.Compile(new[] { LocalPathOf(documentLocation) }, _resolver, SchemaVersion.Xsd11));
                    _schemasByLocation[documentLocation] = loaded;
                }

                found = new[] { loaded };
            }
        }

        if (found.Count == 0 && ns is not null && ns.Trim() == XslNamespaces.Xml)
        {
            // The attribute declarations of the XML namespace are supplied by the processor, so importing the namespace needs no document.
            found = new[] { _xmlNamespaceSchema ??= Wrap(() => SchemaSet.Parse(XmlNamespaceSchema, SchemaVersion.Xsd11, null, _resolver)) };
        }

        if (found.Count == 0 && location is null && inline is null)
        {
            // A namespace or nothing is only a hint: a stylesheet that uses no component of it still runs (inferred from the suite, not read from the specification).
            return;
        }

        if (found.Count == 0)
        {
            throw XsltErrors.Error("XTSE0220", "No schema was found for xsl:import-schema" + (ns is null ? "." : " of the namespace '" + ns + "'."));
        }

        foreach (IImportedSchema schema in found)
        {
            if (!_importedSchemas.Contains(schema))
            {
                _importedSchemas.Add(schema);
            }
        }
    }

    /// <summary>SchemaSet.Compile takes a path and gives the resolver a file: URI, so a file: URI is turned back into a path.</summary>
    private static string LocalPathOf(string absoluteUri) =>
        Uri.TryCreate(absoluteUri, UriKind.Absolute, out Uri? uri) && uri.IsFile ? uri.LocalPath : absoluteUri;

    private static ImportedSchema Wrap(Func<SchemaSet> compile)
    {
        try
        {
            return new ImportedSchema(compile());
        }
        catch (XmlZoatStaticException e)
        {
            throw XsltErrors.Error("XTSE0220", "The schema cannot be used: " + e.Message);
        }
    }

    /// <summary>The text of an <c>xs:schema</c> element of the stylesheet, as a standalone document.</summary>
    private static string SerializeSchema(XslElement element)
    {
        var text = new StringBuilder();
        Write(element, text);
        return text.ToString();
    }

    private static void Write(XslElement element, StringBuilder text)
    {
        string name = element.Prefix.Length > 0 ? element.Prefix + ":" + element.LocalName : element.LocalName;
        text.Append('<').Append(name);
        foreach (KeyValuePair<string, string> ns in element.Namespaces)
        {
            if (ns.Key != "xml")
            {
                text.Append(' ').Append(ns.Key.Length > 0 ? "xmlns:" + ns.Key : "xmlns").Append("=\"").Append(Escape(ns.Value)).Append('"');
            }
        }

        foreach (XslAttribute attribute in element.Attributes)
        {
            string attributeName = attribute.Prefix.Length > 0 ? attribute.Prefix + ":" + attribute.LocalName : attribute.LocalName;
            text.Append(' ').Append(attributeName).Append("=\"").Append(Escape(attribute.Value)).Append('"');
        }

        text.Append('>');
        foreach (XslNode child in element.Children)
        {
            if (child is XslElement childElement)
            {
                Write(childElement, text);
            }
            else if (child is XslText content)
            {
                text.Append(Escape(content.Text));
            }
        }

        text.Append("</").Append(name).Append('>');
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private ImportedSchema? _xmlNamespaceSchema;

    /// <summary>The attributes the XML namespace defines: xml:lang (which also allows the empty string), xml:space, xml:base and xml:id.</summary>
    private const string XmlNamespaceSchema =
        "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"http://www.w3.org/XML/1998/namespace\">" +
        "<xs:attribute name=\"lang\"><xs:simpleType><xs:union memberTypes=\"xs:language\"><xs:simpleType><xs:restriction base=\"xs:string\"><xs:enumeration value=\"\"/></xs:restriction></xs:simpleType></xs:union></xs:simpleType></xs:attribute>" +
        "<xs:attribute name=\"space\"><xs:simpleType><xs:restriction base=\"xs:NCName\"><xs:enumeration value=\"default\"/><xs:enumeration value=\"preserve\"/></xs:restriction></xs:simpleType></xs:attribute>" +
        "<xs:attribute name=\"base\" type=\"xs:anyURI\"/>" +
        "<xs:attribute name=\"id\" type=\"xs:ID\"/>" +
        "</xs:schema>";
}
