using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>A node test (XPath 2.0 §3.2.1.2): a name test or a kind test.</summary>
internal abstract class NodeTest
{
    /// <summary>Whether <paramref name="node"/> satisfies the test.</summary>
    public abstract bool Matches(NodeItem node);

    /// <summary>
    /// Whether the tree node <paramref name="index"/> satisfies the test, decided from the arrays without
    /// creating a node object. Returns null when only a full node can answer.
    /// </summary>
    public abstract bool? MatchesTreeNode(TinyTree tree, int index);

    /// <summary>The item type a step with this test yields.</summary>
    public abstract ItemType ItemType { get; }
}

/// <summary>A name test: <c>name</c>, <c>*</c>, <c>prefix:*</c> or <c>*:local</c>, over the principal node kind of the axis.</summary>
internal sealed class NameTest : NodeTest
{
    private readonly NodeKind _principal;
    private readonly int _nameCode;
    private readonly string? _uri;
    private readonly string? _local;

    /// <param name="principal">The principal node kind of the axis: attribute, namespace or element.</param>
    /// <param name="nameCode">The exact expanded name, or -1.</param>
    /// <param name="uri">For <c>prefix:*</c>: the required namespace URI.</param>
    /// <param name="local">For <c>*:local</c>: the required local name.</param>
    public NameTest(NodeKind principal, int nameCode, string? uri, string? local)
    {
        _principal = principal;
        _nameCode = nameCode;
        _uri = uri;
        _local = local;
    }

    public override ItemType ItemType => new NodeItemType(_principal, _nameCode, null, null, nillable: false, documentElementTest: null);

    public override bool Matches(NodeItem node) => node.NodeKind == _principal && NameMatches(node.NameCode);

    public override bool? MatchesTreeNode(TinyTree tree, int index) =>
        tree.Kind(index) == _principal && NameMatches(tree.NameCode(index));

    private bool NameMatches(int code)
    {
        if (_nameCode >= 0)
        {
            return code == _nameCode;
        }

        if (code < 0)
        {
            return _uri is null && _local is null;
        }

        return (_uri is null || NamePool.Shared.GetNamespaceUri(code) == _uri) && (_local is null || NamePool.Shared.GetLocalName(code) == _local);
    }
}

/// <summary>A kind test such as <c>text()</c> or <c>element(a)</c>.</summary>
internal sealed class KindTest : NodeTest
{
    private readonly NodeItemType _type;
    private readonly bool _kindOnly;

    public KindTest(NodeItemType type, bool kindOnly)
    {
        _type = type;
        _kindOnly = kindOnly;
    }

    /// <summary>Whether this is <c>node()</c>.</summary>
    public bool IsAnyKind => _kindOnly && _type.Kind is null;

    public override ItemType ItemType => _type;

    public override bool Matches(NodeItem node) => _type.Matches(node);

    public override bool? MatchesTreeNode(TinyTree tree, int index)
    {
        if (!_kindOnly)
        {
            return null;
        }

        return _type.Kind is null || tree.Kind(index) == _type.Kind;
    }
}

/// <summary>Sorting and de-duplicating node sequences into document order (XPath 2.0 §3.2).</summary>
internal static class NodeSorter
{
    /// <summary>Sorts <paramref name="nodes"/> into document order and removes duplicates, in place; returns the new length.</summary>
    public static int SortDistinct(NodeItem[] nodes, int count)
    {
        if (count < 2)
        {
            return count;
        }

        Array.Sort(nodes, 0, count, NodeComparer.Instance);
        int kept = 1;
        for (int i = 1; i < count; i++)
        {
            if (!nodes[i].Equals(nodes[kept - 1]))
            {
                nodes[kept++] = nodes[i];
            }
        }

        return kept;
    }

    /// <summary>Converts <paramref name="items"/>, which must all be nodes, to a sorted distinct array. Raises <paramref name="code"/> for a non-node.</summary>
    public static Item[] SortDistinctItems(Item[] items, XdmQName code, string what)
    {
        var nodes = new NodeItem[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            nodes[i] = items[i] as NodeItem ?? throw ErrorCodes.CreateException(code, "An operand of " + what + " contains an item that is not a node.");
        }

        int n = SortDistinct(nodes, nodes.Length);
        var result = new Item[n];
        Array.Copy(nodes, result, n);
        return result;
    }

    private sealed class NodeComparer : IComparer<NodeItem>
    {
        public static readonly NodeComparer Instance = new();

        public int Compare(NodeItem? x, NodeItem? y) => NodeOrder.Compare(x!, y!);
    }
}

