using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat;

/// <summary>
/// A compiled XML Schema: the components of one or more schema documents, assembled and checked against the schema component constraints.
/// A set is immutable once compiled and may be shared by any number of threads, each calling <c>Validate</c>.
/// </summary>
/// <remarks>
/// No schema document is read except through the <see cref="IResourceResolver"/> given to the factory method, which therefore also decides
/// which <c>xs:include</c> and <c>xs:import</c> targets can be followed. Location hints in instance documents
/// (<c>xsi:schemaLocation</c>) are not followed.
/// </remarks>
public sealed class SchemaSet
{
    private static readonly XNamespace SchemaNamespace = "http://www.w3.org/2001/XMLSchema";

    private readonly CompiledSchema _schema;
    private readonly XsdVersion _version;

    private SchemaSet(CompiledSchema schema, XsdVersion version)
    {
        _schema = schema;
        _version = version;
        schema.TypeCodes.Version = version;
    }

    internal CompiledSchema Compiled => _schema;

    /// <summary>The full paths of the schema documents the set was compiled from by <see cref="Compile"/>; empty for a set made by <see cref="Parse"/>.</summary>
    internal IReadOnlyList<string> Locations { get; private set; } = Array.Empty<string>();

    internal XsdVersion Xsd => _version;

    /// <summary>The namespaces the set has element, attribute or type declarations in; the empty string stands for no namespace.</summary>
    public IReadOnlyCollection<string> TargetNamespaces => _schema.TargetNamespaces;

    /// <summary>The version of XML Schema whose rules this set applies.</summary>
    public SchemaVersion Version => _version == XsdVersion.Xsd10 ? SchemaVersion.Xsd10 : SchemaVersion.Xsd11;

    /// <summary>Compiles the schema documents at <paramref name="schemaPaths"/> into one set.</summary>
    /// <param name="schemaPaths">The paths of the schema documents.</param>
    /// <param name="resolver">Opens every schema document, including those named by <c>xs:include</c> and <c>xs:import</c>. A path is given to it as a <c>file:</c> URI.</param>
    /// <param name="version">The version of XML Schema to apply.</param>
    /// <exception cref="XmlZoatStaticException">A document cannot be read, is not well-formed, breaks a schema component constraint, or uses a construct that is not supported yet.</exception>
    public static SchemaSet Compile(IEnumerable<string> schemaPaths, IResourceResolver resolver, SchemaVersion version = SchemaVersion.Xsd11)
    {
        if (schemaPaths is null)
        {
            throw new ArgumentNullException(nameof(schemaPaths));
        }

        if (resolver is null)
        {
            throw new ArgumentNullException(nameof(resolver));
        }

        XsdVersion xsd = Map(version);
        List<string> paths = schemaPaths.ToList();
        SchemaSet set = From(SchemaChecker.Check(paths, xsd, resolver), xsd);
        set.Locations = paths.Select(p => System.IO.Path.GetFullPath(p)).ToArray();
        return set;
    }

