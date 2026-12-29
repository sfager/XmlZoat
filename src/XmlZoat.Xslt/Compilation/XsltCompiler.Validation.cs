using System;
using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

/// <summary>Validation of constructed nodes (XSLT 2.0 §19.2): the <c>validation</c> and <c>type</c> attributes and <c>default-validation</c>.</summary>
internal sealed partial class XsltCompiler
{
    /// <summary>The <c>default-validation</c> of the principal module: what an instruction with no <c>validation</c> attribute does.</summary>
    private string _defaultValidation = "strip";

    /// <summary>What the <c>validation</c> and <c>type</c> attributes of one instruction ask for.</summary>
    private sealed class ValidationSpec
    {
        public ValidationSpec(string mode, string? typeNamespace, string? typeLocal)
        {
            Mode = mode;
            TypeNamespace = typeNamespace;
            TypeLocal = typeLocal;
        }

        /// <summary>One of <c>strip</c>, <c>preserve</c>, <c>strict</c> and <c>lax</c>.</summary>
        public string Mode { get; }

        public string? TypeNamespace { get; }

        public string? TypeLocal { get; }

        /// <summary>Whether the nodes are checked against a schema.</summary>
        public bool Validates => TypeLocal is not null || Mode is "strict" or "lax";

        /// <summary>Whether the instruction builds nodes without annotations: for <c>strip</c>, and for the instructions whose nodes are annotated by validation afterwards.</summary>
        public bool Strip => Mode != "preserve";
    }

    /// <summary>Reads the <c>default-validation</c> attribute of the principal module and sets how nodes are built when no instruction says otherwise.</summary>
    private void ReadDefaultValidation(XslElement root)
    {
        string? value = root.Attr("default-validation")?.Trim();
        if (value is null)
        {
            return;
        }

        if (value is not ("preserve" or "strip"))
        {
            // validation-0110 expects XTSE0020 for "strict"; "lax" is refused on the same footing (inferred from the suite, not read from the specification).
            throw XsltErrors.Error("XTSE0020", "'" + value + "' is not a value of the default-validation attribute.");
        }

        _defaultValidation = value;
        _settings = WithStrip(_settings, value != "preserve");
    }

    /// <summary>Reads the <c>validation</c> and <c>type</c> attributes of an instruction, or the <c>xsl:validation</c> and <c>xsl:type</c> attributes of a literal result element.</summary>
    private ValidationSpec ReadValidation(XslElement element, bool literal)
    {
        string? validation = (literal ? element.AttrInXsl("validation") : element.Attr("validation"))?.Trim();
        string? type = literal ? element.AttrInXsl("type") : element.Attr("type");
        if (validation is not null && validation is not ("strict" or "lax" or "preserve" or "strip"))
        {
            throw XsltErrors.Error("XTSE0020", "'" + validation + "' is not a value of the validation attribute.");
        }

        if (type is not null && validation is not null)
        {
            throw XsltErrors.Error("XTSE1505", "An instruction has both a type and a validation attribute.");
        }

        if (type is null)
        {
            return new ValidationSpec(validation ?? _defaultValidation, null, null);
        }

        XdmQName name = ResolveTypeName(element, type);
        if (!SchemasForTypes().Exists(s => s.FindType(name.NamespaceUri, name.LocalName) is not null))
        {
            throw XsltErrors.Error("XTSE1520", "The type '" + type + "' is not a built-in type or a type of an imported schema.");
        }

        if (!literal && element.LocalName == "attribute" && SchemasForTypes().Select(s => s.FindType(name.NamespaceUri, name.LocalName)).FirstOrDefault(t => t is not null) is ComplexSchemaType)
        {
            throw XsltErrors.Error("XTSE1530", "The type '" + type + "' of an xsl:attribute is a complex type.");
        }

        return new ValidationSpec("strict", name.NamespaceUri, name.LocalName);
    }

    private ImportedSchema? _builtInSchema;

    /// <summary>The imported schemas, then a schema with no declarations of its own, which stands for the built-in types that every stylesheet can name.</summary>
    private List<IImportedSchema> SchemasForTypes()
    {
        var all = new List<IImportedSchema>(_importedSchemas) { BuiltInTypesSchema() };
        return all;
    }

    private ImportedSchema BuiltInTypesSchema() => _builtInSchema ??= Wrap(() => SchemaSet.Parse("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"/>", SchemaVersion.Xsd11, null, _resolver));

    /// <summary>Resolves the QName of a <c>type</c> attribute: an unprefixed name is in the <c>xpath-default-namespace</c> in scope (inferred from the suite, not read from the specification).</summary>
    private static XdmQName ResolveTypeName(XslElement at, string lexical)
    {
        string text = lexical.Trim();
        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            return new XdmQName(at.Inherited("xpath-default-namespace")?.Trim() ?? string.Empty, text);
        }

        string prefix = text.Substring(0, colon);
        if (!XmlChars.IsNCName(prefix) || !XmlChars.IsNCName(text.Substring(colon + 1)))
        {
            throw XsltErrors.Error("XTSE1520", "'" + lexical + "' is not a QName.");
        }

        if (!at.Namespaces.TryGetValue(prefix, out string? uri))
        {
            throw XsltErrors.Error("XTSE1520", "The prefix of the type '" + lexical + "' is not declared.");
        }

        return new XdmQName(uri, text.Substring(colon + 1));
    }

    /// <summary>The construction settings for an instruction whose <paramref name="spec"/> says how annotations are treated.</summary>
    private ConstructionSettings SettingsFor(ValidationSpec spec) => WithStrip(_settings, spec.Strip);

    private static ConstructionSettings WithStrip(ConstructionSettings settings, bool strip) =>
        settings.Strip == strip
            ? settings
            : new ConstructionSettings
            {
                Strip = strip,
                PreserveNamespaces = settings.PreserveNamespaces,
                InheritNamespaces = settings.InheritNamespaces,
                XsltAttributes = settings.XsltAttributes,
                RecoverMisplacedAttributes = settings.RecoverMisplacedAttributes,
                BaseUri = settings.BaseUri,
            };

    /// <summary>Wraps <paramref name="inner"/> so its nodes are validated when <paramref name="spec"/> asks for it.</summary>
    private Expression Validated(XslElement element, ValidationSpec spec, Expression inner)
    {
        if (!spec.Validates)
        {
            return inner;
        }

        if (_importedSchemas.Count == 0 && spec.TypeLocal is null)
        {
            throw XsltErrors.Error("XTSE1660", "validation=\"" + spec.Mode + "\" needs a schema-aware processor and an imported schema.");
        }

        IReadOnlyDictionary<string, string> namespaces = element.Namespaces;
        return new ValidatedConstructExpression(
            inner,
            spec.Mode == "lax",
            spec.TypeNamespace,
            spec.TypeLocal,
            SchemasForTypes().ToArray(),
            prefix => namespaces.TryGetValue(prefix, out string? uri) ? uri : prefix == "xml" ? XslNamespaces.Xml : null);
    }
}
