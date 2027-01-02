using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>The static-context settings that control how constructors build nodes (XQuery 1.0 §4.3 to §4.8).</summary>
internal sealed class ConstructionSettings
{
    /// <summary>True for <c>declare construction strip</c>: copied nodes lose their type annotations (XQuery 1.0 §3.7.1.3).</summary>
    public bool Strip { get; init; } = true;

    /// <summary><c>declare copy-namespaces preserve</c>: a copied element keeps the namespaces that were in scope on the original.</summary>
    public bool PreserveNamespaces { get; init; } = true;

    /// <summary><c>declare copy-namespaces no-inherit</c>: a copied element does not gain the namespaces in scope on its new parent.</summary>
    public bool InheritNamespaces { get; init; } = true;

    /// <summary>XSLT instead of XQuery rules for attributes: a repeated attribute replaces the earlier one, and one added after other content is XTDE0410 (XSLT 2.0 §5.7.1).</summary>
    public bool XsltAttributes { get; init; }

    /// <summary>XSLT 1.0 recovery (XSLT 1.0 §7.1.3, §7.1.2): an attribute or namespace node added after other content, or to a document node, is ignored instead of being an error.</summary>
    public bool RecoverMisplacedAttributes { get; init; }

    /// <summary>The static base URI, which becomes the base URI of a constructed tree.</summary>
    public string? BaseUri { get; init; }
}

/// <summary>
/// The sink a constructor writes to (XQuery 1.0 §3.7): it enforces the content rules (an attribute after other
/// content is XQTY0024, a document node in content is replaced by its children), applies construction mode,
/// and does namespace fixup so that every name used by the constructed element has its binding in scope
/// (XQuery 1.0 §3.7.4).
/// </summary>
internal sealed class ConstructionSink : IXdmEventSink, IXdmAnnotationSink
{
    private bool _strip;
    private bool _afterAtomic;
    private readonly IXdmEventSink _inner;
    private readonly ConstructionSettings _settings;
    private const byte ElementKind = 0;
    private const byte DocumentKind = 1;
    private readonly List<string> _prefixes = new();
    private readonly List<string> _uris = new();
    private readonly List<bool> _fromNames = new();
    private int[] _marks = new int[4];
    private int[] _directRoots = new int[4];
    private readonly List<string> _hiding = new();
    private int _elements;
    private readonly List<byte> _kinds = new();
    private int _nodeDepth;
    private string _elementUri = string.Empty;
    private int _suppressedDocuments;
    private bool _startTagOpen;
    private int _generated;

    public ConstructionSink(IXdmEventSink inner, ConstructionSettings settings)
    {
        _inner = inner;
        _settings = settings;
        _strip = settings.Strip;
    }

    /// <summary>
    /// Whether the nodes written now lose their type annotations. It starts as <see cref="ConstructionSettings.Strip"/> and an instruction changes it
    /// for the nodes it writes (XSLT 2.0 §19.2: the <c>validation</c> attribute of an instruction decides what happens to the annotations of the nodes it creates or copies).
    /// </summary>
    public bool Strip
    {
        get => _strip || ForceStrip;
        set => _strip = value;
    }

    /// <summary>Strips whatever <see cref="Strip"/> is set to: content that is written straight in keeps nothing that a parent would have removed from a copy of it.</summary>
    public bool ForceStrip { get; set; }

    /// <summary>
    /// Whether the instructions of XSLT may write what they produce straight into this sink instead of returning nodes to be copied.
    /// Not in XQuery, where a constructor inside an enclosed expression is copied by the rules for copies (XQuery 1.0 §3.7.1.3).
    /// </summary>
    public bool CanWriteDirectly => _settings.XsltAttributes && _settings.InheritNamespaces;

    /// <summary>Writes an atomic value as text, with a space before it if the item before it was one too (XSLT 2.0 §5.7.1).</summary>
    public void Atomic(string value)
    {
        if (_afterAtomic)
        {
            Text(" ".AsSpan());
        }

        Text(value.AsSpan());
        _afterAtomic = true;
    }

    /// <summary>Says that the next atomic value does not follow one: a node came between, or a new part of a constructor's content begins.</summary>
    public void EndAtomicRun() => _afterAtomic = false;

    /// <inheritdoc />
    public void UseTypes(TypeRegistry types)
    {
        if (!Strip && _inner is IXdmAnnotationSink sink)
        {
            sink.UseTypes(types);
        }
    }

    /// <inheritdoc />
    public void Nilled()
    {
        if (!Strip && _inner is IXdmAnnotationSink sink)
        {
            sink.Nilled();
        }
    }

    /// <inheritdoc />
    public void TypedValue(AtomicValue[] values)
    {
        if (!Strip && _inner is IXdmAnnotationSink sink)
        {
            sink.TypedValue(values);
        }
    }

    /// <inheritdoc />
    public void ElementOnlyContent()
    {
        if (!Strip && _inner is IXdmAnnotationSink sink)
        {
            sink.ElementOnlyContent();
        }
    }

    /// <inheritdoc />
    public void AttributeTypedValue(AtomicValue[] values)
    {
        if (!Strip && _inner is IXdmAnnotationSink sink)
        {
            sink.AttributeTypedValue(values);
        }
    }

