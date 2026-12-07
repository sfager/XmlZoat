using System;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;

namespace XmlZoat.Core.Items;

/// <summary>
/// A node: a tree and an index (design.md Section 5). Tree nodes use their node number; attributes use
/// their attribute index; namespace nodes are an element plus a binding index (-1 for the implicit
/// <c>xml</c> binding). Equality is node identity (<c>is</c>, XPath 2.0 §3.5.3).
/// </summary>
internal sealed class NodeItem : Item, IEquatable<NodeItem>
{
    private enum Mode : byte
    {
        Tree,
        Attribute,
        Namespace,
    }

    private readonly int _index;
    private readonly int _owner;
    private readonly Mode _mode;

    private NodeItem(TinyTree tree, int index, int owner, Mode mode)
    {
        Tree = tree;
        _index = index;
        _owner = owner;
        _mode = mode;
    }

    /// <summary>The tree the node belongs to.</summary>
    public TinyTree Tree { get; }

    /// <inheritdoc />
    public override ItemKind Kind => ItemKind.Node;

    /// <summary>The root of the tree.</summary>
    public static NodeItem Root(TinyTree tree) => new(tree, 0, -1, Mode.Tree);

    /// <summary>The node with number <paramref name="index"/> in <paramref name="tree"/>.</summary>
    public static NodeItem ForTreeNode(TinyTree tree, int index) => new(tree, index, -1, Mode.Tree);

    /// <summary>The attribute with index <paramref name="attributeIndex"/> in <paramref name="tree"/>.</summary>
    public static NodeItem ForAttribute(TinyTree tree, int attributeIndex) => new(tree, attributeIndex, -1, Mode.Attribute);

    /// <summary>The namespace node for a binding of <paramref name="element"/>; -1 is the implicit <c>xml</c> binding.</summary>
    public static NodeItem ForNamespace(TinyTree tree, int element, int bindingIndex) => new(tree, bindingIndex, element, Mode.Namespace);

    /// <summary>The node kind.</summary>
    public NodeKind NodeKind => _mode switch
    {
        Mode.Attribute => NodeKind.Attribute,
        Mode.Namespace => NodeKind.Namespace,
        _ => Tree.Kind(_index),
    };

    /// <summary>The node number for a tree node, the attribute index, or the namespace binding index.</summary>
    public int Index => _index;

    /// <summary>Whether this is an attribute node.</summary>
    public bool IsAttribute => _mode == Mode.Attribute;

    /// <summary>Whether this is a namespace node.</summary>
    public bool IsNamespace => _mode == Mode.Namespace;

    /// <summary>
    /// The tree node that anchors this node in document order: the node itself for tree nodes, the
    /// owning element for attributes and namespaces.
    /// </summary>
    public int AnchorNode => _mode switch
    {
        Mode.Attribute => Tree.AttParent[_index],
        Mode.Namespace => _owner,
        _ => _index,
    };

    /// <summary>The prefix of a namespace node (empty for the default namespace).</summary>
    private string NamespacePrefix => _index < 0 ? "xml" : Tree.NsPrefix[_index];

    /// <summary>The expanded name code, or -1 for nodes without a name. A namespace node is named by its prefix.</summary>
    public int NameCode => _mode switch
    {
        Mode.Attribute => Tree.AttName[_index],
        Mode.Namespace => NamespacePrefix.Length == 0 ? -1 : NamePool.Shared.Allocate(string.Empty, NamespacePrefix),
        _ => Tree.NameCode(_index),
    };

    /// <summary>The namespace URI of the node name, or an empty string.</summary>
    public string NamespaceUri => NameCode < 0 ? string.Empty : NamePool.Shared.GetNamespaceUri(NameCode);

    /// <summary>The local name of the node name, or an empty string.</summary>
    public string LocalName => NameCode < 0 ? string.Empty : NamePool.Shared.GetLocalName(NameCode);

    /// <summary>The prefix the node was written with.</summary>
    public string Prefix => _mode == Mode.Attribute
        ? Tree.Prefixes[Tree.AttPrefix[_index]]
        : _mode == Mode.Tree && NodeKind == NodeKind.Element ? Tree.Prefix(_index) : string.Empty;

    /// <summary>The schema type annotation code.</summary>
    public int TypeCode => _mode == Mode.Attribute ? Tree.AttType[_index] : _mode == Mode.Tree ? Tree.TypeCode(_index) : Types.TypeCodes.UntypedAtomic;

    /// <summary>The parent node, or <see langword="null"/> for a root.</summary>
    public NodeItem? Parent
    {
        get
        {
            int p = _mode == Mode.Tree ? Tree.Parent(_index) : AnchorNode;
            return p < 0 ? null : new NodeItem(Tree, p, -1, Mode.Tree);
        }
    }

    /// <summary>The XDM string value (XDM 1.0 §5.13).</summary>
    public override string GetStringValue() => _mode switch
    {
        Mode.Attribute => Tree.AttValue[_index],
        Mode.Namespace => _index < 0 ? NamespaceUris.Xml : Tree.NsUri[_index],
        _ => Tree.StringValue(_index),
    };

    /// <summary>Whether <paramref name="other"/> is the same node.</summary>
    public bool Equals(NodeItem? other) =>
        other is not null && ReferenceEquals(Tree, other.Tree) && _index == other._index && _mode == other._mode && _owner == other._owner;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as NodeItem);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked((Tree.Sequence * 397) ^ (_index * 31) ^ (_owner * 7) ^ (int)_mode);
}
