using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;

namespace XmlZoat.Core.Trees;

/// <summary>The 13 XPath axes (XPath 2.0 §3.2.1.1).</summary>
internal enum Axis : byte
{
    Child,
    Descendant,
    Attribute,
    Self,
    DescendantOrSelf,
    FollowingSibling,
    Following,
    Parent,
    Ancestor,
    PrecedingSibling,
    Preceding,
    AncestorOrSelf,
    Namespace,
}

/// <summary>
/// Iterates a tree-node axis from a tree node as integer arithmetic over the arrays: no node objects are
/// created (design.md Section 13). Forward axes yield document order; reverse axes (<c>ancestor</c>,
/// <c>ancestor-or-self</c>, <c>parent</c>, <c>preceding</c>, <c>preceding-sibling</c>) yield reverse
/// document order, which is the order positional predicates count in. The <c>attribute</c> and
/// <c>namespace</c> axes do not yield tree nodes; use <see cref="TinyTree.Attributes"/>,
/// <see cref="TinyTree.NamespaceBindings"/> or <see cref="NodeAxes"/>.
/// </summary>
internal struct AxisEnumerator
{
    private readonly TinyTree _tree;
    private readonly Axis _axis;
    private readonly int _start;
    private readonly int _end;
    private int _current;
    private int _state;
    private int _ancestorDepth;

    /// <summary>Starts iterating <paramref name="axis"/> from tree node <paramref name="start"/>.</summary>
    public AxisEnumerator(TinyTree tree, Axis axis, int start)
    {
        _tree = tree;
        _axis = axis;
        _start = start;
        _state = 0;
        _end = tree.Count;
        _ancestorDepth = -1;
        _current = start;
        switch (axis)
        {
            case Axis.Descendant:
                _end = tree.SubtreeEnd(start);
                break;
            case Axis.DescendantOrSelf:
                _end = tree.SubtreeEnd(start);
                _current = start - 1;
                break;
            case Axis.Following:
                _current = tree.SubtreeEnd(start) - 1;
                break;
            case Axis.Preceding:
                _ancestorDepth = tree.Depth(start) - 1;
                break;
        }
    }

    /// <summary>The current node number.</summary>
    public int Current => _current;

    /// <summary>Moves to the next node.</summary>
    public bool MoveNext()
    {
        switch (_axis)
        {
            case Axis.Self:
                return _state++ == 0;
            case Axis.Child:
                _current = _state++ == 0 ? _tree.FirstChild(_start) : _tree.NextSibling(_current);
                return _current >= 0;
            case Axis.Descendant:
            case Axis.DescendantOrSelf:
                return ++_current < _end;
            case Axis.Following:
                return ++_current < _end;
            case Axis.FollowingSibling:
                _current = _tree.NextSibling(_current);
                return _current >= 0;
            case Axis.Parent:
                if (_state++ != 0)
                {
                    return false;
                }

                _current = _tree.Parent(_start);
                return _current >= 0;
            case Axis.AncestorOrSelf:
                if (_state++ == 0)
                {
                    return true;
                }

                goto case Axis.Ancestor;
            case Axis.Ancestor:
                if (_current < 0)
                {
                    return false;
                }

                _current = _tree.Parent(_current);
                return _current >= 0;
            case Axis.PrecedingSibling:
            {
                int depth = _tree.Depth(_start);
                while (--_current >= 0)
                {
                    int d = _tree.Depth(_current);
                    if (d < depth)
                    {
                        _current = -1;
                        return false;
                    }

                    if (d == depth)
                    {
                        return true;
                    }
                }

                return false;
            }

            case Axis.Preceding:
                // Walking backwards, the next node at the ancestor depth is the next ancestor: skip it.
                while (--_current >= 0)
                {
                    if (_tree.Depth(_current) == _ancestorDepth)
                    {
                        _ancestorDepth--;
                        continue;
                    }

                    return true;
                }

                return false;
            default:
                return false;
        }
    }
}

/// <summary>Axis navigation over <see cref="NodeItem"/>s, including attribute and namespace nodes as context and as results.</summary>
internal static class NodeAxes
{
    /// <summary>
    /// Selects the nodes on <paramref name="axis"/> from <paramref name="context"/>, in axis order
    /// (reverse document order for reverse axes).
    /// </summary>
    public static IEnumerable<NodeItem> Select(NodeItem context, Axis axis)
    {
        TinyTree tree = context.Tree;
        if (context.IsAttribute || context.IsNamespace)
        {
            foreach (NodeItem n in SelectFromAttributeOrNamespace(context, axis))
            {
                yield return n;
            }

            yield break;
        }

        int node = context.Index;
        switch (axis)
        {
            case Axis.Attribute:
                if (tree.Kind(node) == NodeKind.Element)
                {
                    IndexRange attrs = tree.Attributes(node);
                    for (int i = attrs.First; i < attrs.End; i++)
                    {
                        yield return NodeItem.ForAttribute(tree, i);
                    }
                }

                yield break;
            case Axis.Namespace:
                if (tree.Kind(node) == NodeKind.Element)
                {
                    foreach (NodeItem n in InScopeNamespaces(tree, node))
                    {
                        yield return n;
                    }
                }

                yield break;
            default:
                var e = new AxisEnumerator(tree, axis, node);
                while (e.MoveNext())
                {
                    yield return NodeItem.ForTreeNode(tree, e.Current);
                }

                yield break;
        }
    }

