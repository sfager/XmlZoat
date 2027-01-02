using System;
using System.Numerics;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>Shared helpers for operators that take zero-or-one atomic operands.</summary>
internal static class Operands
{
    /// <summary>
    /// Atomizes <paramref name="operand"/> and returns its single value, or null for the empty sequence.
    /// More than one item is a type error (XPath 2.0 §2.4.2).
    /// </summary>
    public static AtomicValue? SingleAtomic(Expression operand, DynamicContext context, string what)
    {
        Item? item = operand.EvaluateItem(context);
        return item is null ? null : Sequences.Atomize(item);
    }

    /// <summary>Raises XPTY0004 for an operand whose value is not of a type the operator accepts.</summary>
    public static Exception TypeError(string message) => ErrorCodes.CreateException(ErrorCodes.XPTY0004, message);
}

/// <summary>A reference to a variable, bound to a frame slot at compile time (XPath 2.0 §3.1.2).</summary>
internal sealed class VariableReference : Expression
{
    private readonly int _slot;
    private readonly SequenceType _type;

    public VariableReference(int slot, SequenceType type)
    {
        _slot = slot;
        _type = type;
    }

    public int Slot => _slot;

    public override SequenceType StaticType => _type;

    protected override Dependencies LocalDependencies => Dependencies.Variables;

    public override SequenceIterator Iterate(DynamicContext context) => context.Variables[_slot].Iterate();
}

/// <summary>The context item expression <c>.</c> (XPath 2.0 §3.1.4).</summary>
internal sealed class ContextItemExpression : Expression
{
    public override SequenceType StaticType => SequenceType.OneItem;

    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(context.ContextItem);

    public override Item? EvaluateItem(DynamicContext context) => context.ContextItem;
}

/// <summary>The comma operator: the concatenation of its operands (XPath 2.0 §3.3.1).</summary>
internal sealed class SequenceExpression : Expression, ISequenceWriter
{
    private readonly Expression[] _parts;
    private readonly SequenceType _type;

    public SequenceExpression(Expression[] parts)
    {
        _parts = parts;
        _type = Combine(parts);
    }

    public override SequenceType StaticType => _type;

    public override Expression[] Children => _parts;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var iterators = new SequenceIterator[_parts.Length];
        for (int i = 0; i < iterators.Length; i++)
        {
            iterators[i] = _parts[i].Iterate(context);
        }

        return new ConcatIterator(iterators);
    }

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink)
    {
        foreach (Expression part in _parts)
        {
            ConstructorSupport.WriteSequence(part, context, sink);
        }
    }

    private static SequenceType Combine(Expression[] parts)
    {
        ItemType? item = null;
        bool zero = true;
        int possibleItems = 0;
        bool many = false;
        foreach (Expression part in parts)
        {
            SequenceType t = part.StaticType;
            if (t.Item is null)
            {
                continue;
            }

            item = item is null ? t.Item : Union(item, t.Item);
            zero &= t.AllowsZero;
            many |= t.AllowsMany;
            possibleItems++;
        }

        if (item is null)
        {
            return SequenceType.Empty;
        }

        return new SequenceType(item, zero, many || possibleItems > 1);
    }

    /// <summary>The nearest item type that both arguments are a subtype of.</summary>
    public static ItemType Union(ItemType a, ItemType b)
    {
        if (a.IsSubtypeOf(b))
        {
            return b;
        }

        if (b.IsSubtypeOf(a))
        {
            return a;
        }

        if (a.IsNode && b.IsNode)
        {
            return ItemType.AnyNode;
        }

        return a.IsAtomic && b.IsAtomic ? ItemType.AnyAtomic : ItemType.AnyItem;
    }
}

/// <summary>The conditional expression (XPath 2.0 §3.8).</summary>
internal sealed class IfExpression : Expression, ISequenceWriter
{
    private readonly Expression _condition;
    private readonly Expression _then;
    private readonly Expression _else;

    public IfExpression(Expression condition, Expression then, Expression otherwise)
    {
        _condition = condition;
        _then = then;
        _else = otherwise;
    }

    public override SequenceType StaticType
    {
        get
        {
            SequenceType a = _then.StaticType;
            SequenceType b = _else.StaticType;
            if (a.Item is null)
            {
                return b.WithOccurrence(allowsZero: true, b.AllowsMany);
            }

            if (b.Item is null)
            {
                return a.WithOccurrence(allowsZero: true, a.AllowsMany);
            }

            return new SequenceType(SequenceExpression.Union(a.Item, b.Item), a.AllowsZero || b.AllowsZero, a.AllowsMany || b.AllowsMany);
        }
    }

