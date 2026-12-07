using System;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;

namespace XmlZoat.Core.Items;

/// <summary>
/// A node: a tree and an index (design.md Section 5). Tree nodes use their node number; attributes use
/// their own attribute index. Equality is node identity (<c>is</c>, XPath 2.0 §3.5.3).
/// </summary>
internal sealed class NodeItem : Item, IEquatable<NodeItem>
{
    private readonly int _index;
    private readonly bool _isAttribute;

    private NodeItem(TinyTree tree, int index, bool isAttribute)
    {
        Tree = tree;
        _index = index;
        _isAttribute = isAttribute;
    }

    /// <summary>The tree the node belongs to.</summary>
    public TinyTree Tree { get; }

    /// <inheritdoc />
    public override ItemKind Kind => ItemKind.Node;

    /// <summary>The root of the tree.</summary>
    public static NodeItem Root(TinyTree tree) => new(tree, 0, false);

    /// <summary>The node with number <paramref name="index"/> in <paramref name="tree"/>.</summary>
    public static NodeItem ForTreeNode(TinyTree tree, int index) => new(tree, index, false);

    /// <summary>The attribute with index <paramref name="attributeIndex"/> in <paramref name="tree"/>.</summary>
    public static NodeItem ForAttribute(TinyTree tree, int attributeIndex) => new(tree, attributeIndex, true);

    /// <summary>The node kind.</summary>
    public NodeKind NodeKind => _isAttribute ? NodeKind.Attribute : Tree.Kind(_index);

    /// <summary>The node number for a tree node, or the attribute index for an attribute.</summary>
    public int Index => _index;

    /// <summary>Whether this is an attribute node.</summary>
    public bool IsAttribute => _isAttribute;

    /// <summary>The expanded name code, or -1 for nodes without a name.</summary>
    public int NameCode => _isAttribute ? Tree.AttName[_index] : Tree.NameCode(_index);

    /// <summary>The namespace URI of the node name, or an empty string.</summary>
    public string NamespaceUri => NameCode < 0 ? string.Empty : NamePool.Shared.GetNamespaceUri(NameCode);

    /// <summary>The local name of the node name, or an empty string.</summary>
    public string LocalName => NameCode < 0 ? string.Empty : NamePool.Shared.GetLocalName(NameCode);

    /// <summary>The prefix the node was written with.</summary>
    public string Prefix => _isAttribute ? Tree.Prefixes[Tree.AttPrefix[_index]] : NodeKind == NodeKind.Element ? Tree.Prefix(_index) : string.Empty;

    /// <summary>The schema type annotation code.</summary>
    public int TypeCode => _isAttribute ? Tree.AttType[_index] : Tree.TypeCode(_index);

    /// <summary>The parent node, or <see langword="null"/> for a root.</summary>
    public NodeItem? Parent
    {
        get
        {
            int p = _isAttribute ? Tree.AttParent[_index] : Tree.Parent(_index);
            return p < 0 ? null : new NodeItem(Tree, p, false);
        }
    }

    /// <summary>The XDM string value (XDM 1.0 §5.13).</summary>
    public override string GetStringValue() => _isAttribute ? Tree.AttValue[_index] : Tree.StringValue(_index);

    /// <summary>Whether <paramref name="other"/> is the same node.</summary>
    public bool Equals(NodeItem? other) =>
        other is not null && ReferenceEquals(Tree, other.Tree) && _index == other._index && _isAttribute == other._isAttribute;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as NodeItem);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked((Tree.Sequence * 397) ^ (_index * 2) ^ (_isAttribute ? 1 : 0));
}
