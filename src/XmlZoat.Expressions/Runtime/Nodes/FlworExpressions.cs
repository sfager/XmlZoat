using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>A compiled for, let or where clause of a FLWOR expression (XQuery 1.0 §3.8).</summary>
internal sealed class FlworClause
{
    private FlworClause(FlworClauseKind kind, int slot, int positionSlot, Expression expression, SequenceType? type)
    {
        Kind = kind;
        Slot = slot;
        PositionSlot = positionSlot;
        Expression = expression;
        Type = type;
    }

    public FlworClauseKind Kind { get; }

    public int Slot { get; }

    /// <summary>The frame slot of the positional variable, or -1.</summary>
    public int PositionSlot { get; }

    public Expression Expression { get; }

    /// <summary>The declared type of the variable: of each item for a <c>for</c>, of the whole value for a <c>let</c>.</summary>
    public SequenceType? Type { get; }

    public static FlworClause For(int slot, int positionSlot, Expression source, SequenceType? type) => new(FlworClauseKind.For, slot, positionSlot, source, type);

    public static FlworClause Let(int slot, Expression source, SequenceType? type) => new(FlworClauseKind.Let, slot, -1, source, type);

    public static FlworClause Where(Expression condition) => new(FlworClauseKind.Where, -1, -1, condition, null);
}

/// <summary>A compiled sort key of an <c>order by</c> clause.</summary>
internal sealed class FlworOrderSpec
{
    public FlworOrderSpec(Expression key, bool descending, bool emptyGreatest, ICollation collation)
    {
        Key = key;
        Descending = descending;
        EmptyGreatest = emptyGreatest;
        Collation = collation;
    }

    public Expression Key { get; }

    public bool Descending { get; }

    public bool EmptyGreatest { get; }

    public ICollation Collation { get; }
}

/// <summary>
/// A FLWOR expression (XQuery 1.0 §3.8). The clauses generate a stream of tuples by backtracking; each tuple
/// binds the frame slots of its variables. Without <c>order by</c> the result is produced lazily; with it the
/// tuples are collected, sorted stably and then returned.
/// </summary>
internal sealed class FlworExpression : Expression
{
    private readonly FlworClause[] _clauses;
    private readonly FlworOrderSpec[]? _order;
    private readonly Expression _return;
    private readonly JoinPlan?[] _joins;

    public FlworExpression(FlworClause[] clauses, FlworOrderSpec[]? order, Expression result)
    {
        _clauses = clauses;
        _order = order;
        _return = result;
        _joins = new JoinPlan?[clauses.Length];
        for (int i = 0; i + 1 < clauses.Length; i++)
        {
            _joins[i] = JoinPlan.For(clauses[i], clauses[i + 1]);
        }
    }

    public override SequenceType StaticType
    {
        get
        {
            SequenceType b = _return.StaticType;
            return b.Item is null ? SequenceType.Empty : new SequenceType(b.Item, allowsZero: true, allowsMany: true);
        }
    }

    public override Expression[] Children
    {
        get
        {
            var list = new List<Expression>();
            foreach (FlworClause c in _clauses)
            {
                list.Add(c.Expression);
            }

            if (_order is not null)
            {
                foreach (FlworOrderSpec o in _order)
                {
                    list.Add(o.Key);
                }
            }

            list.Add(_return);
            return list.ToArray();
        }
    }

    protected override Dependencies ComputeDependencies()
    {
        Dependencies d = Dependencies.Variables;
        foreach (Expression e in Children)
        {
            d |= e.Dependencies;
        }

        return d;
    }

    public override SequenceIterator Iterate(DynamicContext context) => new FlworIterator(this, context);

    private sealed class FlworIterator : SequenceIterator
    {
        private readonly FlworExpression _owner;
        private readonly DynamicContext _context;
        private readonly DynamicContext.SavedFocus _focus;
        private readonly SequenceIterator?[] _iterators;
        private readonly long[] _positions;
        private bool _started;
        private SequenceIterator? _inner;
        private Item[]? _sorted;
        private int _sortedIndex;

        public FlworIterator(FlworExpression owner, DynamicContext context)
        {
            _owner = owner;
            _context = context;
            _focus = context.SaveFocus();
            _iterators = new SequenceIterator?[owner._clauses.Length];
            _positions = new long[owner._clauses.Length];
        }

        public override bool MoveNext()
        {
            // The clauses and the return expression may read the focus the FLWOR was evaluated under, which the consumer may have changed since.
            DynamicContext.SavedFocus now = _context.SaveFocus();
            _context.RestoreFocus(_focus);
            try
            {
                return _owner._order is null ? MoveNextUnordered() : MoveNextOrdered();
            }
            finally
            {
                _context.RestoreFocus(now);
            }
        }

        private bool MoveNextUnordered()
        {
            while (true)
            {
                if (_inner is not null)
                {
                    if (_inner.MoveNext())
                    {
                        Current = _inner.Current;
                        return true;
                    }

                    _inner = null;
                }

                if (!NextTuple())
                {
                    return false;
                }

                _inner = _owner._return.Iterate(_context);
            }
        }

        private bool MoveNextOrdered()
        {
            if (_sorted is null)
            {
                _sorted = SortTuples();
            }

            if (_sortedIndex >= _sorted.Length)
            {
                return false;
            }

            Current = _sorted[_sortedIndex++];
            return true;
        }