    public override Expression[] Children => new[] { _condition, _then, _else };

    public override SequenceIterator Iterate(DynamicContext context) =>
        (_condition.EffectiveBooleanValue(context) ? _then : _else).Iterate(context);

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink) =>
        ConstructorSupport.WriteSequence(_condition.EffectiveBooleanValue(context) ? _then : _else, context, sink);

    public override Item? EvaluateItem(DynamicContext context) =>
        (_condition.EffectiveBooleanValue(context) ? _then : _else).EvaluateItem(context);

    public override bool EffectiveBooleanValue(DynamicContext context) =>
        (_condition.EffectiveBooleanValue(context) ? _then : _else).EffectiveBooleanValue(context);
}

/// <summary>The <c>and</c> and <c>or</c> expressions (XPath 2.0 §3.6). Operands are evaluated left to right and the second is skipped when the first decides the result.</summary>
internal sealed class LogicalExpression : Expression
{
    private readonly bool _isAnd;
    private readonly Expression _left;
    private readonly Expression _right;

    public LogicalExpression(bool isAnd, Expression left, Expression right)
    {
        _isAnd = isAnd;
        _left = left;
        _right = right;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _left, _right };

    public bool IsAnd => _isAnd;

    public Expression Left => _left;

    public override bool EffectiveBooleanValue(DynamicContext context) =>
        _isAnd
            ? _left.EffectiveBooleanValue(context) && _right.EffectiveBooleanValue(context)
            : _left.EffectiveBooleanValue(context) || _right.EffectiveBooleanValue(context);

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(BooleanValue.Of(EffectiveBooleanValue(context)));
}

/// <summary>The range expression <c>a to b</c> (XPath 2.0 §3.3).</summary>
internal sealed class RangeExpression : Expression
{
    private readonly Expression _from;
    private readonly Expression _to;

    public RangeExpression(Expression from, Expression to)
    {
        _from = from;
        _to = to;
    }

    public override SequenceType StaticType => new(new AtomicItemType(BuiltInTypes.Integer), allowsZero: true, allowsMany: true);

    public override Expression[] Children => new[] { _from, _to };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (!TryBound(_from, context, out BigInteger from) | !TryBound(_to, context, out BigInteger to) || from > to)
        {
            return SequenceIterator.Empty;
        }

        if (from == to)
        {
            return SequenceIterator.Of(IntegerValue.Of(from, BuiltInTypes.Integer));
        }

        if (from >= long.MinValue && to <= long.MaxValue)
        {
            return new RangeIterator((long)from, (long)to);
        }

        // A range beyond the long domain is enumerated lazily, so a comparison can stop at the first match.
        return new BigRangeIterator(from, to);
    }

    private static bool TryBound(Expression operand, DynamicContext context, out BigInteger value)
    {
        value = BigInteger.Zero;
        AtomicValue? v = Operands.SingleAtomic(operand, context, "an operand of 'to'");
        if (v is null)
        {
            return false;
        }

        if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            v = Core.Types.Casting.AtomicCaster.Cast(v, BuiltInTypes.Integer, Core.Types.Casting.CastContext.Default);
        }

        if (v is not IntegerValue i)
        {
            throw Operands.TypeError("An operand of 'to' must be an xs:integer, not " + v.Type.DisplayName + ".");
        }

        value = i.ToBigInteger();
        return true;
    }

    private sealed class BigRangeIterator : SequenceIterator
    {
        private readonly BigInteger _last;
        private BigInteger _next;
        private bool _done;

        public BigRangeIterator(BigInteger first, BigInteger last)
        {
            _next = first;
            _last = last;
        }

        public override bool MoveNext()
        {
            if (_done)
            {
                return false;
            }

            Current = IntegerValue.Of(_next, BuiltInTypes.Integer);
            if (_next == _last)
            {
                _done = true;
            }
            else
            {
                _next += BigInteger.One;
            }

            return true;
        }
    }

    private sealed class RangeIterator : SequenceIterator
    {
        private readonly long _last;
        private long _next;
        private bool _done;

        public RangeIterator(long first, long last)
        {
            _next = first;
            _last = last;
        }

        public override int KnownLength
        {
            get
            {
                if (_done)
                {
                    return 0;
                }

                // Compute in decimal so a range spanning most of the long domain cannot overflow.
                decimal remaining = (decimal)_last - _next + 1;
                return remaining > int.MaxValue ? -1 : (int)remaining;
            }
        }

        public override bool MoveNext()
        {
            if (_done)
            {
                return false;
            }

            Current = IntegerValue.Of(_next);
            if (_next == _last)
            {
                _done = true;
            }
            else
            {
                _next++;
            }

            return true;
        }
    }
}