    /// <summary>
    /// The in-scope namespaces of an element as namespace nodes (XDM 1.0 §6.2.2): the nearest binding of
    /// each prefix, the implicit <c>xml</c> binding, and no undeclared (empty-URI) default namespace.
    /// </summary>
    public static List<NodeItem> InScopeNamespaces(TinyTree tree, int element)
    {
        var result = new List<NodeItem>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal) { "xml" };
        for (int e = element; e >= 0; e = tree.Parent(e))
        {
            if (tree.Kind(e) != NodeKind.Element)
            {
                continue;
            }

            IndexRange bindings = tree.NamespaceBindings(e);
            for (int i = bindings.First; i < bindings.End; i++)
            {
                if (seen.Add(tree.NsPrefix[i]) && tree.NsUri[i].Length > 0)
                {
                    result.Add(NodeItem.ForNamespace(tree, element, i));
                }
            }
        }

        result.Add(NodeItem.ForNamespace(tree, element, -1));
        return result;
    }

    private static IEnumerable<NodeItem> SelectFromAttributeOrNamespace(NodeItem context, Axis axis)
    {
        TinyTree tree = context.Tree;
        int owner = context.AnchorNode;
        if (owner < 0)
        {
            // A parentless attribute (a constructed one) has no owner element, so only the self axes select anything.
            if (axis is Axis.Self or Axis.DescendantOrSelf or Axis.AncestorOrSelf)
            {
                yield return context;
            }

            yield break;
        }

        switch (axis)
        {
            case Axis.Self:
            case Axis.DescendantOrSelf:
                yield return context;
                break;
            case Axis.Parent:
                yield return NodeItem.ForTreeNode(tree, owner);
                break;
            case Axis.AncestorOrSelf:
                yield return context;
                goto case Axis.Ancestor;
            case Axis.Ancestor:
            {
                var e = new AxisEnumerator(tree, Axis.AncestorOrSelf, owner);
                while (e.MoveNext())
                {
                    yield return NodeItem.ForTreeNode(tree, e.Current);
                }

                break;
            }

            case Axis.Following:
                // The owner's children follow its attributes and namespaces in document order.
                for (int i = owner + 1; i < tree.Count; i++)
                {
                    yield return NodeItem.ForTreeNode(tree, i);
                }

                break;
            case Axis.Preceding:
            {
                var e = new AxisEnumerator(tree, Axis.Preceding, owner);
                while (e.MoveNext())
                {
                    yield return NodeItem.ForTreeNode(tree, e.Current);
                }

                break;
            }
        }
    }
}

/// <summary>Document order across and within trees (XPath 2.0 §3.5.3; XDM 1.0 §2.4).</summary>
internal static class NodeOrder
{
    /// <summary>
    /// Compares two nodes in document order: negative if <paramref name="a"/> precedes <paramref name="b"/>.
    /// Within a tree a namespace node follows its element, then come its attributes, then its children.
    /// Nodes of different trees order by tree creation, which is stable for the process.
    /// </summary>
    public static int Compare(NodeItem a, NodeItem b)
    {
        if (!ReferenceEquals(a.Tree, b.Tree))
        {
            return a.Tree.Sequence.CompareTo(b.Tree.Sequence);
        }

        int anchor = a.AnchorNode.CompareTo(b.AnchorNode);
        if (anchor != 0)
        {
            return anchor;
        }

        int rankA = Rank(a), rankB = Rank(b);
        if (rankA != rankB)
        {
            return rankA.CompareTo(rankB);
        }

        return a.Index.CompareTo(b.Index);
    }

    /// <summary>Whether <paramref name="a"/> is an ancestor of <paramref name="b"/>.</summary>
    public static bool IsAncestor(NodeItem a, NodeItem b)
    {
        if (a.IsAttribute || a.IsNamespace || !ReferenceEquals(a.Tree, b.Tree))
        {
            return false;
        }

        int anchor = b.AnchorNode;
        bool bIsTreeNode = !b.IsAttribute && !b.IsNamespace;
        return bIsTreeNode
            ? anchor > a.Index && anchor < a.Tree.SubtreeEnd(a.Index)
            : anchor >= a.Index && anchor < a.Tree.SubtreeEnd(a.Index);
    }

    private static int Rank(NodeItem n) => n.IsNamespace ? 1 : n.IsAttribute ? 2 : 0;
}