/// <summary>The leading <c>/</c>: the root of the tree containing the context node (XPath 2.0 §3.2).</summary>
internal sealed class RootExpression : Expression
{
    public override SequenceType StaticType => new(ItemType.AnyNode, allowsZero: false, allowsMany: false);

    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override Item? EvaluateItem(DynamicContext context)
    {
        if (context.ContextItem is not NodeItem node)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0020, "The context item is not a node, so '/' has no root to select.");
        }

        NodeItem root = node;
        for (NodeItem? p = root.Parent; p is not null; p = root.Parent)
        {
            root = p;
        }

        if (root.NodeKind != NodeKind.Document)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPDY0050, "The root of the context node's tree is not a document node.");
        }

        return root;
    }

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);
}

/// <summary>
/// An axis step with its predicates (XPath 2.0 §3.2.1). Its result is always in document order: a reverse
/// axis is walked in reverse order so predicates count positions the way the spec requires, then flipped.
/// </summary>
internal sealed class AxisStepExpression : Expression
{
    private readonly Axis _axis;
    private readonly NodeTest _test;
    private readonly Expression[] _predicates;

    public AxisStepExpression(Axis axis, NodeTest test, Expression[] predicates)
    {
        _axis = axis;
        _test = test;
        _predicates = predicates;
    }

    public Axis Axis => _axis;

    public NodeTest Test => _test;

    public Expression[] Predicates => _predicates;

    public bool IsReverse => _axis is Axis.Ancestor or Axis.AncestorOrSelf or Axis.Parent or Axis.Preceding or Axis.PrecedingSibling;

    public override SequenceType StaticType => new(_test.ItemType, allowsZero: true, allowsMany: _axis is not (Axis.Self or Axis.Parent));

    public override Expression[] Children => _predicates;

    /// <summary>Predicates bind their own focus, so the step depends on the context item and on whatever else the predicates read.</summary>
    protected override Dependencies ComputeDependencies()
    {
        Dependencies all = Dependencies.ContextItem;
        foreach (Expression p in _predicates)
        {
            all |= WithoutFocus(p.Dependencies);
        }

        return all;
    }

