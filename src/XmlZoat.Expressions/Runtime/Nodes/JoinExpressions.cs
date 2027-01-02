using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// A <c>for</c> clause whose <c>where</c> clause starts with an equality between something read from its variable (the key) and
/// something that is not (the probe). The items of the source are indexed by their keys, so that each evaluation binds only the
/// items the probe can be equal to. The <c>where</c> clause still runs on every one bound, so the index only has to miss none.
/// </summary>
internal sealed class JoinPlan
{
    // A source smaller than this is quicker to loop over than to index.
    private const int SmallSource = 8;

    private readonly Expression _source;
    private readonly Expression _key;
    private readonly Expression _probe;
    private readonly int _slot;
    private readonly int[] _inputs;

    private JoinPlan(Expression source, Expression key, Expression probe, int slot, int[] inputs)
    {
        _source = source;
        _key = key;
        _probe = probe;
        _slot = slot;
        _inputs = inputs;
    }

    /// <summary>
    /// The plan for a <c>for</c> clause followed by <paramref name="where"/>, or null. Only expressions listed in <see cref="Reads"/>
    /// are taken: they construct no nodes, cannot see positions and give the same result while their variables and the context item
    /// stay as they are.
    /// </summary>
    public static JoinPlan? For(FlworClause clause, FlworClause where)
    {
        if (clause.Kind != FlworClauseKind.For || where.Kind != FlworClauseKind.Where || clause.Type is not null)
        {
            return null;
        }

        // Only the first operand of an and: skipping an item then skips nothing that would have been evaluated for it.
        Expression condition = where.Expression;
        while (condition is LogicalExpression { IsAnd: true } and)
        {
            condition = and.Left;
        }

        if (condition is not GeneralComparison { IsCodepointEquality: true } equality)
        {
            return null;
        }

        var sourceReads = new HashSet<int>();
        if (!Reads(clause.Expression, sourceReads) || sourceReads.Contains(clause.Slot))
        {
            return null;
        }

        return Plan(equality.Left, equality.Right) ?? Plan(equality.Right, equality.Left);

        JoinPlan? Plan(Expression key, Expression probe)
        {
            var keyReads = new HashSet<int>();
            var probeReads = new HashSet<int>();
            if (!Reads(key, keyReads) || !Reads(probe, probeReads) || !StartsAt(key, clause.Slot) || keyReads.Count != 1
                || probeReads.Contains(clause.Slot) || (clause.PositionSlot >= 0 && probeReads.Contains(clause.PositionSlot)))
            {
                return null;
            }

            var inputs = new int[sourceReads.Count];
            sourceReads.CopyTo(inputs);
            return new JoinPlan(clause.Expression, key, probe, clause.Slot, inputs);
        }
    }

    /// <summary>Collects the local variables <paramref name="expression"/> reads; false if it is not of a kind a plan may hold.</summary>
    private static bool Reads(Expression expression, HashSet<int> slots)
    {
        switch (expression)
        {
            case VariableReference variable:
                slots.Add(variable.Slot);
                return true;
            case GlobalVariableReference:
            case ConstantExpression:
            case RootExpression:
            case ContextItemExpression:
                return true;
            case AxisStepExpression step:
                return step.Children.Length == 0;
            case PathExpression path:
                return Reads(path.Left, slots) && Reads(path.Right, slots);
            default:
                return false;
        }
    }

    private static bool StartsAt(Expression expression, int slot)
    {
        while (expression is PathExpression path)
        {
            expression = path.Left;
        }

        return expression is VariableReference variable && variable.Slot == slot;
    }

    /// <summary>
    /// The items the clause is to bind, or null to loop over the source. The index is built when the source is met a second time
    /// with the same inputs, so a clause that runs once costs no more than the loop.
    /// </summary>
    public JoinIterator? Open(DynamicContext context)
    {
        Item? focus = context.HasFocus ? context.ContextItem : null;
        Dictionary<JoinPlan, JoinState> states = context.JoinStates;
        if (!states.TryGetValue(this, out JoinState? state) || !state.IsFor(focus, _inputs, context.Variables))
        {
            states[this] = new JoinState(focus, _inputs, context.Variables);
            return null;
        }

        if (!state.Built)
        {
            // The index is published only when complete, so an evaluation inside this one loops.
            state.Built = true;
            state.Index = Build(context);
        }

        if (state.Index is not { } index || Probe(context, index) is not { } candidates)
        {
            return null;
        }

        context.CountJoinLookup();
        return new JoinIterator(index.Items, candidates);
    }

