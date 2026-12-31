using System;
using System.Collections.Generic;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>One <c>xsl:strip-space</c> or <c>xsl:preserve-space</c> name test (XSLT 2.0 §4.3).</summary>
internal sealed class StripRule
{
    /// <param name="uri">The namespace of the name test, or null for a wildcard.</param>
    /// <param name="local">The local name of the name test, or null for a wildcard.</param>
    /// <param name="strip">True for <c>xsl:strip-space</c>, false for <c>xsl:preserve-space</c>.</param>
    /// <param name="precedence">The import precedence of the declaration.</param>
    /// <param name="order">The position of the declaration in the stylesheet.</param>
    public StripRule(string? uri, string? local, bool strip, int precedence, int order)
    {
        Uri = uri;
        Local = local;
        Strip = strip;
        Precedence = precedence;
        Order = order;
        Priority = local is null ? (uri is null ? -0.5 : -0.25) : (uri is null ? -0.25 : 0);
    }

    public string? Uri { get; }

    public string? Local { get; }

    public bool Strip { get; }

    public int Precedence { get; }

    public int Order { get; }

    /// <summary>0 for a QName, -0.25 for <c>prefix:*</c> or <c>*:local</c>, -0.5 for <c>*</c> (§4.3).</summary>
    public double Priority { get; }

    public bool Matches(string uri, string local) => (Uri is null || Uri == uri) && (Local is null || Local == local);
}

/// <summary>
/// The whitespace rules of a stylesheet (XSLT 2.0 §4.3): which source elements lose their whitespace-only text node children.
/// The matching rule with the highest import precedence, then priority, then the last in the stylesheet, decides; elements
/// that no rule matches keep their whitespace.
/// </summary>
internal sealed class WhitespaceRules
{
    private readonly List<StripRule> _rules = new();
    private StripRule[] _sorted = Array.Empty<StripRule>();

    public bool IsEmpty => _rules.Count == 0;

    public void Add(StripRule rule) => _rules.Add(rule);

    public void Freeze()
    {
        _sorted = _rules.ToArray();
        Array.Sort(_sorted, (a, b) =>
        {
            int c = b.Precedence.CompareTo(a.Precedence);
            if (c != 0)
            {
                return c;
            }

            c = b.Priority.CompareTo(a.Priority);
            return c != 0 ? c : b.Order.CompareTo(a.Order);
        });
    }