    /// <inheritdoc />
    public void AttributeIdProperties(IdProperties properties)
    {
        // Passed on even when the annotations are stripped: that is the point of the property.
        if (_inner is IXdmAnnotationSink sink)
        {
            sink.AttributeIdProperties(properties);
        }
    }

    /// <inheritdoc />
    public void ElementIdProperties(IdProperties properties)
    {
        if (_inner is IXdmAnnotationSink sink)
        {
            sink.ElementIdProperties(properties);
        }
    }

    /// <summary>Whether an element's start tag is still open, so attributes and namespaces can be added.</summary>
    public bool StartTagOpen => _startTagOpen;

    /// <summary>Whether any node has been written.</summary>
    public bool Produced { get; private set; }

    /// <summary>Whether no node is open, so a namespace node written now stands alone (XSLT 2.0 §11.6, §11.9.1).</summary>
    public bool Standalone => _nodeDepth == 0;

    /// <summary>The prefix of a namespace node written outside any element, or null.</summary>
    public string? StandalonePrefix { get; private set; }

    /// <summary>The URI of the namespace node written outside any element, or null.</summary>
    public string? StandaloneUri { get; private set; }

    /// <summary>The tree item for what was written: a standalone namespace node, an attribute, or the root of the built tree; null when nothing was written.</summary>
    /// <param name="builder">The builder this sink writes to.</param>
    public NodeItem? Finish(TreeBuilder builder)
    {
        if (!Produced)
        {
            return null;
        }

        if (StandalonePrefix is not null)
        {
            var holder = new TreeBuilder(fragment: true, null);
            holder.StartElement(NamePool.Shared.Allocate(string.Empty, "namespace"), string.Empty, TypeCodes.Untyped);
            holder.Namespace(StandalonePrefix, StandaloneUri ?? string.Empty);
            holder.EndElement();
            return NodeItem.ForNamespace(holder.Build(), 0, 0);
        }

        TinyTree tree = builder.Build();
        return tree.Count == 0 ? NodeItem.ForAttribute(tree, 0) : NodeItem.Root(tree);
    }

    /// <inheritdoc />
    public void StartDocument(string? baseUri)
    {
        EndAtomicRun();
        if (_nodeDepth > 0 || _suppressedDocuments > 0)
        {
            // A document node used as content stands for its children.
            _suppressedDocuments++;
            _kinds.Add(DocumentKind);
            CloseStartTag();
            return;
        }

        Produced = true;
        _nodeDepth++;
        _kinds.Add(DocumentKind);
        CloseStartTag();
        _inner.StartDocument(baseUri);
    }

    /// <inheritdoc />
    public void EndDocument()
    {
        EndAtomicRun();
        if (_suppressedDocuments > 0)
        {
            _suppressedDocuments--;
            _kinds.RemoveAt(_kinds.Count - 1);
            return;
        }

        _nodeDepth--;
        _kinds.RemoveAt(_kinds.Count - 1);
        _inner.EndDocument();
    }

    /// <inheritdoc />
    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        EndAtomicRun();
        CloseStartTag();
        Produced = true;
        if (_elements == _marks.Length)
        {
            Array.Resize(ref _marks, _elements * 2);
            Array.Resize(ref _directRoots, _elements * 2);
        }

