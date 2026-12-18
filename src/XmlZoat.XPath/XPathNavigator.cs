using System;
using System.Collections.Generic;
using System.Xml;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.XPath;

/// <summary>
/// A cursor over the nodes of an <see cref="XPathDocument"/>, and the entry point for XPath 1.0 queries. It is the
/// counterpart of <c>System.Xml.XPath.XPathNavigator</c>. A navigator is a small value that holds a position: moving
/// it never changes the document, and <see cref="Clone"/> makes an independent cursor. A navigator is not thread-safe;
/// the document is.
/// </summary>
/// <remarks>
/// Differences from <c>System.Xml.XPath.XPathNavigator</c>: it is sealed and not a base class; there is no
/// <c>OuterXml</c>, <c>InnerXml</c> or <c>WriteSubtree</c> (serialization is a separate component); text nodes are
/// never reported as whitespace nodes; <see cref="IsEmptyElement"/> is true for an element with no children, whether
/// or not it was written as <c>&lt;a/&gt;</c>; and namespace nodes are always the in-scope set.
/// </remarks>
public sealed class XPathNavigator
{
    private NodeItem _node;

    internal XPathNavigator(NodeItem node) => _node = node;

    /// <summary>The current node, for engine code in other assemblies.</summary>
    internal NodeItem Node => _node;

    /// <summary>The kind of the current node (XPath 1.0 §5).</summary>
    public XPathNodeType NodeType => _node.NodeKind switch
    {
        NodeKind.Document => XPathNodeType.Root,
        NodeKind.Element => XPathNodeType.Element,
        NodeKind.Attribute => XPathNodeType.Attribute,
        NodeKind.Namespace => XPathNodeType.Namespace,
        NodeKind.Comment => XPathNodeType.Comment,
        NodeKind.ProcessingInstruction => XPathNodeType.ProcessingInstruction,
        _ => XPathNodeType.Text,
    };

    /// <summary>
    /// The qualified name: <c>prefix:local</c> or <c>local</c> for an element or attribute, the target of a processing
    /// instruction, the prefix of a namespace node, and empty for other nodes (XPath 1.0 §4.1, <c>name</c>).
    /// </summary>
    public string Name => _node.NameCode < 0 ? string.Empty : _node.Prefix.Length == 0 ? _node.LocalName : _node.Prefix + ":" + _node.LocalName;

    /// <summary>The local part of the expanded name (XPath 1.0 §4.1, <c>local-name</c>).</summary>
    public string LocalName => _node.LocalName;

    /// <summary>The namespace URI of the expanded name, or empty (XPath 1.0 §4.1, <c>namespace-uri</c>).</summary>
    public string NamespaceURI => _node.NamespaceUri;

    /// <summary>The prefix the node was written with, or empty.</summary>
    public string Prefix => _node.Prefix;

    /// <summary>The string-value of the node (XPath 1.0 §5).</summary>
    public string Value => _node.GetStringValue();

    /// <summary>The base URI of the document, or empty when it has none.</summary>
    public string BaseURI => _node.Tree.DocumentUri ?? string.Empty;

    /// <summary>Whether the current node is an element with no children.</summary>
    public bool IsEmptyElement => _node.NodeKind == NodeKind.Element && !_node.IsAttribute && !_node.Tree.HasChildren(_node.Index);

    /// <summary>Whether the current node has child nodes (attributes and namespace nodes are not children).</summary>
    public bool HasChildren => IsTreeNode && _node.Tree.HasChildren(_node.Index);

    /// <summary>Whether the current node is an element with at least one attribute.</summary>
    public bool HasAttributes => IsElement && _node.Tree.Attributes(_node.Index).Count > 0;

    private bool IsTreeNode => !_node.IsAttribute && !_node.IsNamespace;

    private bool IsElement => IsTreeNode && _node.NodeKind == NodeKind.Element;

    /// <summary>Creates an independent navigator at the same position.</summary>
    public XPathNavigator Clone() => new(_node);

    /// <summary>Moves to the root node.</summary>
    public void MoveToRoot() => _node = NodeItem.Root(_node.Tree);

    /// <summary>Moves to the parent; for an attribute or namespace node, to its element. <see langword="false"/> on the root.</summary>
    public bool MoveToParent() => Set(_node.Parent);

