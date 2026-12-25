using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Schema.Components;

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

        public OpenContent? DefaultOpen { get; set; }

        public bool DefaultOpenAppliesToEmpty { get; set; }

        public bool DefaultOpenSeen { get; set; }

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

            if (ConditionalInclusion.Uses(root))
            {
                // Conditional inclusion removes elements, so it works on a copy and the caller's document is left alone.
                root = new XDocument(source.Document).Root!;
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
        // Conditional inclusion is always the first pre-processing step (XSD 1.1 Part 1 §4.2.2).
        // A malformed condition is an error in XSD 1.1 only; XSD 1.0 leaves the element in place without a report (vc902, vc903).
        ConditionalInclusion.Apply(schema, _version, (element, message) =>
        {
            if (Is11)
            {
                Error(element, "cip", message);
            }
        });

        string declared = (string?)schema.Attribute("targetNamespace") ?? string.Empty;
        bool chameleon = chameleonNamespace is not null && declared.Length == 0 && schema.Attribute("targetNamespace") is null;
        var ctx = new DocContext(++_nextContextId, schema, chameleon ? chameleonNamespace! : declared, chameleon, baseUri);
        _contexts[schema] = ctx;

        var allowed = new List<string> { "attributeFormDefault", "blockDefault", "elementFormDefault", "finalDefault", "id", "targetNamespace", "version" };
        if (Is11)
        {
            allowed.Add("defaultAttributes");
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

                    if (kind == "redefine")
                    {
                        FollowRedefine(child, ctx);
                    }
                    else
                    {
                        FollowOverride(child, ctx);
                    }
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
                    if (_overridden is not null && _overridden.Contains(OverrideKey(child, ctx.TargetNamespace)))
                    {
                        _overrideMatched?.Add(OverrideKey(child, ctx.TargetNamespace));
                        break;
                    }

                    _topLevel.Add(child);
                    IndexComponent(child, _symbols);
                    break;
                case "defaultOpenContent" when Is11:
                    if (seenComponent || ctx.DefaultOpenSeen)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:defaultOpenContent must come once, before the components.");
                    }

                    ctx.DefaultOpenSeen = true;
                    ctx.DefaultOpen = ParseOpenContent(child, isDefault: true);
                    ctx.DefaultOpenAppliesToEmpty = TryParseBoolean((string?)child.Attribute("appliesToEmpty") ?? "false", out bool applies) && applies;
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
            // A document that does not exist adds no components; a reference to a name it might have declared is reported as
            // not supported where it is resolved (see IsUnloaded), as for an import without a document. A document the resolver
            // would not open is not known to be missing, so the schema cannot be judged.
            if (!_loadMissing)
            {
                NotSupported("xs:include whose document could not be read (Phase 7, slice 6)");
            }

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

    /// <summary>The redefinition each redefining component replaces, so that its self-reference reaches the original (XSD 1.0 Part 1 §4.2.2).</summary>
    private readonly Dictionary<XElement, XElement> _originalOf = new();

    /// <summary>A reference inside a redefinition to its own name denotes the component it redefines, not the redefinition.</summary>
    private XElement Original(XElement scope, XElement declaration)
    {
        string? name = (string?)declaration.Attribute("name");
        for (XElement? e = scope; e is not null; e = e.Parent)
        {
            if (_originalOf.TryGetValue(e, out XElement? original) && (string?)e.Attribute("name") == name && SameSpace(e, declaration) && Tns(e) == Tns(declaration))
            {
                return original;
            }
        }

        return declaration;
    }

    private static bool SameSpace(XElement a, XElement b) =>
        a.Name == b.Name || (a.Name.LocalName is "simpleType" or "complexType" && b.Name.LocalName is "simpleType" or "complexType");

    /// <summary>The components an enclosing <c>xs:override</c> replaces, keyed by symbol space, namespace and name (XSD 1.1 Part 1 §4.2.5).</summary>
    private HashSet<string>? _overridden;

    /// <summary>The keys in <see cref="_overridden"/> that replaced something; a replacement that matches nothing is ignored (§4.2.5).</summary>
    private HashSet<string>? _overrideMatched;

    private static string OverrideKey(XElement component, string ns)
    {
        string kind = component.Name.LocalName;
        return (kind is "simpleType" or "complexType" ? "type" : kind) + "|" + CompiledSchema.Key(ns, ((string?)component.Attribute("name") ?? string.Empty).Trim());
    }

    private void FollowOverride(XElement overrideElement, DocContext ctx)
    {
        CheckAttributes(overrideElement, "id", "schemaLocation");
        CheckId(overrideElement);
        string? location = (string?)overrideElement.Attribute("schemaLocation");
        if (location is null)
        {
            Error(overrideElement, "s4s-att-must-appear", "xs:override needs a schemaLocation.");
            return;
        }

        var replacements = new List<XElement>();
        foreach (XElement child in overrideElement.Elements())
        {
            string kind = child.Name.LocalName;
            if (child.Name.Namespace != XsNs || kind is not ("annotation" or "simpleType" or "complexType" or "group" or "attributeGroup" or "element" or "attribute" or "notation"))
            {
                Error(child, "s4s-elt-invalid-content", "xs:" + kind + " is not allowed in xs:override.");
            }
            else if (kind == "annotation")
            {
                CheckAnnotation(child);
            }
            else
            {
                replacements.Add(child);
            }
        }

        XDocument? document = Load(overrideElement, ctx, location, out string? uri);
        if (document?.Root is not { } root)
        {
            NotSupported("xs:override whose document could not be read (Phase 7, slice 6)");
            _unloaded.Add(ctx.TargetNamespace);
            return;
        }

        if (root.Name != XsNs + "schema")
        {
            Error(overrideElement, "src-override", "The overridden document's element is not xs:schema.");
            return;
        }

        bool hasNamespace = root.Attribute("targetNamespace") is not null;
        string overriddenNamespace = (string?)root.Attribute("targetNamespace") ?? string.Empty;
        if (hasNamespace && overriddenNamespace != ctx.TargetNamespace)
        {
            Error(overrideElement, "src-override.1", "The overridden document's target namespace differs from the overriding document's.");
            return;
        }

        if (!_loadedKeys.Add(uri + "|" + ctx.TargetNamespace))
        {
            // The document is already part of the schema, as the root, an include or another override. An override that replaces nothing
            // adds nothing, which is how two documents may override each other (saxon over023); one with replacements would change a
            // document that is already loaded, which the suite rejects (saxon over022, overriding the same document twice).
            if (replacements.Count > 0)
            {
                Error(overrideElement, "src-override", "The document '" + location + "' is already loaded, so it cannot be overridden again.");
            }

            return;
        }

        HashSet<string>? outer = _overridden;
        HashSet<string>? outerMatched = _overrideMatched;
        var matched = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(outer ?? new HashSet<string>(), StringComparer.Ordinal);
        foreach (XElement replacement in replacements)
        {
            keys.Add(OverrideKey(replacement, ctx.TargetNamespace));
        }

        _overridden = keys;
        _overrideMatched = matched;
        try
        {
            RegisterDocument(root, uri, hasNamespace ? null : ctx.TargetNamespace);
        }
        finally
        {
            _overridden = outer;
            _overrideMatched = outerMatched;
        }

        foreach (XElement replacement in replacements)
        {
            string key = OverrideKey(replacement, ctx.TargetNamespace);
            if (outer is not null && outer.Contains(key))
            {
                outerMatched?.Add(key);
                continue;
            }

            if (!matched.Contains(key))
            {
                continue;
            }

            _overrideContext[replacement] = Ctx(root);
            _topLevel.Add(replacement);
            IndexComponent(replacement, _symbols);
        }
    }

    private void FollowRedefine(XElement redefine, DocContext ctx)
    {
        CheckAttributes(redefine, "id", "schemaLocation");
        CheckId(redefine);
        string? location = (string?)redefine.Attribute("schemaLocation");
        if (location is null)
        {
            Error(redefine, "s4s-att-must-appear", "xs:redefine needs a schemaLocation.");
            return;
        }

        XDocument? document = Load(redefine, ctx, location, out string? uri);
        if (document?.Root is not { } root)
        {
            // Without the document there is nothing to redefine, but the redefinitions can still be wrong in themselves
            // (a notation in xs:redefine, a nameless component). Any that are well formed need the document, so they stay unsupported.
            _unloaded.Add(ctx.TargetNamespace);
            if (!_loadMissing)
            {
                NotSupported("xs:redefine whose document could not be read (Phase 7, slice 6)");
                return;
            }

            foreach (XElement child in redefine.Elements())
            {
                string kind = child.Name.LocalName;
                if (child.Name.Namespace != XsNs || kind is not ("annotation" or "simpleType" or "complexType" or "group" or "attributeGroup"))
                {
                    Error(child, "s4s-elt-invalid-content", "xs:" + kind + " is not allowed in xs:redefine.");
                }
                else if (kind == "annotation")
                {
                    CheckAnnotation(child);
                }
                else
                {
                    // A group or attribute group can be checked on its own; a reference to the original reports "not supported".
                    if (kind == "group")
                    {
                        BuildGroup(child);
                    }
                    else if (kind == "attributeGroup")
                    {
                        BuildAttributeGroup(child);
                    }

                    NotSupported("xs:redefine whose document could not be read (Phase 7, slice 6)");
                }
            }

            return;
        }

        if (root.Name != XsNs + "schema")
        {
            Error(redefine, "src-redefine", "The redefined document's element is not xs:schema.");
            return;
        }

        bool hasNamespace = root.Attribute("targetNamespace") is not null;
        string redefinedNamespace = (string?)root.Attribute("targetNamespace") ?? string.Empty;
        if (hasNamespace && redefinedNamespace != ctx.TargetNamespace)
        {
            Error(redefine, "src-redefine.3", "The redefined document's target namespace differs from the redefining document's.");
            return;
        }

        if (_loadedKeys.Add(uri + "|" + ctx.TargetNamespace))
        {
            RegisterDocument(root, uri, hasNamespace ? null : ctx.TargetNamespace);
        }

        var redefinedHere = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement child in redefine.Elements())
        {
            string kind = child.Name.LocalName;
            if (child.Name.Namespace != XsNs || kind is not ("annotation" or "simpleType" or "complexType" or "group" or "attributeGroup"))
            {
                Error(child, "s4s-elt-invalid-content", "xs:" + kind + " is not allowed in xs:redefine.");
                continue;
            }

            if (kind == "annotation")
            {
                CheckAnnotation(child);
                continue;
            }

            string? name = ((string?)child.Attribute("name"))?.Trim();
            if (name is null || !IsNCName(name))
            {
                Error(child, "s4s-att-must-appear", "A redefinition needs an NCName name.");
                continue;
            }

            string key = CompiledSchema.Key(ctx.TargetNamespace, name);
            Dictionary<string, XElement> index = kind switch
            {
                "group" => _groupIndex,
                "attributeGroup" => _attributeGroupIndex,
                _ => _typeIndex,
            };
            if (!index.TryGetValue(key, out XElement? original))
            {
                Error(child, "src-redefine.6", "There is nothing named '" + name + "' to redefine.");
                continue;
            }

            bool sameKind = original.Name == child.Name || (kind is "simpleType" or "complexType" && original.Name.LocalName is "simpleType" or "complexType");
            if (!sameKind)
            {
                Error(child, "src-redefine.6", "'" + name + "' is a different kind of component from the one redefined.");
                continue;
            }

            if (!redefinedHere.Add((kind is "simpleType" or "complexType" ? "type" : kind) + "|" + key))
            {
                Error(child, "sch-props-correct.2", "'" + name + "' is redefined twice in one xs:redefine.");
                continue;
            }

            CheckRedefinitionShape(child, name);
            _originalOf[child] = original;
            index[key] = child;
            _topLevel.Add(child);
        }
    }

    /// <summary>The redefined groups and attribute groups that do not refer to themselves, and so must restrict the component they replace (XSD 1.0 Part 1 §4.2.2).</summary>
    private readonly HashSet<XElement> _restrictingRedefinitions = new();

    /// <summary>
    /// A redefined group or attribute group that does not refer to itself must be a valid restriction of the original: the particle must restrict
    /// the original's (src-redefine.6.2.2, Particle Valid (Restriction)) and the attribute uses and wildcard must restrict the original's (src-redefine.7.2.2).
    /// </summary>
    private void CheckRedefinitionRestriction(XElement redefinition)
    {
        if (!_restrictingRedefinitions.Contains(redefinition) || !_originalOf.TryGetValue(redefinition, out XElement? original))
        {
            return;
        }

        if (redefinition.Name == XsNs + "group")
        {
            ModelGroup? derived = BuildGroup(redefinition);
            ModelGroup? baseGroup = BuildGroup(original);
            if (derived is null || baseGroup is null)
            {
                return;
            }

            ContentModelNode derivedModel = ContentModel.Build(new Particle(1, 1, derived));
            ContentModelNode baseModel = ContentModel.Build(new Particle(1, 1, baseGroup));
            switch (ContentModel.CheckRestriction(derivedModel, baseModel, PairRestricts, out string? reason))
            {
                case ContentModel.RestrictionResult.NotRestriction:
                    Error(redefinition, "src-redefine.6.2.2", "The redefined group is not a valid restriction of the original: " + reason + ".");
                    break;
                case ContentModel.RestrictionResult.TooComplex:
                    NotSupported("restriction of a content model too large to compare (Phase 7)");
                    break;
                default:
                    if (!Is11 && !KeepsOrder(new Particle(1, 1, derived), new Particle(1, 1, baseGroup)))
                    {
                        Error(redefinition, "src-redefine.6.2.2", "XSD 1.0 maps the particles of a redefined group in the original's order; the group is reordered (msData schL5).");
                    }

                    break;
            }

            return;
        }

        List<AttributeUse>? uses = BuildAttributeGroup(redefinition);
        List<AttributeUse>? baseUses = BuildAttributeGroup(original);
        if (uses is null || baseUses is null)
        {
            return;
        }

        _attributeGroupWildcard.TryGetValue(redefinition, out Wildcard? wildcard);
        _attributeGroupWildcard.TryGetValue(original, out Wildcard? baseWildcard);
        CheckAttributeRestriction(redefinition, uses, wildcard, baseUses, baseWildcard, inherited: false, "src-redefine.7.2.2");
    }

    /// <summary>Checks that a redefinition refers to the component it redefines in the way XSD 1.0 Part 1 §4.2.2 requires.</summary>
    private void CheckRedefinitionShape(XElement redefinition, string name)
    {
        string tns = Tns(redefinition);
        bool IsSelf(string? qname)
        {
            if (qname is null)
            {
                return false;
            }

            string text = qname.Trim();
            int colon = text.IndexOf(':');
            string local = colon < 0 ? text : text.Substring(colon + 1);
            string? ns = colon < 0 ? redefinition.GetDefaultNamespace().NamespaceName : redefinition.GetNamespaceOfPrefix(text.Substring(0, colon))?.NamespaceName;
            return local == name && ns is not null && Adopt(redefinition, ns) == tns;
        }

        switch (redefinition.Name.LocalName)
        {
            case "simpleType":
                if (!IsSelf((string?)redefinition.Element(XsNs + "restriction")?.Attribute("base")))
                {
                    Error(redefinition, "src-redefine.5", "A redefined simple type must restrict itself.");
                }

                break;
            case "complexType":
                XElement? derivation = redefinition.Element(XsNs + "complexContent") ?? redefinition.Element(XsNs + "simpleContent");
                XElement? step = derivation?.Element(XsNs + "extension") ?? derivation?.Element(XsNs + "restriction");
                if (!IsSelf((string?)step?.Attribute("base")))
                {
                    Error(redefinition, "src-redefine.5", "A redefined complex type must extend or restrict itself.");
                }

                break;
            case "group":
            case "attributeGroup":
                string reference = redefinition.Name.LocalName;
                var selves = redefinition.Descendants(XsNs + reference).Where(g => IsSelf((string?)g.Attribute("ref"))).ToList();
                if (selves.Count > 1)
                {
                    Error(redefinition, "src-redefine.6", "A redefined " + reference + " may refer to itself only once.");
                }
                else if (selves.Count == 0)
                {
                    _restrictingRedefinitions.Add(redefinition);
                }
                else if (reference == "group" && ((string?)selves[0].Attribute("minOccurs") ?? "1") + ((string?)selves[0].Attribute("maxOccurs") ?? "1") != "11")
                {
                    Error(selves[0], "src-redefine.6.1.2", "The reference to itself in a redefined group must have minOccurs and maxOccurs 1.");
                }

                break;
        }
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

    /// <summary>True when the last <see cref="Load"/> found nothing because the resource does not exist, as opposed to a resolver that would not open it.</summary>
    private bool _loadMissing;

    /// <summary>Reads the document at <paramref name="location"/> relative to <paramref name="ctx"/>, through the resource resolver; null if it cannot be read.</summary>
    private XDocument? Load(XElement at, DocContext ctx, string location, out string? absoluteUri)
    {
        absoluteUri = null;
        _loadMissing = false;
        if (_resolver is null || ctx.BaseUri is null)
        {
            return null;
        }

        if (!Uri.TryCreate(new Uri(ctx.BaseUri), location.Trim(), out Uri? uri))
        {
            return null;
        }

        absoluteUri = uri.GetLeftPart(UriPartial.Query);
        var request = new ResourceRequest(absoluteUri);
        using Stream? stream = _resolver.Open(request);
        if (stream is null)
        {
            _loadMissing = _resolver is IMissingResourceDetector detector && detector.IsMissing(request);
            return null;
        }

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1000000 };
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
                    CheckRedefinitionRestriction(component);
                    break;
                case "attributeGroup":
                    BuildAttributeGroup(component);
                    CheckRedefinitionRestriction(component);
                    break;
                case "notation":
                    CheckNotation(component);
                    break;
                default:
                    NotSupported("xs:" + component.Name.LocalName + " (Phase 7, slice 4)");
                    break;
            }
        }

        ComputeSubstitutionGroups();
        ResolveKeyRefs();
        RunDeferredChecks();
foreach (KeyValuePair<string, XElement> entry in _typeIndex)        {            int close = entry.Key.IndexOf('}');            string typeNamespace = entry.Key.Substring(1, close - 1);            string typeName = entry.Key.Substring(close + 1);            if (entry.Value.Name == XsNs + "complexType")            {                if (_complexBuilt.TryGetValue(entry.Value, out ComplexTypeDefinition? complex))                {                    Schema.AddType(typeNamespace, typeName, complex);                }            }            else if (_built.TryGetValue(entry.Value, out SimpleTypeDefinition? simple) && simple is not null)            {                Schema.AddType(typeNamespace, typeName, simple);            }        }
    }
}