        _directRoots[_elements] = _prefixes.Count;
        _marks[_elements++] = _prefixes.Count;
        _kinds.Add(ElementKind);
        _nodeDepth++;
        _inner.StartElement(nameCode, prefix, Strip ? TypeCodes.Untyped : typeCode);
        _elementUri = NamePool.Shared.GetNamespaceUri(nameCode);
        _startTagOpen = true;
        EnsureElementBinding(prefix, NamePool.Shared.GetNamespaceUri(nameCode));
    }

    /// <summary>
    /// Says that the element just started is a direct constructor written in the content of another, so it is a child and not a copy
    /// (XQuery 1.0 §3.7.1.3). It has the bindings that namespace declaration attributes of the enclosing direct constructors make, but not those they
    /// have only for their own names (§3.7.4), so these are undeclared when its start tag closes, unless its names use them.
    /// </summary>
    /// <param name="prefix">The prefix of the element's name.</param>
    public void AdoptedByDirectParent(string prefix)
    {
        int level = _elements - 1;
        int root = _directRoots[level - 1];
        _directRoots[level] = root;
        for (int i = root; i < _marks[level]; i++)
        {
            if (_fromNames[i] && _prefixes[i] != prefix && !_hiding.Contains(_prefixes[i]))
            {
                _hiding.Add(_prefixes[i]);
            }
        }
    }

    private void CloseStartTag()
    {
        _startTagOpen = false;
        if (_hiding.Count == 0)
        {
            return;
        }

        foreach (string prefix in _hiding)
        {
            // The binding in force must still be an ancestor's, made for a name: a declaration here or in between stands.
            int i = _prefixes.LastIndexOf(prefix);
            if (i < _marks[_elements - 1] && _fromNames[i] && _uris[i].Length > 0)
            {
                Declare(prefix, string.Empty);
            }
        }

        _hiding.Clear();
    }

    /// <summary>Binds a namespace the way a copy of a node does: dropped unless copy-namespaces preserves them.</summary>
    public void Namespace(string prefix, string uri)
    {
        if (_settings.PreserveNamespaces && _startTagOpen)
        {
            Declare(prefix, uri);
        }
    }

    /// <summary>A namespace declaration written in the query: always kept (XQuery 1.0 §3.7.1.2).</summary>
    public void DeclareNamespace(string prefix, string uri)
    {
        EndAtomicRun();
        if (_nodeDepth == 0)
        {
            Produced = true;
            StandalonePrefix = prefix;
            StandaloneUri = uri;
            return;
        }

        if (_settings.XsltAttributes && prefix.Length == 0 && uri.Length > 0 && _startTagOpen && _elementUri.Length == 0)
        {
            throw ErrorCodes.CreateException(new XdmQName("err", NamespaceUris.Err, "XTDE0440"), "A default namespace cannot be declared for an element in no namespace.");
        }

        Declare(prefix, uri);
    }

    /// <inheritdoc />
    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
        EndAtomicRun();
        bool standalone = _nodeDepth == 0;
        if (!standalone && _settings.RecoverMisplacedAttributes && (_kinds[_kinds.Count - 1] == DocumentKind || !_startTagOpen))
        {
            return;
        }

        if (!standalone && _kinds[_kinds.Count - 1] == DocumentKind)
        {
            throw ErrorCodes.CreateException(
                _settings.XsltAttributes ? new XdmQName("err", NamespaceUris.Err, "XTDE0420") : ErrorCodes.XPTY0004,
                "The content of a document node cannot contain an attribute node.");
        }

        if (!standalone && !_startTagOpen)
        {
            throw ErrorCodes.CreateException(
                _settings.XsltAttributes ? new XdmQName("err", NamespaceUris.Err, "XTDE0410") : ErrorCodes.XQTY0024,
                "An attribute node cannot follow other content in an element or document.");
        }

        Produced = true;
        string uri = NamePool.Shared.GetNamespaceUri(nameCode);
        string usedPrefix = standalone ? prefix : AttributePrefix(prefix, uri);
        _hiding.Remove(usedPrefix);
        _inner.Attribute(nameCode, usedPrefix, value, Strip ? TypeCodes.UntypedAtomic : typeCode);
    }

    /// <inheritdoc />
    public void EndElement()
    {
        EndAtomicRun();
        CloseStartTag();
        _kinds.RemoveAt(_kinds.Count - 1);
        _nodeDepth--;
        int mark = _marks[--_elements];
        _prefixes.RemoveRange(mark, _prefixes.Count - mark);
        _uris.RemoveRange(mark, _uris.Count - mark);
        _fromNames.RemoveRange(mark, _fromNames.Count - mark);
        _inner.EndElement();
    }

    /// <inheritdoc />
    public void Text(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        EndAtomicRun();
        Produced = true;
        CloseStartTag();
        _inner.Text(text);
    }

    /// <inheritdoc />
    public void Comment(string text)
    {
        EndAtomicRun();
        Produced = true;
        CloseStartTag();
        _inner.Comment(text);
    }

    /// <inheritdoc />
    public void ProcessingInstruction(string target, string data)
    {
        EndAtomicRun();
        Produced = true;
        CloseStartTag();
        _inner.ProcessingInstruction(target, data);
    }

    private static XmlZoatException NamespaceSensitive() => ErrorCodes.CreateException(
        ErrorCodes.XQTY0086,
        "A node with a QName or NOTATION in its typed value is copied under construction preserve without its namespace bindings.");

    /// <summary>
    /// Whether the typed value of <paramref name="node"/>, or of an element or attribute below it, holds an <c>xs:QName</c> or <c>xs:NOTATION</c>
    /// value (namespace-sensitive, XQuery 1.0 §3.7.1.3). A loop, so that the depth of the data does not reach the stack.
    /// </summary>
    internal static bool HasNamespaceSensitiveContent(NodeItem node)
    {
        if (node.IsNamespace || node.Tree.Annotations is not { } annotations)
        {
            return false;
        }

        if (node.IsAttribute)
        {
            return ContainsQName(annotations.AttributeValue(node.Index));
        }

        TinyTree tree = node.Tree;
        int end = tree.SubtreeEnd(node.Index);
        for (int i = node.Index; i < end; i++)
        {
            if (tree.Kind(i) != NodeKind.Element)
            {
                continue;
            }

            if (ContainsQName(annotations.ElementValue(i)))
            {
                return true;
            }

            IndexRange attributes = tree.Attributes(i);
            for (int a = attributes.First; a < attributes.End; a++)
            {
                if (ContainsQName(annotations.AttributeValue(a)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsQName(AtomicValue[]? values)
    {
        if (values is not null)
        {
            foreach (AtomicValue value in values)
            {
                if (value is QNameValue)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Copies a node into the content being built: an attribute is added to the element, a document node is replaced by its children (XQuery 1.0 §3.7.1.3).</summary>
    public void CopyNode(NodeItem node)
    {
        if (node.IsAttribute)
        {
            // An attribute copied without its element keeps a QName or NOTATION type only with the binding of its prefix, which it does not bring
            // (XQuery 1.0 §3.7.1.3 step 1e, which §3.7.3.3 applies to a document constructor too; XQTY0086). XSLT has its own error and condition.
            if (!_settings.XsltAttributes && !Strip && HasNamespaceSensitiveContent(node))
            {
                throw NamespaceSensitive();
            }

            if (node.Tree.Types is { } attributeTypes)
            {
                // The type code of a user-defined type means nothing without the registry that defines it.
                UseTypes(attributeTypes);
            }

            Attribute(node.NameCode, node.Prefix, node.GetStringValue(), node.TypeCode);
            if (_nodeDepth == 0 || _startTagOpen)
            {
                if (Sequences.ValidatedValue(node) is { } attributeValues)
                {
                    // The typed value goes with the attribute; a list type has several atoms, which the type code alone cannot give back.
                    AttributeTypedValue(attributeValues);
                }

                if (node.Tree.AttributeIdProperties(node.Index) is not IdProperties.None and var ids)
                {
                    AttributeIdProperties(ids);
                }
            }

            return;
        }

        if (node.IsNamespace)
        {
            if (_nodeDepth > 0 && _kinds[_kinds.Count - 1] == ElementKind)
            {
                if (!_startTagOpen)
                {
                    if (_settings.RecoverMisplacedAttributes)
                    {
                        return;
                    }

                    throw ErrorCodes.CreateException(
                        _settings.XsltAttributes ? new XdmQName("err", NamespaceUris.Err, "XTDE0410") : ErrorCodes.XQTY0024,
                        "A namespace node cannot follow other content of an element.");
                }

                string nsPrefix = node.NameCode < 0 ? string.Empty : NamePool.Shared.GetLocalName(node.NameCode);
                if (nsPrefix != "xml")
                {
                    Declare(nsPrefix, node.GetStringValue());
                }
            }
            else if (_nodeDepth == 0)
            {
                DeclareNamespace(node.NameCode < 0 ? string.Empty : NamePool.Shared.GetLocalName(node.NameCode), node.GetStringValue());
            }

            return;
        }

        switch (node.NodeKind)
        {
            case NodeKind.Document:
                foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
                {
                    CopyNode(child);
                }

                break;
            case NodeKind.Element:
                if (!_settings.XsltAttributes && !Strip && !_settings.PreserveNamespaces && HasNamespaceSensitiveContent(node))
                {
                    throw NamespaceSensitive();
                }

                if (_settings.InheritNamespaces || _nodeDepth == 0 || _kinds[_kinds.Count - 1] != ElementKind)
                {
                    TreeReplay.Replay(node, this, _settings.PreserveNamespaces);
                }
                else
                {
                    HashSet<string> used = UsedPrefixes(node);
                    TreeReplay.Replay(node, this, _settings.PreserveNamespaces, () => HideInherited(used));
                }

                break;
            default:
                TreeReplay.Replay(node, this);
                break;
        }
    }

    /// <summary>The prefixes the element names and attribute names of a copied subtree use; they stay bound whatever the inherit mode.</summary>
    private static HashSet<string> UsedPrefixes(NodeItem node)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        TinyTree tree = node.Tree;
        int end = tree.SubtreeEnd(node.Index);
        for (int i = node.Index; i < end; i++)
        {
            if (tree.Kind(i) != NodeKind.Element)
            {
                continue;
            }

            used.Add(tree.Prefix(i));
            IndexRange atts = tree.Attributes(i);
            for (int a = atts.First; a < atts.End; a++)
            {
                if (tree.AttPrefix[a] is var p && tree.Prefixes[p].Length > 0)
                {
                    used.Add(tree.Prefixes[p]);
                }
            }
        }

        return used;
    }

    /// <summary>Undeclares the bindings the copied element would inherit from its new parent, except the prefixes its names need (XQuery 1.0 §4.9, <c>no-inherit</c>).</summary>
    private void HideInherited(HashSet<string> used)
    {
        int own = _marks[_elements - 1];
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < own; i++)
        {
            hidden.Add(_prefixes[i]);
        }

        for (int i = own; i < _prefixes.Count; i++)
        {
            hidden.Remove(_prefixes[i]);
        }

        foreach (string prefix in hidden)
        {
            if (!used.Contains(prefix) && Lookup(prefix) is { Length: > 0 })
            {
                Declare(prefix, string.Empty);
            }
        }
    }

    private void Declare(string prefix, string uri, bool fromName = false)
    {
        _inner.Namespace(prefix, uri);
        _prefixes.Add(prefix);
        _uris.Add(uri);
        _fromNames.Add(fromName);
    }

    /// <summary>The namespace bound to <paramref name="prefix"/> in the constructed tree, or null.</summary>
    private string? Lookup(string prefix)
    {
        if (prefix == "xml")
        {
            return NamespaceUris.Xml;
        }

        for (int i = _prefixes.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_prefixes[i], prefix, StringComparison.Ordinal))
            {
                return _uris[i];
            }
        }

        return null;
    }

    private void EnsureElementBinding(string prefix, string uri)
    {
        string? bound = Lookup(prefix);
        if (bound is null ? uri.Length != 0 : !string.Equals(bound, uri, StringComparison.Ordinal))
        {
            Declare(prefix, uri, fromName: true);
        }
    }

    /// <summary>The prefix an attribute in <paramref name="uri"/> is written with, declaring a binding when none fits (attributes never use the default namespace).</summary>
    private string AttributePrefix(string prefix, string uri)
    {
        if (uri.Length == 0)
        {
            return string.Empty;
        }

        if (uri == NamespaceUris.Xml)
        {
            return "xml";
        }

        if (prefix.Length > 0)
        {
            string? bound = Lookup(prefix);
            if (string.Equals(bound, uri, StringComparison.Ordinal))
            {
                return prefix;
            }

            if (bound is null)
            {
                Declare(prefix, uri, fromName: true);
                return prefix;
            }
        }

        for (int i = _prefixes.Count - 1; i >= 0; i--)
        {
            if (_prefixes[i].Length > 0 && string.Equals(_uris[i], uri, StringComparison.Ordinal) && string.Equals(Lookup(_prefixes[i]), uri, StringComparison.Ordinal))
            {
                return _prefixes[i];
            }
        }

        string generated;
        do
        {
            generated = "ns" + (++_generated).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        while (Lookup(generated) is not null);
        Declare(generated, uri, fromName: true);
        return generated;
    }
}

/// <summary>How a constructor gets its name: fixed when the query is compiled, or computed from an expression (XQuery 1.0 §3.7.3.1).</summary>
internal sealed class NameSpec
{
    private readonly int _nameCode;
    private readonly string _prefix = string.Empty;
    private readonly Expression? _expression;
    private readonly INamespaceResolver? _namespaces;
    private readonly bool _isAttribute;

    private NameSpec(int nameCode, string prefix)
    {
        _nameCode = nameCode;
        _prefix = prefix;
    }

    private NameSpec(Expression expression, INamespaceResolver namespaces, bool isAttribute)
    {
        _expression = expression;
        _namespaces = namespaces;
        _isAttribute = isAttribute;
    }

    public static NameSpec Fixed(int nameCode, string prefix) => new(nameCode, prefix);

    /// <summary>A name computed at run time; unprefixed names take the default element namespace unless this is an attribute.</summary>
    public static NameSpec Computed(Expression expression, INamespaceResolver namespaces, bool isAttribute) => new(expression, namespaces, isAttribute);

    public Expression? Expression => _expression;

    public void Resolve(DynamicContext context, out int nameCode, out string prefix)
    {
        if (_expression is null)
        {
            nameCode = _nameCode;
            prefix = _prefix;
            return;
        }

        AtomicValue value = ConstructorSupport.SingleAtomic(_expression, context, "The name of a computed constructor");
        if (value is QNameValue q)
        {
            nameCode = q.NameCode;
            prefix = q.Prefix;
            return;
        }

        if (!value.Type.IsSameOrDerivedFrom(BuiltInTypes.String) && !value.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The name of a computed constructor must be an xs:QName, xs:string or xs:untypedAtomic, not " + value.Type.DisplayName + ".");
        }

        string lexical = value.GetStringValue().Trim();
        int colon = lexical.IndexOf(':');
        string local = colon < 0 ? lexical : lexical.Substring(colon + 1);
        prefix = colon < 0 ? string.Empty : lexical.Substring(0, colon);
        if (!ConstructorSupport.IsNCName(local) || (colon >= 0 && !ConstructorSupport.IsNCName(prefix)))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0074, "'" + lexical + "' is not a valid QName.");
        }

        string uri;
        if (prefix.Length == 0)
        {
            uri = _isAttribute ? string.Empty : _namespaces!.LookupNamespace(string.Empty) ?? string.Empty;
        }
        else
        {
            uri = _namespaces!.LookupNamespace(prefix) ?? throw ErrorCodes.CreateException(ErrorCodes.XQDY0074, "The namespace prefix '" + prefix + "' is not declared.");
        }

        nameCode = NamePool.Shared.Allocate(uri, local);
    }
}

internal static class ConstructorSupport
{
    /// <summary>Whether <paramref name="s"/> is a non-empty NCName.</summary>
    public static bool IsNCName(string s)
    {
        if (s.Length == 0)
        {
            return false;
        }

        bool first = true;
        for (int i = 0; i < s.Length; i++)
        {
            int cp = s[i];
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                cp = char.ConvertToUtf32(s[i], s[i + 1]);
                i++;
            }

            if (cp == ':' || !(first ? XmlChars.IsNameStartChar(cp) : XmlChars.IsNameChar(cp)))
            {
                return false;
            }

            first = false;
        }

        return true;
    }

    /// <summary>The atomized value of an expression that must be exactly one item; anything else is XPTY0004.</summary>
    public static AtomicValue SingleAtomic(Expression expression, DynamicContext context, string what)
    {
        SequenceIterator it = Sequences.Atomize(expression.Iterate(context));
        if (!it.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, what + " must not be the empty sequence.");
        }

        var value = (AtomicValue)it.Current;
        if (it.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, what + " must be a single value.");
        }

        return value;
    }

    /// <summary>The atomized items of the parts, each part's items separated by a space and the parts joined as they are; null when every part is empty (XQuery 1.0 §3.7.3).</summary>
    public static string? JoinAtomized(Expression[] parts, DynamicContext context)
    {
        StringBuilder? sb = null;
        foreach (Expression part in parts)
        {
            SequenceIterator it = Sequences.Atomize(part.Iterate(context));
            bool first = true;
            while (it.MoveNext())
            {
                sb ??= new StringBuilder();
                if (!first)
                {
                    sb.Append(' ');
                }

                sb.Append(it.Current.GetStringValue());
                first = false;
            }
        }

        return sb?.ToString();
    }

    /// <summary>Writes the value of one content part to the sink: nodes are copied, and adjacent atomic values are separated by a space (XQuery 1.0 §3.7.1.3).</summary>
    public static void WriteContent(Expression part, DynamicContext context, ConstructionSink sink)
    {
        if (part is IConstructionMode mode)
        {
            bool strip = sink.Strip;
            sink.Strip = mode.StripIn(sink);
            try
            {
                WriteContentCore(part, context, sink);
            }
            finally
            {
                sink.Strip = strip;
            }

            return;
        }

        WriteContentCore(part, context, sink);
    }

    private static void WriteContentCore(Expression part, DynamicContext context, ConstructionSink sink)
    {
        // Each part of the content of a constructor is a sequence of its own: <a>{1}{2}</a> has no space.
        sink.EndAtomicRun();
        if (part is IContentWriter writer && (part is not ISequenceWriter || sink.CanWriteDirectly))
        {
            writer.WriteContent(context, sink);
        }
        else if (part is ConstructorExpression constructor)
        {
            constructor.Construct(context, sink);
        }
        else
        {
            CopyItems(part, context, sink);
        }

        sink.EndAtomicRun();
    }

    /// <summary>
    /// Writes an operand of an instruction that writes its content straight into <paramref name="sink"/>: it continues the sequence the
    /// instruction is producing, so atomic values on both sides of the boundary are still separated by a space.
    /// </summary>
    public static void WriteSequence(Expression part, DynamicContext context, ConstructionSink sink)
    {
        if (sink.CanWriteDirectly)
        {
            if (part is ISequenceWriter writer)
            {
                writer.WriteContent(context, sink);
                return;
            }

            if (part is ConstructorExpression constructor && constructor.CanWriteInto(context))
            {
                // Returned as a node, it would be copied under the mode in force here, whatever its own.
                bool strip = sink.Strip;
                bool forced = sink.ForceStrip;
                sink.ForceStrip = forced || strip;
                sink.Strip = ((IConstructionMode)constructor).StripIn(sink);
                try
                {
                    constructor.Construct(context, sink);
                }
                finally
                {
                    sink.ForceStrip = forced;
                    sink.Strip = strip;
                }

                return;
            }
        }

        CopyItems(part, context, sink);
    }

    private static void CopyItems(Expression part, DynamicContext context, ConstructionSink sink)
    {
        SequenceIterator it = part.Iterate(context);
        while (it.MoveNext())
        {
            Item item = it.Current;
            if (item is NodeItem node)
            {
                sink.CopyNode(node);
                sink.EndAtomicRun();
            }
            else
            {
                sink.Atomic(item.GetStringValue());
            }
        }
    }

    public static SequenceType One(NodeKind kind, bool allowsZero = false) =>
        new(new NodeItemType(kind, -1, null, null, false, null), allowsZero, allowsMany: false);
}