        /// <summary>Advances to the next tuple that satisfies every clause, binding its variables; false when there is none.</summary>
        private bool NextTuple()
        {
            FlworClause[] clauses = _owner._clauses;
            int n = clauses.Length;
            int i;
            bool forward;
            if (!_started)
            {
                _started = true;
                i = 0;
                forward = true;
            }
            else
            {
                i = n - 1;
                forward = false;
            }

            while (true)
            {
                if (i < 0)
                {
                    return false;
                }

                if (i == n)
                {
                    return true;
                }

                FlworClause c = clauses[i];
                switch (c.Kind)
                {
                    case FlworClauseKind.Let:
                        if (forward)
                        {
                            Item[] value = c.Expression.Iterate(_context).ToArray();
                            CheckType(c, value);
                            _context.Variables[c.Slot] = new SequenceValue(value);
                            i++;
                        }
                        else
                        {
                            i--;
                        }

                        break;
                    case FlworClauseKind.Where:
                        if (forward && c.Expression.EffectiveBooleanValue(_context))
                        {
                            i++;
                        }
                        else
                        {
                            forward = false;
                            i--;
                        }

                        break;
                    default:
                        if (forward)
                        {
                            _iterators[i] = (SequenceIterator?)_owner._joins[i]?.Open(_context) ?? c.Expression.Iterate(_context);
                            _positions[i] = 0;
                        }

                        SequenceIterator source = _iterators[i]!;
                        if (source.MoveNext())
                        {
                            Item item = source.Current;
                            var single = new[] { item };
                            CheckType(c, single);
                            _context.Variables[c.Slot] = new SequenceValue(single);
                            if (c.PositionSlot >= 0)
                            {
                                _context.Variables[c.PositionSlot] = new SequenceValue(new Item[] { IntegerValue.Of(source is JoinIterator join ? join.Position : ++_positions[i]) });
                            }

                            forward = true;
                            i++;
                        }
                        else
                        {
                            _iterators[i] = null;
                            forward = false;
                            i--;
                        }

                        break;
                }
            }
        }

        private static void CheckType(FlworClause clause, Item[] value)
        {
            if (clause.Type is { } type && !type.Matches(value))
            {
                throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The value bound to the variable does not match the declared type " + type + ".");
            }
        }

        private Item[] SortTuples()
        {
            FlworOrderSpec[] specs = _owner._order!;
            var entries = new List<SortEntry>();
            while (NextTuple())
            {
                var keys = new AtomicValue?[specs.Length];
                for (int k = 0; k < specs.Length; k++)
                {
                    keys[k] = EvaluateKey(specs[k]);
                }

                entries.Add(new SortEntry(keys, _owner._return.Iterate(_context).ToArray(), entries.Count));
            }

            var cc = new ComparisonContext[specs.Length];
            for (int k = 0; k < specs.Length; k++)
            {
                cc[k] = new ComparisonContext(specs[k].Collation, _context.ImplicitTimezoneMinutes);
            }

            // A merge sort is stable, and unlike List.Sort it lets a comparison error (XPTY0004) escape unwrapped.
            SortEntry[] array = entries.ToArray();
            MergeSort(array, new SortEntry[array.Length], 0, array.Length, (x, y) =>
            {
                for (int k = 0; k < specs.Length; k++)
                {
                    int r = CompareKeys(x.Keys[k], y.Keys[k], specs[k], cc[k]);
                    if (r != 0)
                    {
                        return r;
                    }
                }

                return 0;
            });
            entries = new List<SortEntry>(array);

            var all = new List<Item>();
            foreach (SortEntry e in entries)
            {
                all.AddRange(e.Items);
            }

            return all.ToArray();
        }

        private static void MergeSort(SortEntry[] a, SortEntry[] scratch, int lo, int hi, Comparison<SortEntry> compare)
        {
            if (hi - lo < 2)
            {
                return;
            }

            int mid = lo + ((hi - lo) / 2);
            MergeSort(a, scratch, lo, mid, compare);
            MergeSort(a, scratch, mid, hi, compare);
            int i = lo, j = mid, k = lo;
            while (i < mid && j < hi)
            {
                scratch[k++] = compare(a[j], a[i]) < 0 ? a[j++] : a[i++];
            }

            while (i < mid)
            {
                scratch[k++] = a[i++];
            }

            while (j < hi)
            {
                scratch[k++] = a[j++];
            }

            Array.Copy(scratch, lo, a, lo, hi - lo);
        }

        /// <summary>The atomized key, or null for the empty sequence (XQuery 1.0 §3.8.3). More than one item is XPTY0004.</summary>
        private AtomicValue? EvaluateKey(FlworOrderSpec spec)
        {
            SequenceIterator it = Sequences.Atomize(spec.Key.Iterate(_context));
            if (!it.MoveNext())
            {
                return null;
            }

            var value = (AtomicValue)it.Current;
            if (it.MoveNext())
            {
                throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "An order by key must be a single atomic value or the empty sequence.");
            }

            return value.Type.IsSameOrDerivedFrom(XmlZoat.Core.Types.BuiltInTypes.UntypedAtomic) ? StringValue.Of(value.GetStringValue()) : value;
        }

        private static int CompareKeys(AtomicValue? a, AtomicValue? b, FlworOrderSpec spec, in ComparisonContext cc)
        {
            bool aEmpty = a is null || (a is NumericValue na && na.IsNaN);
            bool bEmpty = b is null || (b is NumericValue nb && nb.IsNaN);
            int result;
            if (aEmpty || bEmpty)
            {
                result = aEmpty && bEmpty ? 0 : aEmpty == spec.EmptyGreatest ? 1 : -1;
            }
            else
            {
                result = ValueComparer.CompareOrder(a!, b!, cc) ?? 0;
            }

            return spec.Descending ? -result : result;
        }

        private readonly struct SortEntry
        {
            public SortEntry(AtomicValue?[] keys, Item[] items, int index)
            {
                Keys = keys;
                Items = items;
                Index = index;
            }

            public AtomicValue?[] Keys { get; }

            public Item[] Items { get; }

            public int Index { get; }
        }
    }
}
