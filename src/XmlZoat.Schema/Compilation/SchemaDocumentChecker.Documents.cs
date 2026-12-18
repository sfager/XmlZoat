using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace XmlZoat.Schema.Compilation;

/// <summary>Assembling a schema from several documents: <c>xs:include</c>, <c>xs:import</c> and the per-document defaults (XSD 1.1 Part 1 §4.2).</summary>
internal sealed partial class SchemaDocumentChecker
{
    /// <summary>What one schema document contributes: its target namespace (possibly assigned by a chameleon include) and defaults.</summary>
    private sealed class DocContext
    {
        public DocContext(int id, XElement root, string targetNamespace, bool chameleon, string? baseUri)
        {
            Root = root;
            TargetNamespace = targetNamespace;
            Chameleon = chameleon;
            BaseUri = baseUri;
            Id = id;
        }

        public int Id { get; }

        public XElement Root { get; }

        public string TargetNamespace { get; }

        /// <summary>True when the document has no target namespace of its own and took its includer's.</summary>
        public bool Chameleon { get; }

        public string? BaseUri { get; }

        public string FinalDefault { get; set; } = string.Empty;

        public bool ElementsQualified { get; set; }

        public bool AttributesQualified { get; set; }

        public HashSet<string> Imported { get; } = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<XElement, DocContext> _contexts = new();
    // Case-insensitive so that a document reached under two spellings on a case-insensitive file system is read once.
    private readonly HashSet<string> _loadedKeys = new(StringComparer.OrdinalIgnoreCase);
    private int _nextContextId;
    private readonly Dictionary<string, HashSet<string>> _symbols = new(StringComparer.Ordinal);
    private readonly List<XElement> _topLevel = new();

    /// <summary>Namespaces a document imported or included without our being able to read the schema that declares them.</summary>
    private readonly HashSet<string> _unloaded = new(StringComparer.Ordinal);

    private readonly IResourceResolver? _resolver;

    private DocContext Ctx(XElement scope) => _contexts[scope.Document!.Root!];

    private string Tns(XElement scope) => Ctx(scope).TargetNamespace;

    private bool IsUnloaded(string ns) => _unloaded.Contains(ns);

    /// <summary>Resolves an unprefixed or default-namespace reference in a chameleon document to its includer's namespace (XSD 1.1 Part 1 §4.2.3).</summary>
    private string Adopt(XElement scope, string ns) => ns.Length == 0 && Ctx(scope).Chameleon ? Ctx(scope).TargetNamespace : ns;

    /// <summary>Checks the documents of one schema: each is read, its <c>include</c> and <c>import</c> followed, then the components are built.</summary>
    private void CheckSchemaSet(IEnumerable<SchemaSource> roots)
    {
        foreach (SchemaSource source in roots)
        {
            XElement? root = source.Document.Root;
            if (root is null || root.Name != XsNs + "schema")
            {
                Error("src-schema-root", "The document element is not xs:schema.");
                continue;
            }

            string rootNamespace = (string?)root.Attribute("targetNamespace") ?? string.Empty;
            if (_loadedKeys.Add(source.BaseUri + "|" + rootNamespace))
            {
                RegisterDocument(root, source.BaseUri, chameleonNamespace: null);
            }
        }

        BuildComponents();
    }