/// <summary>An expression that wraps the content of a constructor and writes it into a <see cref="ConstructionSink"/> itself, so each instruction inside keeps its own say over type annotations.</summary>
internal interface IContentWriter
{
    /// <summary>Writes the content to <paramref name="sink"/>.</summary>
    void WriteContent(DynamicContext context, ConstructionSink sink);
}

/// <summary>
/// An instruction that can write what it produces straight into the content being built, instead of returning nodes that are then copied.
/// <see cref="ConstructorSupport.WriteSequence"/> calls it only where <see cref="ConstructionSink.CanWriteDirectly"/> holds.
/// </summary>
internal interface ISequenceWriter : IContentWriter
{
}

/// <summary>An expression that decides whether the nodes it writes into a <see cref="ConstructionSink"/> lose their type annotations.</summary>
internal interface IConstructionMode
{
    /// <summary>True when the nodes the expression writes into <paramref name="sink"/> are given no type annotations.</summary>
    bool StripIn(ConstructionSink sink);
}

/// <summary>
/// Base of the node constructors (XQuery 1.0 §3.7). A constructor creates a node with a new identity every time
/// it is evaluated, so it is never constant-folded; inside another constructor it writes straight into that
/// constructor's output instead of building a tree to copy.
/// </summary>
internal abstract class ConstructorExpression : Expression, IConstructionMode
{
    private readonly NodeKind _kind;
    private readonly bool _mayBeEmpty;

