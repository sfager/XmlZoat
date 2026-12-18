using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Validation;

/// <summary>
/// Validates an instance document against a compiled schema. This slice handles a document element declared with a simple
/// type: it must have no element children and no attributes, and its text must be valid for the type (XSD 1.1 Part 1 §3.3.4
/// "Element Locally Valid (Element)", simple type case). Everything else reports <see cref="ValidationOutcome.Unknown"/>.
/// </summary>
internal static class InstanceValidator
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>Validates the document at <paramref name="path"/>.</summary>
    public static ValidationResult ValidateFile(CompiledSchema schema, string path, XsdVersion version)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using FileStream stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, settings, new System.Uri(Path.GetFullPath(path)).AbsoluteUri);
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            return new ValidationResult(ValidationOutcome.Unknown, "The instance is not readable: " + e.Message);
        }

        return Validate(schema, document, version);
    }

    /// <summary>Validates <paramref name="document"/>.</summary>
    public static ValidationResult Validate(CompiledSchema schema, XDocument document, XsdVersion version)
    {
        XElement? root = document.Root;
        if (root is null)
        {
            return ValidationResult.Invalid("The document has no element.");
        }

        if (root.Attributes().Any(a => a.Name.Namespace == Xsi && a.Name.LocalName is "type" or "nil"))
        {
            return new ValidationResult(ValidationOutcome.Unknown, "xsi:type and xsi:nil are not modelled yet.");
        }

        ElementDeclaration? declaration = schema.FindElement(root.Name.NamespaceName, root.Name.LocalName);
        if (declaration is null)
        {
            // A location hint may name a schema that declares it; hints are not followed yet.
            return root.Attributes().Any(a => a.Name.Namespace == Xsi)
                ? new ValidationResult(ValidationOutcome.Unknown, "The element may be declared by a schema named in xsi:schemaLocation.")
                : ValidationResult.Invalid("No element declaration for " + root.Name + ".");
        }

        if (!declaration.IsSupported || declaration.Type is null)
        {
            return new ValidationResult(ValidationOutcome.Unknown, "The element declaration is not modelled yet.");
        }

        foreach (XAttribute a in root.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                continue;
            }

            // Location hints are ignored: the schema is already loaded (XSD 1.1 Part 1 §4.3.2).
            if (a.Name.Namespace == Xsi && a.Name.LocalName is "schemaLocation" or "noNamespaceSchemaLocation")
            {
                continue;
            }

            if (a.Name.Namespace == Xsi)
            {
                return new ValidationResult(ValidationOutcome.Unknown, "xsi attributes are not modelled yet.");
            }

            return ValidationResult.Invalid("The attribute " + a.Name + " is not allowed on an element of simple type.");
        }

        if (root.Elements().Any())
        {
            return ValidationResult.Invalid("An element of simple type has element children.");
        }

        string text = string.Concat(root.Nodes().OfType<XText>().Select(t => t.Value));
        return new SimpleTypeValidator(version).Validate(declaration.Type, text, new ElementNamespaces(root));
    }

    private sealed class ElementNamespaces : INamespaceResolver
    {
        private readonly XElement _scope;

        public ElementNamespaces(XElement scope)
        {
            _scope = scope;
        }

        public string? LookupNamespace(string prefix) =>
            prefix.Length == 0 ? _scope.GetDefaultNamespace().NamespaceName : _scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
    }
}