    /// <summary>Moves to the first child. <see langword="false"/> if there is none.</summary>
    public bool MoveToFirstChild() =>
        IsTreeNode && _node.Tree.FirstChild(_node.Index) is int c && c >= 0 && Set(NodeItem.ForTreeNode(_node.Tree, c));

    /// <summary>Moves to the next sibling. <see langword="false"/> if there is none, or on an attribute or namespace node.</summary>
    public bool MoveToNext() =>
        IsTreeNode && _node.Tree.NextSibling(_node.Index) is int n && n >= 0 && Set(NodeItem.ForTreeNode(_node.Tree, n));

    /// <summary>Moves to the previous sibling. <see langword="false"/> if there is none, or on an attribute or namespace node.</summary>
    public bool MoveToPrevious()
    {
        if (!IsTreeNode)
        {
            return false;
        }

        foreach (NodeItem n in NodeAxes.Select(_node, Axis.PrecedingSibling))
        {
            return Set(n);
        }

        return false;
    }

    /// <summary>Moves to the first sibling (the first child of the parent), which may be the current node.</summary>
    public bool MoveToFirst()
    {
        if (!IsTreeNode || _node.Parent is not NodeItem parent)
        {
            return false;
        }

        return Set(NodeItem.ForTreeNode(_node.Tree, _node.Tree.FirstChild(parent.Index)));
    }

    /// <summary>Moves to the first attribute of an element.</summary>
    public bool MoveToFirstAttribute()
    {
        if (!IsElement)
        {
            return false;
        }

        IndexRange attributes = _node.Tree.Attributes(_node.Index);
        return attributes.Count > 0 && Set(NodeItem.ForAttribute(_node.Tree, attributes.First));
    }

    /// <summary>Moves to the next attribute of the same element.</summary>
    public bool MoveToNextAttribute()
    {
        if (!_node.IsAttribute)
        {
            return false;
        }

        TinyTree tree = _node.Tree;
        int next = _node.Index + 1;
        return next < tree.AttributeCount && tree.AttParent[next] == tree.AttParent[_node.Index] && Set(NodeItem.ForAttribute(tree, next));
    }

    /// <summary>Moves to the attribute with the given name on the current element.</summary>
    public bool MoveToAttribute(string localName, string namespaceUri)
    {
        if (!IsElement)
        {
            return false;
        }

        IndexRange attributes = _node.Tree.Attributes(_node.Index);
        for (int i = attributes.First; i < attributes.End; i++)
        {
            NodeItem a = NodeItem.ForAttribute(_node.Tree, i);
            if (a.LocalName == localName && a.NamespaceUri == namespaceUri)
            {
                return Set(a);
            }
        }

        return false;
    }

    /// <summary>The value of the attribute with the given name on the current element, or empty if there is none.</summary>
    public string GetAttribute(string localName, string namespaceUri)
    {
        XPathNavigator copy = Clone();
        return copy.MoveToAttribute(localName, namespaceUri) ? copy.Value : string.Empty;
    }

    /// <summary>Moves to the first in-scope namespace node of an element (XPath 1.0 §5.4), which includes the <c>xml</c> prefix.</summary>
    public bool MoveToFirstNamespace()
    {
        if (!IsElement)
        {
            return false;
        }

        List<NodeItem> all = NodeAxes.InScopeNamespaces(_node.Tree, _node.Index);
        return all.Count > 0 && Set(all[0]);
    }

    /// <summary>Moves to the next namespace node of the same element.</summary>
    public bool MoveToNextNamespace()
    {
        if (!_node.IsNamespace || _node.Parent is not NodeItem element)
        {
            return false;
        }

        List<NodeItem> all = NodeAxes.InScopeNamespaces(_node.Tree, element.Index);
        int at = all.IndexOf(_node);
        return at >= 0 && at + 1 < all.Count && Set(all[at + 1]);
    }

    /// <summary>Moves this navigator to the position of <paramref name="other"/>, if it is in the same document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    public bool MoveTo(XPathNavigator other)
    {
        if (other is null)
        {
            throw new ArgumentNullException(nameof(other));
        }

        return ReferenceEquals(other._node.Tree, _node.Tree) && Set(other._node);
    }

    /// <summary>Whether both navigators are on the same node (XPath 2.0 §3.5.3 <c>is</c>; node identity).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    public bool IsSamePosition(XPathNavigator other)
    {
        if (other is null)
        {
            throw new ArgumentNullException(nameof(other));
        }

        return _node.Equals(other._node);
    }