    protected ConstructorExpression(NodeKind kind, ConstructionSettings settings, bool mayBeEmpty = false)
    {
        _kind = kind;
        Settings = settings;
        _mayBeEmpty = mayBeEmpty;
    }

    protected ConstructionSettings Settings { get; }

    /// <inheritdoc />
    bool IConstructionMode.StripIn(ConstructionSink sink) => Settings.Strip;

    public override SequenceType StaticType => ConstructorSupport.One(_kind, _mayBeEmpty);

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    /// <summary>Whether <see cref="Construct"/> does what copying the node that <see cref="Expression.EvaluateItem"/> returns would do.</summary>
    public virtual bool CanWriteInto(DynamicContext context) => Settings.InheritNamespaces;

    /// <summary>Writes the constructed node to <paramref name="sink"/>.</summary>
    public abstract void Construct(DynamicContext context, ConstructionSink sink);

    public override Item? EvaluateItem(DynamicContext context)
    {
        var builder = new TreeBuilder(fragment: true, _kind is NodeKind.Element or NodeKind.Document ? Settings.BaseUri : null) { ReplaceDuplicateAttributes = Settings.XsltAttributes };
        var sink = new ConstructionSink(builder, Settings);
        Construct(context, sink);
        return sink.Finish(builder);
    }