    /// <summary>The index of the source, or null if it cannot be indexed: it is small, a key is not a string, or evaluating it failed.</summary>
    private JoinIndex? Build(DynamicContext context)
    {
        try
        {
            Item[] items = _source.Iterate(context).ToArray();
            if (items.Length < SmallSource)
            {
                return null;
            }

            var positions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < items.Length; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                context.Variables[_slot] = new SequenceValue(new[] { items[i] });
                SequenceIterator keys = Sequences.Atomize(_key.Iterate(context));
                while (keys.MoveNext())
                {
                    if (AsString((AtomicValue)keys.Current) is not { } key)
                    {
                        return null;
                    }

                    if (!positions.TryGetValue(key, out List<int>? list))
                    {
                        positions.Add(key, list = new List<int>(1));
                    }

                    if (list.Count == 0 || list[list.Count - 1] != i)
                    {
                        list.Add(i);
                    }
                }
            }

            return new JoinIndex(items, positions);
        }
        catch (XmlZoatException)
        {
            // The loop raises the error if it gets that far; a caller that stops early may never reach the item.
            return null;
        }
    }

    /// <summary>The positions, in source order, of the items with a key equal to a value of the probe; null if the loop must decide.</summary>
    private List<int>? Probe(DynamicContext context, JoinIndex index)
    {
        try
        {
            List<int>? found = null;
            bool merged = false;
            SequenceIterator values = Sequences.Atomize(_probe.Iterate(context));
            while (values.MoveNext())
            {
                if (AsString((AtomicValue)values.Current) is not { } value)
                {
                    return null;
                }

                if (!index.Positions.TryGetValue(value, out List<int>? list))
                {
                    continue;
                }

                if (found is null)
                {
                    found = list;
                    continue;
                }

                if (!merged)
                {
                    found = new List<int>(found);
                    merged = true;
                }

                found.AddRange(list);
            }

            if (merged)
            {
                found!.Sort();
                int kept = 1;
                for (int i = 1; i < found.Count; i++)
                {
                    if (found[i] != found[kept - 1])
                    {
                        found[kept++] = found[i];
                    }
                }

                found.RemoveRange(kept, found.Count - kept);
            }

            return found ?? new List<int>();
        }
        catch (XmlZoatException)
        {
            return null;
        }
    }

    /// <summary>The text of a value that <c>=</c> compares as a string against another such value (XPath 2.0 §3.5.2), else null.</summary>
    private static string? AsString(AtomicValue value) =>
        value.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) || value.Type.IsSameOrDerivedFrom(BuiltInTypes.String) || value.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI)
            ? value.GetStringValue()
            : null;
}

/// <summary>The items of a source and, for each key, their positions.</summary>
internal sealed class JoinIndex
{
    public JoinIndex(Item[] items, Dictionary<string, List<int>> positions)
    {
        Items = items;
        Positions = positions;
    }

    public Item[] Items { get; }

    public Dictionary<string, List<int>> Positions { get; }
}

/// <summary>What one run holds for a plan: the inputs its source was last evaluated with, and the index once it is built.</summary>
internal sealed class JoinState
{
    private readonly Item? _focus;
    private readonly Item[][] _values;

    public JoinState(Item? focus, int[] inputs, SequenceValue[] variables)
    {
        _focus = focus;
        _values = new Item[inputs.Length][];
        for (int i = 0; i < inputs.Length; i++)
        {
            _values[i] = variables[inputs[i]].Items;
        }
    }

    public bool Built { get; set; }

    public JoinIndex? Index { get; set; }

    /// <summary>Whether the context item is the same node and every variable is still bound to the same value.</summary>
    public bool IsFor(Item? focus, int[] inputs, SequenceValue[] variables)
    {
        if (!(_focus is NodeItem node ? node.Equals(focus) : ReferenceEquals(_focus, focus)))
        {
            return false;
        }

        for (int i = 0; i < inputs.Length; i++)
        {
            if (!ReferenceEquals(_values[i], variables[inputs[i]].Items))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>The candidate items of a join, each with its position in the source.</summary>
internal sealed class JoinIterator : SequenceIterator
{
    private readonly Item[] _items;
    private readonly List<int> _candidates;
    private int _next;

    public JoinIterator(Item[] items, List<int> candidates)
    {
        _items = items;
        _candidates = candidates;
    }

    /// <summary>The position of the current item in the source, from 1.</summary>
    public int Position { get; private set; }

    public override bool MoveNext()
    {
        if (_next >= _candidates.Count)
        {
            return false;
        }

        int index = _candidates[_next++];
        Position = index + 1;
        Current = _items[index];
        return true;
    }
}