    private void RegisterDocument(XElement schema, string? baseUri, string? chameleonNamespace)
    {
        string declared = (string?)schema.Attribute("targetNamespace") ?? string.Empty;
        bool chameleon = chameleonNamespace is not null && declared.Length == 0 && schema.Attribute("targetNamespace") is null;
        var ctx = new DocContext(++_nextContextId, schema, chameleon ? chameleonNamespace! : declared, chameleon, baseUri);
        _contexts[schema] = ctx;

        var allowed = new List<string> { "attributeFormDefault", "blockDefault", "elementFormDefault", "finalDefault", "id", "targetNamespace", "version" };
        if (Is11)
        {
            allowed.Add("defaultAttributes");
            if (schema.Attribute("defaultAttributes") is not null)
            {
                NotSupported("xs:schema defaultAttributes (Phase 7, slice 7)");
            }

            allowed.Add("xpathDefaultNamespace");
        }

        CheckAttributes(schema, allowed);
        CheckId(schema);
        if (schema.Attribute("targetNamespace") is not null && declared.Length == 0)
        {
            Error(schema, "s4s-att-invalid-value", "targetNamespace must not be the empty string.");
        }

        CheckEnumAttribute(schema, "attributeFormDefault", "qualified", "unqualified");
        CheckEnumAttribute(schema, "elementFormDefault", "qualified", "unqualified");
        CheckDerivationTokens(schema, "blockDefault", "extension", "restriction", "substitution");
        CheckDerivationTokens(schema, "finalDefault", "extension", "restriction", "list", "union");
        ctx.FinalDefault = (string?)schema.Attribute("finalDefault") ?? string.Empty;
        ctx.ElementsQualified = (string?)schema.Attribute("elementFormDefault") == "qualified";
        ctx.AttributesQualified = (string?)schema.Attribute("attributeFormDefault") == "qualified";

        if (schema.DescendantsAndSelf().Any(e => e.Attributes().Any(a => a.Name.Namespace == VersioningNs)))
        {
            // Conditional inclusion removes elements before the schema is read, so errors in the unfiltered text mean nothing.
            _usesConditionalInclusion = true;
            NotSupported("conditional inclusion with vc: attributes (Phase 7, slice 7)");
        }

        foreach (XElement e in schema.DescendantsAndSelf())
        {
            if (e.Name.Namespace != XsNs || e.Name.LocalName is "appinfo" or "documentation" || e.Ancestors(XsNs + "annotation").Any())
            {
                continue;
            }

            if (e.Nodes().OfType<XText>().Any(t => t.Value.Trim().Length > 0))
            {
                Error(e, "s4s-elt-character", "xs:" + e.Name.LocalName + " must not contain character data.");
            }
        }

        bool seenComponent = false;
        foreach (XElement child in schema.Elements().ToList())
        {
            if (child.Name.Namespace != XsNs)
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected element " + child.Name + " in xs:schema.");
                continue;
            }

            string kind = child.Name.LocalName;
            switch (kind)
            {
                case "include":
                    if (seenComponent)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:include must come before the components.");
                    }

                    FollowInclude(child, ctx);
                    break;
                case "redefine":
                case "override":
                    if (seenComponent)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:" + kind + " must come before the components.");
                    }

                    if (kind == "override" && !Is11)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:override is XSD 1.1 only.");
                    }