    public override SequenceIterator Iterate(DynamicContext context) =>
        EvaluateItem(context) is { } item ? SequenceIterator.Of(item) : SequenceIterator.Empty;

    public override void Process(DynamicContext context, IXdmEventSink output)
    {
        if (output is ConstructionSink sink)
        {
            bool strip = sink.Strip;
            sink.Strip = Settings.Strip;
            try
            {
                Construct(context, sink);
            }
            finally
            {
                sink.Strip = strip;
            }
        }
        else
        {
            base.Process(context, output);
        }
    }
}

/// <summary>A direct or computed element constructor (XQuery 1.0 §3.7.1, §3.7.3.1).</summary>
internal sealed class ElementConstructorExpression : ConstructorExpression
{
    private readonly NameSpec _name;
    private readonly KeyValuePair<string, string>[] _namespaces;
    private readonly Expression[] _content;

    public ElementConstructorExpression(NameSpec name, KeyValuePair<string, string>[] namespaces, Expression[] content, ConstructionSettings settings)
        : base(NodeKind.Element, settings)
    {
        _name = name;
        _namespaces = namespaces;
        _content = content;
    }

    /// <summary>Whether it is written in the content of a direct constructor, so that it is a child and not a copy.</summary>
    public bool IsNestedDirect { get; init; }