    /// <summary>Compiles one schema document given as text.</summary>
    /// <param name="schemaXml">The schema document.</param>
    /// <param name="version">The version of XML Schema to apply.</param>
    /// <param name="baseUri">The absolute URI of the document, against which relative <c>schemaLocation</c> values resolve, or null.</param>
    /// <param name="resolver">Opens the documents named by <c>xs:include</c> and <c>xs:import</c>; with null, none can be followed.</param>
    /// <exception cref="XmlZoatStaticException">The document is not well-formed, breaks a schema component constraint, or uses a construct that is not supported yet.</exception>
    public static SchemaSet Parse(string schemaXml, SchemaVersion version = SchemaVersion.Xsd11, string? baseUri = null, IResourceResolver? resolver = null)
    {
        if (schemaXml is null)
        {
            throw new ArgumentNullException(nameof(schemaXml));
        }

        XsdVersion xsd = Map(version);
        XDocument document;
        try
        {
            document = ReadDocument(schemaXml, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            throw Error("src-not-well-formed", e.Message);
        }

        var roots = new[] { new SchemaSource(document, baseUri) };
        return From(new SchemaDocumentChecker(xsd, resolver).Check(roots), xsd);
    }

    /// <summary>Validates <paramref name="document"/> against the set.</summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is null.</exception>
    public SchemaValidationResult Validate(XDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        AnnotatedValidation outcome = InstanceValidator.ValidateAnnotated(_schema, document, _version);
        SchemaValidity validity = outcome.Result.Outcome switch
        {
            ValidationOutcome.Valid => SchemaValidity.Valid,
            ValidationOutcome.Invalid => SchemaValidity.Invalid,
            _ => SchemaValidity.Unknown,
        };
        XdmNode? tree = outcome.Document is null ? null : new XdmNode(outcome.Document);
        return new SchemaValidationResult(validity, outcome.Result.Message, tree);
    }

    /// <summary>Parses <paramref name="xml"/> and validates it against the set. Nothing external is read: a DTD is parsed for its internal subset only.</summary>
    /// <param name="xml">The document text.</param>
    /// <exception cref="XmlZoatDynamicException">The text is not well-formed.</exception>
    public SchemaValidationResult Validate(string xml)
    {
        if (xml is null)
        {
            throw new ArgumentNullException(nameof(xml));
        }

        XDocument document;
        try
        {
            document = ReadDocument(xml, LoadOptions.None);
        }
        catch (XmlException e)
        {
            throw new XmlZoatDynamicException(new XdmQName("xs", SchemaNamespace.NamespaceName, "not-well-formed"), e.Message);
        }

        return Validate(document);
    }

    /// <summary>
    /// Compiles the documents at <paramref name="absoluteUris"/> together as one schema, each read through <paramref name="resolver"/>, which need not
    /// serve files. Null when a document cannot be read.
    /// </summary>
    internal static SchemaSet? CompileFromUris(IReadOnlyList<string> absoluteUris, IResourceResolver resolver, SchemaVersion version = SchemaVersion.Xsd11)
    {
        XsdVersion xsd = Map(version);
        var roots = new List<SchemaSource>(absoluteUris.Count);
        foreach (string uri in absoluteUris)
        {
            using Stream? stream = resolver.Open(new ResourceRequest(uri));
            if (stream is null)
            {
                return null;
            }

            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1000000 };
            try
            {
                using var reader = XmlReader.Create(stream, settings, uri);
                roots.Add(new SchemaSource(XDocument.Load(reader, LoadOptions.SetLineInfo), uri));
            }
            catch (XmlException e)
            {
                throw Error("src-not-well-formed", e.Message);
            }
        }

        return From(new SchemaDocumentChecker(xsd, resolver).Check(roots.ToArray()), xsd);
    }

    private static XDocument ReadDocument(string xml, LoadOptions options)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1000000 };
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, settings);
        return XDocument.Load(reader, options);
    }

    private static SchemaSet From(SchemaCheckResult result, XsdVersion version)
    {
        switch (result.Outcome)
        {
            case SchemaCheckOutcome.Valid when result.Schema is not null:
                return new SchemaSet(result.Schema, version);
            case SchemaCheckOutcome.Invalid:
                string first = result.Errors.Count > 0 ? result.Errors[0] : "schema-invalid";
                int colon = first.IndexOf(':');
                throw Error(colon > 0 ? first.Substring(0, colon) : "schema-invalid", string.Join(Environment.NewLine, result.Errors));
            default:
                throw Error("schema-not-supported", string.Join(Environment.NewLine, result.Unsupported));
        }
    }

    private static XmlZoatStaticException Error(string code, string message) =>
        new(new XdmQName("xs", SchemaNamespace.NamespaceName, code), message);

    private static XsdVersion Map(SchemaVersion version) => version switch
    {
        SchemaVersion.Xsd10 => XsdVersion.Xsd10,
        SchemaVersion.Xsd11 => XsdVersion.Xsd11,
        _ => throw new ArgumentOutOfRangeException(nameof(version)),
    };
}