    /// <summary>Whether whitespace-only children of an element with this name are removed.</summary>
    public bool ShouldStrip(string uri, string local)
    {
        foreach (StripRule rule in _sorted)
        {
            if (rule.Matches(uri, local))
            {
                return rule.Strip;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <paramref name="node"/> in a copy of its document with the whitespace of the source stripped, the node itself if
    /// nothing is removed, or null if the node is itself a whitespace text node that is stripped away.
    /// </summary>
    public NodeItem? Apply(NodeItem node)
    {
        TinyTree tree = node.Tree;
        if (_sorted.Length == 0 || node.IsNamespace || tree.Count == 0 || tree.Kind(0) != NodeKind.Document)
        {
            return node;
        }

        bool[]? drop = Mask(tree);
        if (drop is null)
        {
            return node;
        }

        var textDrop = new List<bool>();
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Kind(i) == NodeKind.Text)
            {
                textDrop.Add(drop[i]);
            }
        }

        var builder = new TreeBuilder();
        TreeReplay.Replay(NodeItem.Root(tree), new StrippingSink(builder, textDrop));
        TinyTree stripped = builder.Build();
        if (node.IsAttribute)
        {
            return NodeItem.ForAttribute(stripped, node.Index);
        }

        if (drop[node.Index])
        {
            return null;
        }

        int before = 0;
        for (int i = 0; i < node.Index; i++)
        {
            if (drop[i])
            {
                before++;
            }
        }

        return NodeItem.ForTreeNode(stripped, node.Index - before);
    }

    /// <summary>
    /// The whitespace-only text nodes of <paramref name="tree"/> that are stripped, by node index; null if there are none. A
    /// text node is kept if the nearest <c>xml:space</c> on its parent or an ancestor says <c>preserve</c>, or if no
    /// <c>xsl:strip-space</c> rule ranks higher than the <c>xsl:preserve-space</c> ones for the parent (§4.3).
    /// </summary>
    private bool[]? Mask(TinyTree tree)
    {
        bool[]? drop = null;
        bool[] preserve = new bool[tree.Count];
        var decisions = new Dictionary<int, bool>();
        for (int i = 1; i < tree.Count; i++)
        {
            NodeKind kind = tree.Kind(i);
            int parent = tree.Parent(i);
            if (kind == NodeKind.Element)
            {
                preserve[i] = parent >= 0 && preserve[parent];
                IndexRange atts = tree.Attributes(i);
                for (int a = atts.First; a < atts.End; a++)
                {
                    int code = tree.AttName[a];
                    if (NamePool.Shared.GetLocalName(code) == "space" && NamePool.Shared.GetNamespaceUri(code) == "http://www.w3.org/XML/1998/namespace")
                    {
                        preserve[i] = tree.AttValue[a].Trim() == "preserve";
                    }
                }
            }
            else if (kind == NodeKind.Text && parent >= 0 && tree.Kind(parent) == NodeKind.Element && !preserve[parent] && IsWhitespace(tree.Content(i)))
            {
                int code = tree.NameCode(parent);
                if (!decisions.TryGetValue(code, out bool strip))
                {
                    decisions[code] = strip = ShouldStrip(NamePool.Shared.GetNamespaceUri(code), NamePool.Shared.GetLocalName(code));
                }

                if (strip && !HasSimpleContent(tree, parent))
                {
                    drop ??= new bool[tree.Count];
                    drop[i] = true;
                }
            }
        }

        return drop;
    }

    /// <summary>
    /// Whether the type annotation of an element is a simple type or a complex type with simple content, so that the whitespace among its children is
    /// preserved whatever <c>xsl:strip-space</c> says (XSLT 2.0 §4.4).
    /// </summary>
    private static bool HasSimpleContent(TinyTree tree, int element)
    {
        int code = tree.TypeCode(element);
        SchemaType? type = code < TypeCodes.BuiltInCount ? BuiltInTypes.Get(code) : tree.Types?.Get(code);
        return type is { IsSimple: true } or ComplexSchemaType { Content: ComplexContent.Simple };
    }

    internal static bool IsWhitespace(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
        {
            if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Forwards events, leaving out the text nodes flagged in <c>textDrop</c> (in document order).</summary>
    private sealed class StrippingSink : IXdmEventSink, IXdmAnnotationSink
    {
        private readonly TreeBuilder _inner;
        private readonly List<bool> _textDrop;
        private int _next;

        public StrippingSink(TreeBuilder inner, List<bool> textDrop)
        {
            _inner = inner;
            _textDrop = textDrop;
        }

        public void StartDocument(string? baseUri) => _inner.StartDocument(baseUri);

        public void EndDocument() => _inner.EndDocument();

        public void StartElement(int nameCode, string prefix, int typeCode) => _inner.StartElement(nameCode, prefix, typeCode);

        public void Namespace(string prefix, string uri) => _inner.Namespace(prefix, uri);

        public void Attribute(int nameCode, string prefix, string value, int typeCode) => _inner.Attribute(nameCode, prefix, value, typeCode);

        public void EndElement() => _inner.EndElement();

        public void Text(ReadOnlySpan<char> text)
        {
            if (!_textDrop[_next++])
            {
                _inner.Text(text);
            }
        }

        public void Comment(string text) => _inner.Comment(text);

        public void ProcessingInstruction(string target, string data) => _inner.ProcessingInstruction(target, data);

        // The annotations of a validated source go with the nodes: stripping whitespace must not turn it into an unvalidated tree (validation-0201).
        public void UseTypes(TypeRegistry types) => _inner.UseTypes(types);

        public void Nilled() => _inner.Nilled();

        public void TypedValue(AtomicValue[] values) => _inner.TypedValue(values);

        public void ElementOnlyContent() => _inner.ElementOnlyContent();

        public void AttributeTypedValue(AtomicValue[] values) => _inner.AttributeTypedValue(values);

        public void AttributeIdProperties(IdProperties properties) => _inner.AttributeIdProperties(properties);

        public void ElementIdProperties(IdProperties properties) => _inner.ElementIdProperties(properties);
    }
}