    public override Expression[] Children
    {
        get
        {
            if (_name.Expression is null)
            {
                return _content;
            }

            var all = new Expression[_content.Length + 1];
            all[0] = _name.Expression;
            Array.Copy(_content, 0, all, 1, _content.Length);
            return all;
        }
    }

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        _name.Resolve(context, out int nameCode, out string prefix);
        string uri = NamePool.Shared.GetNamespaceUri(nameCode);
        if (prefix == "xmlns" || uri == NamespaceUris.Xmlns || ((prefix == "xml") != (uri == NamespaceUris.Xml)))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0096, "The element name " + (prefix.Length == 0 ? string.Empty : prefix + ":") + NamePool.Shared.GetLocalName(nameCode) + " uses a reserved prefix or namespace.");
        }

        // A newly built element is xs:untyped when construction mode is strip and xs:anyType when it is preserve (XQuery 1.0 §4.6, §3.7.1.3, §3.7.3.1). In XSLT
        // the same holds for validation, and the sink, which knows the mode the instruction set, writes xs:untyped under strip (XSLT 2.0 §19.2.1.1).
        sink.StartElement(nameCode, prefix, Settings.XsltAttributes || !Settings.Strip ? TypeCodes.AnyType : TypeCodes.Untyped);
        if (IsNestedDirect)
        {
            sink.AdoptedByDirectParent(prefix);
        }

        foreach (KeyValuePair<string, string> ns in _namespaces)
        {
            sink.DeclareNamespace(ns.Key, ns.Value);
        }

        foreach (Expression part in _content)
        {
            ConstructorSupport.WriteContent(part, context, sink);
        }

        sink.EndElement();
    }
}

/// <summary>A direct attribute or a computed attribute constructor (XQuery 1.0 §3.7.1.1, §3.7.3.2).</summary>
internal sealed class AttributeConstructorExpression : ConstructorExpression
{
    private readonly NameSpec _name;
    private readonly Expression[] _value;

    public AttributeConstructorExpression(NameSpec name, Expression[] value, ConstructionSettings settings)
        : base(NodeKind.Attribute, settings)
    {
        _name = name;
        _value = value;
    }