    public override OrderProperties Order
    {
        get
        {
            bool peer = _axis is Axis.Child or Axis.Attribute or Axis.Self or Axis.Namespace or Axis.Parent
                or Axis.FollowingSibling or Axis.PrecedingSibling;
            return OrderProperties.Ordered | OrderProperties.Distinct | (peer ? OrderProperties.Peer : OrderProperties.None);
        }
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (context.ContextItem is not NodeItem node)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0020, "The context item of an axis step is not a node.");
        }

        SequenceIterator it = new AxisIterator(node, _axis, _test);
        for (int i = 0; i < _predicates.Length; i++)
        {
            it = new PredicateIterator(it, _predicates[i], context);
        }

        return IsReverse ? ReverseIterator.Of(it) : it;
    }

    /// <summary>Walks an axis, applying the node test from the arrays where possible.</summary>
    private sealed class AxisIterator : SequenceIterator
    {
        private readonly NodeTest _test;
        private readonly TinyTree? _tree;
        private AxisEnumerator _enumerator;
        private readonly IEnumerator<NodeItem>? _general;

        public AxisIterator(NodeItem context, Axis axis, NodeTest test)
        {
            _test = test;
            if (!context.IsAttribute && !context.IsNamespace && axis is not (Axis.Attribute or Axis.Namespace))
            {
                _tree = context.Tree;
                _enumerator = new AxisEnumerator(_tree, axis, context.Index);
            }
            else
            {
                _general = NodeAxes.Select(context, axis).GetEnumerator();
            }
        }

        public override bool MoveNext()
        {
            if (_tree is not null)
            {
                while (_enumerator.MoveNext())
                {
                    int index = _enumerator.Current;
                    bool? quick = _test.MatchesTreeNode(_tree, index);
                    if (quick == false)
                    {
                        continue;
                    }

                    NodeItem node = NodeItem.ForTreeNode(_tree, index);
                    if (quick == true || _test.Matches(node))
                    {
                        Current = node;
                        return true;
                    }
                }

                return false;
            }

            while (_general!.MoveNext())
            {
                if (_test.Matches(_general.Current))
                {
                    Current = _general.Current;
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>Reverses an iterator's items, for reverse-axis results that must be returned in document order.</summary>
internal static class ReverseIterator
{
    public static SequenceIterator Of(SequenceIterator source)
    {
        Item[] items = source.ToArray();
        Array.Reverse(items);
        return SequenceIterator.Of(items);
    }
}

/// <summary>Applies one predicate to a sequence (XPath 2.0 §3.2.2): a numeric value selects by position, anything else by effective boolean value.</summary>
internal sealed class PredicateIterator : SequenceIterator
{
    private readonly SequenceIterator _source;
    private readonly Expression _predicate;
    private readonly DynamicContext _context;
    private readonly Item[]? _buffered;
    private readonly int _size;
    private int _position;

    public PredicateIterator(SequenceIterator source, Expression predicate, DynamicContext context)
    {
        _predicate = predicate;
        _context = context;
        if ((predicate.Dependencies & Dependencies.Last) != 0)
        {
            // last() needs the size, so the source is read once up front.
            _buffered = source.ToArray();
            _size = _buffered.Length;
            _source = SequenceIterator.Of(_buffered);
        }
        else
        {
            _source = source;
            _size = -1;
        }
    }

    public override bool MoveNext()
    {
        while (_source.MoveNext())
        {
            _position++;
            Item item = _source.Current;
            DynamicContext.SavedFocus saved = _context.SaveFocus();
            try
            {
                _context.SetFocus(item, _position, _size, _size >= 0 ? null : NoSize);
                if (Test(_predicate, _context, _position))
                {
                    Current = item;
                    return true;
                }
            }
            finally
            {
                _context.RestoreFocus(saved);
            }
        }

        return false;
    }

    private static int NoSize() =>
        throw new InvalidOperationException("last() was evaluated by an expression that was not analysed as depending on it.");

    /// <summary>The predicate truth value for the current focus (XPath 2.0 §3.2.2).</summary>
    internal static bool Test(Expression predicate, DynamicContext context, int position)
    {
        SequenceIterator it = predicate.Iterate(context);
        if (!it.MoveNext())
        {
            return false;
        }

        Item first = it.Current;
        if (first is NodeItem)
        {
            return true;
        }

        var value = (AtomicValue)first;
        if (value is NumericValue numeric)
        {
            if (it.MoveNext())
            {
                throw ErrorCodes.CreateException(ErrorCodes.FORG0006, "A predicate evaluated to a sequence of more than one item starting with a number.");
            }

            return numeric.ToDouble() == position;
        }

        if (it.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0006, "A predicate evaluated to a sequence of more than one atomic value.");
        }

        return Sequences.EffectiveBooleanValue(value);
    }
}

/// <summary>A primary expression with predicates (XPath 2.0 §3.3.2).</summary>
internal sealed class FilterExpression : Expression
{
    private readonly Expression _primary;
    private readonly Expression[] _predicates;

    public FilterExpression(Expression primary, Expression[] predicates)
    {
        _primary = primary;
        _predicates = predicates;
    }

    public override SequenceType StaticType
    {
        get
        {
            SequenceType t = _primary.StaticType;
            return t.WithOccurrence(allowsZero: true, t.AllowsMany);
        }
    }

    /// <summary>Filtering keeps the primary's order and uniqueness, and only removes items, so peers stay peers.</summary>
    public override OrderProperties Order => _primary.Order;

    public override Expression[] Children
    {
        get
        {
            var all = new Expression[_predicates.Length + 1];
            all[0] = _primary;
            Array.Copy(_predicates, 0, all, 1, _predicates.Length);
            return all;
        }
    }

    protected override Dependencies ComputeDependencies()
    {
        Dependencies all = _primary.Dependencies;
        foreach (Expression p in _predicates)
        {
            all |= WithoutFocus(p.Dependencies);
        }

        return all;
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        SequenceIterator it = _primary.Iterate(context);
        foreach (Expression predicate in _predicates)
        {
            it = Select(it, predicate, context) ?? new PredicateIterator(it, predicate, context);
        }

        return it;
    }

    /// <summary>
    /// The item a number held in a variable or written as a literal picks out of a sequence that is already in memory, without trying
    /// the others; null if the predicate or the sequence is not of that kind. The number is the same for every item (XPath 2.0 §3.2.2).
    /// </summary>
    private static SequenceIterator? Select(SequenceIterator source, Expression predicate, DynamicContext context)
    {
        if (source is not ArrayIterator items || predicate is not (VariableReference or GlobalVariableReference or ConstantExpression))
        {
            return null;
        }

        SequenceIterator value = predicate.Iterate(context);
        if (value.KnownLength != 1 || !value.MoveNext() || value.Current is not NumericValue number)
        {
            return null;
        }

        double position = number.ToDouble();
        return position == Math.Floor(position) && items.Peek((long)position - 1) is { } item ? SequenceIterator.Of(item) : SequenceIterator.Empty;
    }
}

/// <summary>
/// The path operator <c>E1/E2</c> (XPath 2.0 §3.2). E2 is evaluated once per item of E1 with that item as the
/// focus. If the results are nodes they are returned in document order without duplicates; if atomic, in order;
/// a mixture is an error (XPTY0018). The sort is skipped when the operands' order properties make it redundant.
/// </summary>
internal sealed class PathExpression : Expression
{
    private readonly Expression _left;
    private readonly Expression _right;
    private readonly bool _sortNeeded;
    private readonly OrderProperties _order;

    public PathExpression(Expression left, Expression right)
    {
        _left = left;
        _right = right;
        _order = ComputeOrder(left, right);
        _sortNeeded = (_order & (OrderProperties.Ordered | OrderProperties.Distinct)) != (OrderProperties.Ordered | OrderProperties.Distinct);
    }

    public override OrderProperties Order => _order;

    public override SequenceType StaticType
    {
        get
        {
            SequenceType r = _right.StaticType;
            if (r.Item is null)
            {
                return SequenceType.Empty;
            }

            SequenceType l = _left.StaticType;
            return new SequenceType(r.Item, r.AllowsZero || l.AllowsZero, r.AllowsMany || l.AllowsMany);
        }
    }

    public override Expression[] Children => new[] { _left, _right };

    /// <summary>The right operand's focus is the left's items, so only the left's focus reads, and the right's other reads, escape.</summary>
    protected override Dependencies ComputeDependencies() => _left.Dependencies | WithoutFocus(_right.Dependencies);

    internal Expression Left => _left;

    internal Expression Right => _right;

    private static OrderProperties ComputeOrder(Expression left, Expression right)
    {
        OrderProperties l = left.Order;
        if (left.StaticType.IsSingletonOrEmpty)
        {
            return right.Order;
        }

        const OrderProperties orderedDistinctPeer = OrderProperties.All;
        if (l != orderedDistinctPeer || right is not AxisStepExpression step)
        {
            return OrderProperties.None;
        }

        switch (step.Axis)
        {
            case Axis.Child:
            case Axis.Attribute:
            case Axis.Self:
            case Axis.Namespace:
                return OrderProperties.All;
            case Axis.Descendant:
            case Axis.DescendantOrSelf:
                return OrderProperties.Ordered | OrderProperties.Distinct;
            default:
                return OrderProperties.None;
        }
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        SequenceIterator left = _left.Iterate(context);
        if ((_right.Dependencies & Dependencies.Last) != 0)
        {
            // The right operand calls last(), so the size of the left sequence must be known.
            left = SequenceIterator.Of(left.ToArray());
        }

        SequenceIterator result = new PathIterator(left, _right, context);
        if (!_sortNeeded)
        {
            return result;
        }

        Item[] items = result.ToArray();
        if (items.Length < 2 || items[0] is not NodeItem)
        {
            return SequenceIterator.Of(items);
        }

        var nodes = new NodeItem[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            nodes[i] = (NodeItem)items[i];
        }

        int n = NodeSorter.SortDistinct(nodes, nodes.Length);
        var sorted = new Item[n];
        Array.Copy(nodes, sorted, n);
        return SequenceIterator.Of(sorted);
    }

    private sealed class PathIterator : SequenceIterator
    {
        private readonly SequenceIterator _left;
        private readonly Expression _right;
        private readonly DynamicContext _context;
        private readonly DynamicContext.SavedFocus _outer;
        private SequenceIterator? _current;
        private int _leftPosition;
        private bool? _nodes;

        public PathIterator(SequenceIterator left, Expression right, DynamicContext context)
        {
            _left = left;
            _right = right;
            _context = context;
            _outer = context.SaveFocus();
        }

        public override bool MoveNext()
        {
            while (true)
            {
                if (_current is not null && _current.MoveNext())
                {
                    Item item = _current.Current;
                    bool isNode = item is NodeItem;
                    _nodes ??= isNode;
                    if (_nodes != isNode)
                    {
                        throw ErrorCodes.CreateException(ErrorCodes.XPTY0018, "The result of a path step mixes nodes and atomic values.");
                    }

                    Current = item;
                    return true;
                }

                if (!_left.MoveNext())
                {
                    return false;
                }

                Item context = _left.Current;
                if (context is not NodeItem)
                {
                    throw ErrorCodes.CreateException(ErrorCodes.XPTY0019, "A step of a path expression other than the last yielded an atomic value.");
                }

                _leftPosition++;
                DynamicContext.SavedFocus saved = _context.SaveFocus();
                try
                {
                    // The size is known only when the left was buffered because the right reads last().
                    int size = _left.KnownLength >= 0 ? _leftPosition + _left.KnownLength : -1;
                    _context.SetFocus(context, _leftPosition, size, size >= 0 ? null : SizeProvider);
                    _current = _right.Iterate(_context);
                }
                finally
                {
                    _context.RestoreFocus(saved);
                }
            }
        }

        private int SizeProvider() =>
            throw new InvalidOperationException("last() was evaluated in a path step that was not analysed as depending on it.");
    }
}