    /// <summary>
    /// Where this node falls in document order relative to <paramref name="other"/> (XPath 1.0 §5): an element, then its
    /// namespace nodes, then its attributes, then its children. <see cref="XmlNodeOrder.Unknown"/> for different documents.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is <see langword="null"/>.</exception>
    public XmlNodeOrder ComparePosition(XPathNavigator other)
    {
        if (other is null)
        {
            throw new ArgumentNullException(nameof(other));
        }

        if (!ReferenceEquals(other._node.Tree, _node.Tree))
        {
            return XmlNodeOrder.Unknown;
        }

        if (_node.Equals(other._node))
        {
            return XmlNodeOrder.Same;
        }

        int c = _node.AnchorNode.CompareTo(other._node.AnchorNode);
        if (c == 0)
        {
            c = Rank(_node).CompareTo(Rank(other._node));
            if (c == 0)
            {
                c = _node.Index.CompareTo(other._node.Index);
            }
        }

        return c < 0 ? XmlNodeOrder.Before : XmlNodeOrder.After;
    }

    /// <summary>Selects the nodes the expression returns, in document order, with the current node as the context node.</summary>
    /// <exception cref="XmlZoatException">The expression is invalid, or does not return a node-set.</exception>
    public XPathNodeIterator Select(string xpath, IXmlNamespaceResolver? namespaces = null) =>
        Select(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the nodes the compiled expression returns, in document order.</summary>
    public XPathNodeIterator Select(XPathExpression expression)
    {
        if (expression is null)
        {
            throw new ArgumentNullException(nameof(expression));
        }

        Item[] items = Run(expression);
        if (items.Length == 1 && items[0] is not NodeItem)
        {
            throw new XmlZoatTypeException(XmlZoat.Core.Errors.ErrorCodes.XPTY0004, "The expression '" + expression.Expression + "' does not return a node-set.");
        }

        var nodes = new NodeItem[items.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = (NodeItem)items[i];
        }

        return new XPathNodeIterator(nodes);
    }

    /// <summary>Selects the first node the expression returns, or <see langword="null"/> if it returns none.</summary>
    public XPathNavigator? SelectSingleNode(string xpath, IXmlNamespaceResolver? namespaces = null) =>
        SelectSingleNode(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the first node the compiled expression returns, or <see langword="null"/> if it returns none.</summary>
    public XPathNavigator? SelectSingleNode(XPathExpression expression)
    {
        XPathNodeIterator nodes = Select(expression);
        return nodes.MoveNext() ? nodes.Current : null;
    }

    /// <summary>
    /// Evaluates the expression: a <see cref="double"/>, a <see cref="string"/>, a <see cref="bool"/> or, for a
    /// node-set, an <see cref="XPathNodeIterator"/> (XPath 1.0 §3.1).
    /// </summary>
    public object Evaluate(string xpath, IXmlNamespaceResolver? namespaces = null) =>
        Evaluate(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Evaluates the compiled expression; see <see cref="Evaluate(string, IXmlNamespaceResolver)"/> for the result types.</summary>
    public object Evaluate(XPathExpression expression)
    {
        if (expression is null)
        {
            throw new ArgumentNullException(nameof(expression));
        }

        Item[] items = Run(expression);
        if (items.Length == 1)
        {
            switch (items[0])
            {
                case DoubleValue d:
                    return d.Value;
                case StringValue s:
                    return s.Value;
                case BooleanValue b:
                    return b.Value;
            }
        }

        var nodes = new NodeItem[items.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = (NodeItem)items[i];
        }

        return new XPathNodeIterator(nodes);
    }

    /// <summary>Returns the string-value of the node.</summary>
    public override string ToString() => Value;

    private static int Rank(NodeItem n) => n.IsNamespace ? 1 : n.IsAttribute ? 2 : 0;

    private Item[] Run(XPathExpression expression)
    {
        CompiledExpression compiled = expression.Compiled;
        DynamicContext context = compiled.CreateDynamicContext();
        context.SetFocus(_node, 1, 1);
        return compiled.Evaluate(context);
    }

    private bool Set(NodeItem? node)
    {
        if (node is null)
        {
            return false;
        }

        _node = node;
        return true;
    }
}