    public override Expression[] Children
    {
        get
        {
            if (_name.Expression is null)
            {
                return _value;
            }

            var all = new Expression[_value.Length + 1];
            all[0] = _name.Expression;
            Array.Copy(_value, 0, all, 1, _value.Length);
            return all;
        }
    }

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        _name.Resolve(context, out int nameCode, out string prefix);
        string uri = NamePool.Shared.GetNamespaceUri(nameCode);
        string local = NamePool.Shared.GetLocalName(nameCode);
        if (uri == NamespaceUris.Xmlns || prefix == "xmlns" || (uri.Length == 0 && local == "xmlns") || (prefix == "xml" && uri != NamespaceUris.Xml))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0044, "The attribute name " + (prefix.Length == 0 ? string.Empty : prefix + ":") + local + " is not allowed on a constructed attribute.");
        }

        // A name in the XML namespace always carries the xml prefix, whatever prefix the name was built with.
        if (uri == NamespaceUris.Xml)
        {
            prefix = "xml";
        }

        string value = ConstructorSupport.JoinAtomized(_value, context) ?? string.Empty;
        if (uri == NamespaceUris.Xml)
        {
            value = XmlAttributeValue(local, value);
        }

        sink.Attribute(nameCode, prefix, value, TypeCodes.UntypedAtomic);
    }

    private static readonly char[] XmlWhitespace = { ' ', '\t', '\r', '\n' };

    /// <summary>
    /// The value of a constructed <c>xml:id</c> (whitespace normalized, as for xs:ID) or <c>xml:space</c> (which must be
    /// <c>default</c> or <c>preserve</c>) attribute (XQuery 1.0 §3.7.3.2; XML 1.0 §2.10).
    /// </summary>
    private static string XmlAttributeValue(string local, string value)
    {
        if (local == "id")
        {
            var sb = new StringBuilder();
            foreach (string word in value.Split(XmlWhitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(word);
            }

            return sb.ToString();
        }

        if (local == "space" && value != "default" && value != "preserve")
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0092, "The value of xml:space must be 'default' or 'preserve', not '" + value + "'.");
        }

        return value;
    }
}

/// <summary>A computed text constructor; an empty content makes no node (XQuery 1.0 §3.7.3.4).</summary>
internal sealed class TextConstructorExpression : ConstructorExpression
{
    private readonly Expression _content;

    public TextConstructorExpression(Expression content, ConstructionSettings settings)
        : base(NodeKind.Text, settings, mayBeEmpty: true) => _content = content;

    public override Expression[] Children => new[] { _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        if (ConstructorSupport.JoinAtomized(new[] { _content }, context) is { } text)
        {
            sink.Text(text.AsSpan());
        }
    }
}

/// <summary>A direct or computed comment constructor (XQuery 1.0 §3.7.1.4, §3.7.3.6).</summary>
internal sealed class CommentConstructorExpression : ConstructorExpression
{
    private readonly Expression _content;

    public CommentConstructorExpression(Expression content, ConstructionSettings settings)
        : base(NodeKind.Comment, settings) => _content = content;

    public override Expression[] Children => new[] { _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        string text = ConstructorSupport.JoinAtomized(new[] { _content }, context) ?? string.Empty;
        if (text.Contains("--") || text.EndsWith("-", StringComparison.Ordinal))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0072, "The content of a comment must not contain '--' or end with '-'.");
        }

        sink.Comment(text);
    }
}

/// <summary>A direct or computed processing-instruction constructor (XQuery 1.0 §3.7.1.5, §3.7.3.5).</summary>
internal sealed class ProcessingInstructionConstructorExpression : ConstructorExpression
{
    private readonly string? _target;
    private readonly Expression? _targetExpression;
    private readonly Expression _content;

    public ProcessingInstructionConstructorExpression(string? target, Expression? targetExpression, Expression content, ConstructionSettings settings)
        : base(NodeKind.ProcessingInstruction, settings)
    {
        _target = target;
        _targetExpression = targetExpression;
        _content = content;
    }

    public override Expression[] Children => _targetExpression is null ? new[] { _content } : new[] { _targetExpression, _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        string target = _target ?? TargetOf(ConstructorSupport.SingleAtomic(_targetExpression!, context, "The target of a processing instruction"));
        if (!ConstructorSupport.IsNCName(target))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0041, "'" + target + "' is not a valid processing instruction target.");
        }

        if (string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0064, "A processing instruction cannot have the target 'xml'.");
        }

        string data = (ConstructorSupport.JoinAtomized(new[] { _content }, context) ?? string.Empty).TrimStart(' ', '\t', '\r', '\n');
        if (data.Contains("?>"))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0026, "The content of a processing instruction must not contain '?>'.");
        }

        sink.ProcessingInstruction(target, data);
    }

    private static string TargetOf(AtomicValue value)
    {
        if (!value.Type.IsSameOrDerivedFrom(BuiltInTypes.String) && !value.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The target of a processing instruction must be an xs:NCName, xs:string or xs:untypedAtomic, not " + value.Type.DisplayName + ".");
        }

        return value.GetStringValue().Trim();
    }
}

/// <summary>A computed document constructor (XQuery 1.0 §3.7.3.3).</summary>
internal sealed class DocumentConstructorExpression : ConstructorExpression
{
    private readonly Expression _content;

    public DocumentConstructorExpression(Expression content, ConstructionSettings settings)
        : base(NodeKind.Document, settings) => _content = content;

    public override Expression[] Children => new[] { _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        sink.StartDocument(Settings.BaseUri);
        ConstructorSupport.WriteContent(_content, context, sink);
        sink.EndDocument();
    }
}
