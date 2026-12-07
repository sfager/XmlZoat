using System;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime;

/// <summary>
/// A compiled expression (design.md Section 9). Every expression can <see cref="Iterate"/>; the others
/// have defaults built on it and are overridden where a node can do better without building a sequence.
/// Compiled expressions are immutable and thread-safe: all state lives in the <see cref="DynamicContext"/>.
/// </summary>
internal abstract class Expression
{
    private int _dependencies = -1;

    /// <summary>
    /// What is statically known about the result (design.md Section 8, "Static analysis" step 3).
    /// Defaults to <c>item()*</c>; nodes override it with something narrower.
    /// </summary>
    public virtual SequenceType StaticType => SequenceType.AnyItems;

    /// <summary>
    /// What is known about the order of node results, used to skip document-order sorting
    /// (design.md Section 8, "Special properties"). A result of at most one item has every property.
    /// </summary>
    public virtual OrderProperties Order => StaticType.IsSingletonOrEmpty ? OrderProperties.All : OrderProperties.None;

    /// <summary>The direct sub-expressions, for analyses that walk the tree.</summary>
    public virtual Expression[] Children => Array.Empty<Expression>();

    /// <summary>What this node itself reads from the dynamic context, not counting <see cref="Children"/>.</summary>
    protected virtual Dependencies LocalDependencies => Dependencies.None;

    /// <summary>
    /// The parts of the dynamic context this expression reads, including its sub-expressions. An
    /// expression with none is context-free and can be pre-evaluated (design.md Section 8, optimiser).
    /// </summary>
    public Dependencies Dependencies
    {
        get
        {
            if (_dependencies < 0)
            {
                _dependencies = (int)ComputeDependencies();
            }

            return (Dependencies)_dependencies;
        }
    }

    /// <summary>
    /// Computes <see cref="Dependencies"/>. The default is the node's own reads plus its children's;
    /// expressions that bind the focus for a child override it with <see cref="WithoutFocus"/>.
    /// </summary>
    protected virtual Dependencies ComputeDependencies()
    {
        Dependencies all = LocalDependencies;
        foreach (Expression child in Children)
        {
            all |= child.Dependencies;
        }

        return all;
    }

    /// <summary>
    /// The dependencies this expression leaves for its enclosing expression: a step or filter binds the
    /// focus for its predicates, so what they read of it does not escape.
    /// </summary>
    protected static Dependencies WithoutFocus(Dependencies d) => d & ~(Dependencies.ContextItem | Dependencies.Position | Dependencies.Last);

    /// <summary>Evaluates to a lazy sequence.</summary>
    public abstract SequenceIterator Iterate(DynamicContext context);

    /// <summary>
    /// Evaluates an expression known to give at most one item; null for the empty sequence. The default
    /// reads two items to enforce the cardinality, so callers use it only when the static type allows it.
    /// </summary>
    public virtual Item? EvaluateItem(DynamicContext context) =>
        Sequences.ZeroOrOne(Iterate(context), "the result of this expression");

    /// <summary>The effective boolean value of the result (XPath 2.0 §2.4.3), reading as few items as possible.</summary>
    public virtual bool EffectiveBooleanValue(DynamicContext context) => Sequences.EffectiveBooleanValue(Iterate(context));

    /// <summary>Pushes the result to <paramref name="output"/>. Atomic items become text nodes, adjacent ones space-separated (XSLT 2.0 §5.7.1).</summary>
    public virtual void Process(DynamicContext context, IXdmEventSink output)
    {
        SequenceIterator it = Iterate(context);
        bool previousAtomic = false;
        while (it.MoveNext())
        {
            Item item = it.Current;
            if (item is NodeItem node)
            {
                if (node.NodeKind == NodeKind.Document)
                {
                    // A document node in content is replaced by its children (XQuery 1.0 §3.7.1.3).
                    foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
                    {
                        TreeReplay.Replay(child, output);
                    }
                }
                else
                {
                    TreeReplay.Replay(node, output);
                }

                previousAtomic = false;
            }
            else
            {
                if (previousAtomic)
                {
                    output.Text(" ".AsSpan());
                }

                output.Text(item.GetStringValue().AsSpan());
                previousAtomic = true;
            }
        }
    }
}

/// <summary>Guarantees about node results that let a path skip sorting (design.md Section 8, "Special properties").</summary>
[Flags]
internal enum OrderProperties
{
    None = 0,

    /// <summary>Nodes come in document order.</summary>
    Ordered = 1,

    /// <summary>No node appears twice.</summary>
    Distinct = 2,

    /// <summary>No node is an ancestor of another, so their subtrees are disjoint.</summary>
    Peer = 4,

    /// <summary>All three.</summary>
    All = Ordered | Distinct | Peer,
}

/// <summary>The parts of the dynamic context an expression reads (design.md Section 8).</summary>
[Flags]
internal enum Dependencies
{
    None = 0,
    ContextItem = 1,
    Position = 2,
    Last = 4,
    Variables = 8,

    /// <summary>The expression depends on something that can change between evaluations of the same inputs (the current time, a random source).</summary>
    NonDeterministic = 16,
}

/// <summary>An expression that returns a fixed sequence.</summary>
internal sealed class ConstantExpression : Expression
{
    private readonly Item[] _items;

    public ConstantExpression(Item[] items) => _items = items;

    public ConstantExpression(Item item) => _items = new[] { item };

    public static ConstantExpression Empty { get; } = new(System.Array.Empty<Item>());

    public override SequenceType StaticType
    {
        get
        {
            if (_items.Length == 0)
            {
                return SequenceType.Empty;
            }

            ItemType item = _items[0] is AtomicValue a ? new AtomicItemType(a.Type) : _items[0] is NodeItem ? ItemType.AnyNode : ItemType.AnyItem;
            for (int i = 1; i < _items.Length; i++)
            {
                if (!item.Matches(_items[i]))
                {
                    item = _items[i] is AtomicValue && item.IsAtomic ? ItemType.AnyAtomic : ItemType.AnyItem;
                }
            }

            return new SequenceType(item, allowsZero: false, allowsMany: _items.Length > 1);
        }
    }

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(_items);

    public override Item? EvaluateItem(DynamicContext context) => _items.Length == 0 ? null : _items.Length == 1 ? _items[0] : base.EvaluateItem(context);
}
