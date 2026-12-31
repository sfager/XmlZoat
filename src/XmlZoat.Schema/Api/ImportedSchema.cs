using System;
using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Schema.Components;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;
using XmlZoat.Schema.Validation;

namespace XmlZoat;

/// <summary>A <see cref="SchemaSet"/> as a query sees an imported schema (XQuery 1.0 §4.10): it serves its namespaces and validates nodes for <c>validate</c>.</summary>
internal sealed class ImportedSchema : IImportedSchema
{
    private readonly SchemaSet _set;

    private static readonly Lazy<ImportedSchema> BuiltInOnly = new(() => new ImportedSchema(SchemaSet.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'/>")));

    public ImportedSchema(SchemaSet set) => _set = set;

    /// <summary>A schema with no components of its own: the built-in types, which <c>validate</c> can use with no import (XQuery 1.0 §3.13).</summary>
    public static ImportedSchema WithBuiltInTypesOnly => BuiltInOnly.Value;

    /// <summary>The set this wraps.</summary>
    public SchemaSet Set => _set;

    /// <inheritdoc />
    public bool Serves(string namespaceUri) => _set.TargetNamespaces.Contains(namespaceUri);

    /// <inheritdoc />
    public SchemaType? FindType(string namespaceUri, string local) =>
        _set.Compiled.FindSimpleType(namespaceUri, local) is { } simple ? _set.Compiled.TypeCodes.For(simple)
        : _set.Compiled.FindComplexType(namespaceUri, local) is { } complex ? _set.Compiled.TypeCodes.For(complex)
        : namespaceUri == XsdNamespace && BuiltInTypes.TryGetByLocalName(local, out SchemaType builtIn) ? builtIn
        : null;

    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

    /// <summary>The simple type named <paramref name="local"/> in <paramref name="namespaceUri"/>, built-in or declared by the schema.</summary>
    private SimpleTypeDefinition? FindSimple(string namespaceUri, string local)
    {
        if (_set.Compiled.FindSimpleType(namespaceUri, local) is { } declared)
        {
            return declared;
        }

        return namespaceUri == XsdNamespace && BuiltInSimpleTypes.TryGet(local, _set.Xsd, out SimpleTypeDefinition? builtIn) ? builtIn : null;
    }

    /// <inheritdoc />
    public ISchemaNodeTest? CreateElementTest(string namespaceUri, string local) =>
        _set.Compiled.FindElement(namespaceUri, local) is { } declaration ? new SchemaElementTest(_set.Compiled, declaration) : null;

    /// <inheritdoc />
    public ISchemaNodeTest? CreateAttributeTest(string namespaceUri, string local) =>
        _set.Compiled.FindAttribute(namespaceUri, local) is { } declaration ? new SchemaAttributeTest(_set.Compiled, declaration) : null;

    /// <inheritdoc />
    public NodeItem? Validate(NodeItem node)
    {
        NodeItem element = node.NodeKind == NodeKind.Document ? FirstElementChild(node) : node;
        if (_set.Compiled.FindElement(element.NamespaceUri, element.LocalName) is null)
        {
            return null;
        }

        return ValidateWith(node, element, null);
    }

    /// <inheritdoc />
    public NodeItem? ValidateByXsiType(NodeItem node)
    {
        NodeItem element = node.NodeKind == NodeKind.Document ? FirstElementChild(node) : node;
        return NamesType(element) ? ValidateWith(node, element, null) : null;
    }

    /// <inheritdoc />
    public NodeItem? ValidateAs(NodeItem node, string typeNamespace, string typeLocal)
    {
        if (FindType(typeNamespace, typeLocal) is null)
        {
            return null;
        }

        if (typeNamespace == XsdNamespace && typeLocal == "untyped")
        {
            // Nothing is assessed: the node keeps the annotations it has, which for the node of an instruction that builds without them are none.
            return node;
        }

        NodeItem element = node.NodeKind == NodeKind.Document ? FirstElementChild(node) : node;
        return ValidateWith(node, element, new KeyValuePair<string, string>(typeNamespace, typeLocal));
    }

    /// <inheritdoc />
    public AttributeAnnotation? AnnotateAttribute(string typeNamespace, string typeLocal, string value, Func<string, string?> namespaces)
    {
        SimpleTypeDefinition? type = FindSimple(typeNamespace, typeLocal);
        return type is null ? null : Annotate(type, value, namespaces);
    }

    /// <inheritdoc />
    public AttributeAnnotation? AnnotateAttributeByDeclaration(string attributeNamespace, string attributeLocal, string value, Func<string, string?> namespaces) =>
        _set.Compiled.FindAttribute(attributeNamespace, attributeLocal) is { } declaration ? Annotate(declaration.Type, value, namespaces) : null;

    private AttributeAnnotation Annotate(SimpleTypeDefinition type, string value, Func<string, string?> namespaces)
    {
        ValidationResult result = InstanceValidator.ValidateSimpleValue(_set.Compiled, type, value, new LookupResolver(namespaces), _set.Xsd, out AtomicValue[]? typed);
        TypeRegistry registry = _set.Compiled.TypeCodes.Registry;
        int code = _set.Compiled.TypeCodes.For(type).Code;
        bool qname = InvolvesQName(type);
        return result.Outcome == ValidationOutcome.Valid
            ? new AttributeAnnotation(code, typed, registry, null, qname)
            : new AttributeAnnotation(code, null, registry, result.Message ?? "The value is not valid for the type.", qname);
    }

    private static bool InvolvesQName(SimpleTypeDefinition type) => type.Variety switch
    {
        TypeVariety.Atomic => type.Primitive?.BuiltIn?.Code is TypeCodes.QName or TypeCodes.Notation,
        TypeVariety.List => type.ItemType is { } item && InvolvesQName(item),
        TypeVariety.Union => type.MemberTypes.Any(InvolvesQName),
        _ => false,
    };

    private sealed class LookupResolver : INamespaceResolver
    {
        private readonly Func<string, string?> _lookup;

        public LookupResolver(Func<string, string?> lookup) => _lookup = lookup;

        public string? LookupNamespace(string prefix) => _lookup(prefix);
    }

    /// <summary>Validates <paramref name="node"/>, giving its element the type named by <paramref name="type"/> when that is not null.</summary>
    private NodeItem ValidateWith(NodeItem node, NodeItem element, KeyValuePair<string, string>? type)
    {
        // The new node keeps the base URI of the operand, which the Infoset it is validated from carries (XDM 1.0 §6.1.5, §6.2.5) and
        // construction from the PSVI gives back (§6.1.4, §6.2.4), and has no document URI: fn:doc returns the operand's document for that URI, not this one. An element
        // alone takes the base URI of its parent, so that its own xml:base is resolved once.
        string? baseUri = node.Parent is { } parent ? StandardFunctions.NodeBaseUri(parent) : node.Tree.DocumentUri;
        var builder = new TreeBuilder(fragment: false, baseUri: null) { HasNoDocumentUri = true };
        // ID and IDREF constraints are checked for a document node and not for an element on its own; ENTITY values are not checked, as the tree no longer has its DTD (both inferred from the suite, not read from the specification).
        var sink = new ValidatingSink(_set.Compiled, _set.Xsd, builder) { CheckIdentity = node.NodeKind == NodeKind.Document, CheckEntities = false, ByTypeOnly = type is not null };
        IXdmEventSink target = type is { } named ? new XsiTypeSink(sink, named.Key, named.Value) : sink;
        if (node.NodeKind == NodeKind.Document)
        {
            TreeReplay.Replay(node, target);
        }
        else
        {
            sink.StartDocument(baseUri);
            TreeReplay.Replay(node, target, inheritNamespaces: true);
            sink.EndDocument();
        }

        ValidationResult result = sink.Result ?? throw new InvalidOperationException("The validation did not finish.");
        if (result.Outcome != ValidationOutcome.Valid)
        {
            throw XmlZoat.Core.Errors.ErrorCodes.CreateException(
                XmlZoat.Core.Errors.ErrorCodes.XQDY0027,
                result.Outcome == ValidationOutcome.Invalid
                    ? "The element " + element.LocalName + " is not valid: " + result.Message
                    : "The validity of the element " + element.LocalName + " cannot be decided: " + (result.Message ?? "it uses a construct the validator does not model."));
        }

        NodeItem validated = NodeItem.Root(builder.Build());
        if (node.NodeKind == NodeKind.Document && type is null)
        {
            return validated;
        }

        // An element operand gives a new element with no parent: copy it out of the document the validation built.
        // The attribute that named the type is not part of the result.
        var fragment = new TreeBuilder(fragment: node.NodeKind != NodeKind.Document, baseUri) { HasNoDocumentUri = true };
        IXdmEventSink copy = type is null ? fragment : new XsiTypeRemover(fragment);
        TreeReplay.Replay(node.NodeKind == NodeKind.Document ? validated : FirstElementChild(validated), copy);
        return NodeItem.Root(fragment.Build());
    }

    /// <summary>Passes everything on except the <c>xsi:type</c> attribute and the namespace that <see cref="XsiTypeSink"/> added to the outermost element.</summary>
    private sealed class XsiTypeRemover : IXdmEventSink, IXdmAnnotationSink
    {
        private readonly TreeBuilder _inner;
        private bool _first = true;
        private bool _started;
        private bool _skipped;

        public XsiTypeRemover(TreeBuilder inner) => _inner = inner;

        public void StartDocument(string? baseUri) => _inner.StartDocument(baseUri);

        public void EndDocument() => _inner.EndDocument();

        public void StartElement(int nameCode, string prefix, int typeCode)
        {
            _inner.StartElement(nameCode, prefix, typeCode);
            _skipped = false;
            _first = _first && !_started;
            _started = true;
        }

        public void Namespace(string prefix, string uri)
        {
            if (!(_first && prefix == "xzt"))
            {
                _inner.Namespace(prefix, uri);
            }
        }

        public void Attribute(int nameCode, string prefix, string value, int typeCode)
        {
            if (_first && NamePool.Shared.GetLocalName(nameCode) == "type" && NamePool.Shared.GetNamespaceUri(nameCode) == "http://www.w3.org/2001/XMLSchema-instance")
            {
                _skipped = true;
                return;
            }

            _skipped = false;
            _inner.Attribute(nameCode, prefix, value, typeCode);
        }

        public void EndElement()
        {
            _first = false;
            _inner.EndElement();
        }

        public void Text(ReadOnlySpan<char> text)
        {
            _first = false;
            _inner.Text(text);
        }

        public void Comment(string text) => _inner.Comment(text);

        public void ProcessingInstruction(string target, string data) => _inner.ProcessingInstruction(target, data);

        public void UseTypes(TypeRegistry types) => _inner.UseTypes(types);

        public void Nilled() => _inner.Nilled();

        public void TypedValue(AtomicValue[] values) => _inner.TypedValue(values);

        public void ElementOnlyContent() => _inner.ElementOnlyContent();

        public void AttributeTypedValue(AtomicValue[] values)
        {
            if (!_skipped)
            {
                _inner.AttributeTypedValue(values);
            }
        }

        public void AttributeIdProperties(IdProperties properties)
        {
            if (!_skipped)
            {
                _inner.AttributeIdProperties(properties);
            }
        }

        public void ElementIdProperties(IdProperties properties) => _inner.ElementIdProperties(properties);
    }

    /// <summary>Gives the outermost element it passes on an <c>xsi:type</c> attribute naming a type, so the validator assesses the element against that type.</summary>
    private sealed class XsiTypeSink : IXdmEventSink
    {
        private readonly IXdmEventSink _inner;
        private readonly string _typeNamespace;
        private readonly string _typeLocal;
        private bool _done;
        private bool _pending;

        public XsiTypeSink(IXdmEventSink inner, string typeNamespace, string typeLocal)
        {
            _inner = inner;
            _typeNamespace = typeNamespace;
            _typeLocal = typeLocal;
        }

        public void StartDocument(string? baseUri) => _inner.StartDocument(baseUri);

        public void EndDocument() => _inner.EndDocument();

        public void StartElement(int nameCode, string prefix, int typeCode)
        {
            Flush();
            _inner.StartElement(nameCode, prefix, typeCode);
            if (_done)
            {
                return;
            }

            // The declaration of the type's prefix goes after those the element has, so that an element in the namespace of the type keeps its own prefix (match-185).
            _done = true;
            _pending = true;
        }

        private void Flush()
        {
            if (!_pending)
            {
                return;
            }

            _pending = false;
            const string Prefix = "xzt";
            string value = _typeLocal;
            if (_typeNamespace.Length > 0)
            {
                _inner.Namespace(Prefix, _typeNamespace);
                value = Prefix + ":" + _typeLocal;
            }

            _inner.Attribute(NamePool.Shared.Allocate("http://www.w3.org/2001/XMLSchema-instance", "type"), "xsi", value, TypeCodes.UntypedAtomic);
        }

        public void Namespace(string prefix, string uri) => _inner.Namespace(prefix, uri);

        public void Attribute(int nameCode, string prefix, string value, int typeCode)
        {
            Flush();
            _inner.Attribute(nameCode, prefix, value, typeCode);
        }

        public void EndElement()
        {
            Flush();
            _inner.EndElement();
        }

        public void Text(ReadOnlySpan<char> text)
        {
            Flush();
            _inner.Text(text);
        }

        public void Comment(string text)
        {
            Flush();
            _inner.Comment(text);
        }

        public void ProcessingInstruction(string target, string data)
        {
            Flush();
            _inner.ProcessingInstruction(target, data);
        }
    }

    /// <summary>Whether the element carries <c>xsi:type</c>, which lets it be assessed with no declaration of its own (inferred from the suite, not read from the specification).</summary>
    private static bool NamesType(NodeItem element)
    {
        foreach (NodeItem attribute in NodeAxes.Select(element, Axis.Attribute))
        {
            if (attribute.LocalName == "type" && attribute.NamespaceUri == "http://www.w3.org/2001/XMLSchema-instance")
            {
                return true;
            }
        }

        return false;
    }

    private static NodeItem FirstElementChild(NodeItem document)
    {
        foreach (NodeItem child in NodeAxes.Select(document, Axis.Child))
        {
            if (child.NodeKind == NodeKind.Element)
            {
                return child;
            }
        }

        throw new InvalidOperationException("The document has no element child.");
    }
}

/// <summary>The type annotation of a node of a validated tree, or null when its code is not one the schema's registry can resolve.</summary>
internal static class NodeTypes
{
    public static SchemaType? Of(NodeItem node)
    {
        int code = node.TypeCode;
        if (code < 0)
        {
            return null;
        }

        if (code < XmlZoat.Core.Types.TypeCodes.BuiltInCount)
        {
            return BuiltInTypes.Get(code);
        }

        // A validated tree names the types of the schema that validated it in its registry, which need not be the one in scope.
        return node.Tree.Types?.Get(code);
    }
}

/// <summary><c>schema-element(E)</c> (XPath 2.0 §2.5.4.3): an element named E or in the substitution group of E, whose type is the declared type of its own declaration or derived from it, and that is nilled only if its declaration is nillable.</summary>
internal sealed class SchemaElementTest : ISchemaNodeTest
{
    private readonly CompiledSchema _schema;
    private readonly ElementDeclaration _head;

    public SchemaElementTest(CompiledSchema schema, ElementDeclaration head)
    {
        _schema = schema;
        _head = head;
    }

    public bool Matches(NodeItem node)
    {
        if (node.NodeKind != NodeKind.Element || !_head.Matches(node.NamespaceUri, node.LocalName))
        {
            return false;
        }

        ElementDeclaration? own = _schema.FindElement(node.NamespaceUri, node.LocalName);
        SchemaType? declared = own is null ? null
            : own.ComplexType is { } complex ? _schema.TypeCodes.For(complex)
            : own.SimpleType is { } simple ? _schema.TypeCodes.For(simple)
            : null;
        SchemaType? actual = NodeTypes.Of(node);
        if (own is null || declared is null || actual is null || !actual.IsDerivedFromEquivalent(declared))
        {
            return false;
        }

        return own.Nillable || !node.Tree.IsNilled(node.Index);
    }
}

/// <summary><c>schema-attribute(A)</c> (XPath 2.0 §2.5.4.5): an attribute named A whose type is the declared type of A or derived from it.</summary>
internal sealed class SchemaAttributeTest : ISchemaNodeTest
{
    private readonly CompiledSchema _schema;
    private readonly AttributeDeclaration _declaration;

    public SchemaAttributeTest(CompiledSchema schema, AttributeDeclaration declaration)
    {
        _schema = schema;
        _declaration = declaration;
    }

    public bool Matches(NodeItem node)
    {
        if (node.NodeKind != NodeKind.Attribute || node.NamespaceUri != _declaration.TargetNamespace || node.LocalName != _declaration.Name)
        {
            return false;
        }

        SchemaType? actual = NodeTypes.Of(node);
        return actual is not null && actual.IsDerivedFromEquivalent(_schema.TypeCodes.For(_declaration.Type));
    }
}

/// <summary>Gives a query the schemas of a list of <see cref="SchemaSet"/>s for <c>import schema</c>; a location hint is not read, so only the sets the host supplied can be imported.</summary>
internal sealed class SchemaSetProvider : ISchemaProvider
{
    private readonly IReadOnlyList<ImportedSchema> _schemas;

    private readonly IResourceResolver? _hintResolver;
    private readonly Dictionary<string, ImportedSchema> _hinted = new(StringComparer.Ordinal);

    /// <param name="sets">The schemas the host supplies.</param>
    /// <param name="hintResolver">Reads the documents a location hint names, or null for hints not to be read.</param>
    public SchemaSetProvider(IEnumerable<SchemaSet> sets, IResourceResolver? hintResolver = null)
    {
        _schemas = sets.Select(s => new ImportedSchema(s)).ToArray();
        _hintResolver = hintResolver;
    }

    /// <inheritdoc />
    public IReadOnlyList<IImportedSchema> Supplied => _schemas;

    /// <inheritdoc />
    public IReadOnlyList<IImportedSchema> Import(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri)
    {
        ImportedSchema[] supplied = _schemas.Where(s => s.Serves(namespaceUri)).ToArray();
        if (supplied.Length > 0 || _hintResolver is null || locationHints.Count == 0)
        {
            return supplied;
        }

        ImportedSchema hinted = FromHints(locationHints, baseUri, _hintResolver);
        return hinted.Serves(namespaceUri) ? new[] { hinted } : Array.Empty<IImportedSchema>();
    }

    /// <summary>
    /// The documents the hints of one import name, compiled together (XQuery 1.0 §4.10: several hints may name the physical resources that form a
    /// schema). A relative hint is resolved against the static base URI. A document is compiled once however often it is imported.
    /// </summary>
    private ImportedSchema FromHints(IReadOnlyList<string> locationHints, string? baseUri, IResourceResolver resolver)
    {
        var uris = new List<string>(locationHints.Count);
        foreach (string hint in locationHints)
        {
            string location = hint.Trim();
            if (!UriResolver.IsAbsolute(location))
            {
                if (baseUri is null || !UriResolver.IsAbsolute(baseUri))
                {
                    throw Unprocessable("The schema location '" + hint + "' is relative and there is no absolute base URI to resolve it against.");
                }

                location = UriResolver.Resolve(location, baseUri);
            }

            if (!uris.Contains(location))
            {
                uris.Add(location);
            }
        }

        string key = string.Join("\n", uris);
        if (_hinted.TryGetValue(key, out ImportedSchema? known))
        {
            return known;
        }

        SchemaSet? set;
        try
        {
            set = SchemaSet.CompileFromUris(uris, resolver);
        }
        catch (Exception e) when (e is XmlZoatException or System.IO.IOException or UnauthorizedAccessException)
        {
            throw Unprocessable("The schema at '" + string.Join("', '", uris) + "' cannot be used: " + e.Message);
        }

        var loaded = new ImportedSchema(set ?? throw Unprocessable("The schema at '" + string.Join("', '", uris) + "' cannot be read."));
        _hinted[key] = loaded;
        return loaded;
    }

    private static XmlZoatException Unprocessable(string message) =>
        XmlZoat.Core.Errors.ErrorCodes.CreateException(XmlZoat.Core.Errors.ErrorCodes.XQST0059, message);

    /// <summary>The sets that were compiled from the schema document at <paramref name="fullPath"/>.</summary>
    public IReadOnlyList<IImportedSchema> ImportFromLocation(string fullPath)
    {
        string path = System.IO.Path.GetFullPath(fullPath);
        StringComparison comparison = System.IO.Path.DirectorySeparatorChar == (char)47 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return _schemas.Where(s => s.Set.Locations.Any(l => string.Equals(l, path, comparison))).ToArray();
    }
}