                    NotSupported("xs:" + kind + " (Phase 7, slice 6)");
                    _unloaded.Add(ctx.TargetNamespace);
                    break;
                case "import":
                    if (seenComponent)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:import must come before the components.");
                    }

                    FollowImport(child, ctx);
                    break;
                case "annotation":
                    CheckAnnotation(child);
                    break;
                case "simpleType":
                case "complexType":
                case "element":
                case "attribute":
                case "group":
                case "attributeGroup":
                case "notation":
                    seenComponent = true;
                    _topLevel.Add(child);
                    IndexComponent(child, _symbols);
                    break;
                case "defaultOpenContent" when Is11:
                    NotSupported("xs:defaultOpenContent (Phase 7, slice 7)");
                    break;
                default:
                    Error(child, "s4s-elt-invalid-content", "xs:" + kind + " is not allowed in xs:schema.");
                    break;
            }
        }
    }

    private void FollowInclude(XElement include, DocContext ctx)
    {
        CheckAttributes(include, "id", "schemaLocation");
        CheckId(include);
        CheckAnnotationOnly(include);
        string? location = (string?)include.Attribute("schemaLocation");
        if (location is null)
        {
            Error(include, "s4s-att-must-appear", "xs:include needs a schemaLocation.");
            return;
        }

        XDocument? document = Load(include, ctx, location, out string? uri);
        if (document?.Root is not { } root)
        {
            NotSupported("xs:include whose document could not be read (Phase 7, slice 6)");
            _unloaded.Add(ctx.TargetNamespace);
            return;
        }

        if (root.Name != XsNs + "schema")
        {
            Error(include, "src-include", "The included document's element is not xs:schema.");
            return;
        }

        string includedNamespace = (string?)root.Attribute("targetNamespace") ?? string.Empty;
        bool hasNamespace = root.Attribute("targetNamespace") is not null;
        if (hasNamespace && includedNamespace != ctx.TargetNamespace)
        {
            Error(include, "src-include.2.1", "The included document's target namespace '" + includedNamespace + "' differs from the including document's.");
            return;
        }

        if (!_loadedKeys.Add(uri + "|" + ctx.TargetNamespace))
        {
            return;
        }

        RegisterDocument(root, uri, hasNamespace ? null : ctx.TargetNamespace);
    }

    private void FollowImport(XElement import, DocContext ctx)
    {
        CheckAttributes(import, "id", "namespace", "schemaLocation");
        CheckId(import);
        CheckAnnotationOnly(import);
        string? ns = ((string?)import.Attribute("namespace"))?.Trim();
        if (ns is null && ctx.TargetNamespace.Length == 0)
        {
            Error(import, "src-import.1.2", "An import without a namespace needs a document with a target namespace.");
            return;
        }

        if (ns is not null && ns.Length == 0 && import.Attribute("namespace") is not null)
        {
            ns = string.Empty;
        }

        string imported = ns ?? string.Empty;
        if (ns is not null && ns == ctx.TargetNamespace)
        {
            Error(import, "src-import.1.1", "A document cannot import its own target namespace.");
            return;
        }

        ctx.Imported.Add(imported);
        string? location = (string?)import.Attribute("schemaLocation");
        if (location is null)
        {
            _unloaded.Add(imported);
            return;
        }

        XDocument? document = Load(import, ctx, location, out string? uri);
        if (document?.Root is not { } root)
        {
            _unloaded.Add(imported);
            return;
        }

        if (root.Name != XsNs + "schema")
        {
            Error(import, "src-import", "The imported document's element is not xs:schema.");
            return;
        }

        string actual = (string?)root.Attribute("targetNamespace") ?? string.Empty;
        if (actual != imported)
        {
            Error(import, "src-import.3", "The imported document's target namespace '" + actual + "' differs from the import's namespace '" + imported + "'.");
            return;
        }

        if (_loadedKeys.Add(uri + "|" + actual))
        {
            RegisterDocument(root, uri, chameleonNamespace: null);
        }
    }

    /// <summary>Reads the document at <paramref name="location"/> relative to <paramref name="ctx"/>, through the resource resolver; null if it cannot be read.</summary>
    private XDocument? Load(XElement at, DocContext ctx, string location, out string? absoluteUri)
    {
        absoluteUri = null;
        if (_resolver is null || ctx.BaseUri is null)
        {
            return null;
        }

        if (!Uri.TryCreate(new Uri(ctx.BaseUri), location.Trim(), out Uri? uri))
        {
            return null;
        }

        absoluteUri = uri.GetLeftPart(UriPartial.Query);
        using Stream? stream = _resolver.Open(new ResourceRequest(absoluteUri));
        if (stream is null)
        {
            return null;
        }

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(stream, settings, absoluteUri);
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            Error(at, "src-not-well-formed", e.Message);
            return null;
        }
    }

    private void BuildComponents()
    {
        foreach (XElement component in _topLevel)
        {
            switch (component.Name.LocalName)
            {
                case "simpleType":
                    BuildGlobalSimpleType(component);
                    break;
                case "element":
                    CompleteGlobalElement(component);
                    break;
                case "attribute":
                    GetGlobalAttribute(component);
                    break;
                case "complexType":
                    BuildComplexType(component, isTopLevel: true);
                    break;
                case "group":
                    BuildGroup(component);
                    break;
                case "attributeGroup":
                    BuildAttributeGroup(component);
                    break;
                case "notation":
                    CheckNotation(component);
                    break;
                default:
                    NotSupported("xs:" + component.Name.LocalName + " (Phase 7, slice 4)");
                    break;
            }
        }

        RunDeferredChecks();
    }
}
