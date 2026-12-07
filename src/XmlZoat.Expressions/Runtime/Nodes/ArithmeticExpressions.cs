using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>A binary arithmetic expression (XPath 2.0 §3.4). An empty operand gives the empty sequence; more than one item is XPTY0004.</summary>
internal sealed class ArithmeticExpression : Expression
{
    private readonly ArithmeticOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;

    public ArithmeticExpression(ArithmeticOperator op, Expression left, Expression right)
    {
        _operator = op;
        _left = left;
        _right = right;
    }

    public override Expression[] Children => new[] { _left, _right };

    public override SequenceType StaticType
    {
        get
        {
            bool zero = _left.StaticType.AllowsZero || _right.StaticType.AllowsZero;
            AtomicType? numeric = ResultType(_operator, _left.StaticType, _right.StaticType);
            return new SequenceType(numeric is null ? ItemType.AnyAtomic : new AtomicItemType(numeric), zero, allowsMany: false);
        }
    }

    public override Item? EvaluateItem(DynamicContext context)
    {
        AtomicValue? a = Operands.SingleAtomic(_left, context, "an operand of an arithmetic expression");
        if (a is null)
        {
            return null;
        }

        AtomicValue? b = Operands.SingleAtomic(_right, context, "an operand of an arithmetic expression");
        return b is null ? null : Arithmetic.Evaluate(_operator, a, b, context.ImplicitTimezoneMinutes);
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? r = EvaluateItem(context);
        return r is null ? SequenceIterator.Empty : SequenceIterator.Of(r);
    }

    /// <summary>The result type when both operands are statically numeric, or null when it depends on run-time types.</summary>
    private static AtomicType? ResultType(ArithmeticOperator op, SequenceType l, SequenceType r)
    {
        if (l.Item is not AtomicItemType a || r.Item is not AtomicItemType b)
        {
            return null;
        }

        int rank = Rank(a.Type), other = Rank(b.Type);
        if (rank < 0 || other < 0)
        {
            return null;
        }

        int top = rank > other ? rank : other;
        if (op == ArithmeticOperator.IntegerDivide)
        {
            return BuiltInTypes.Integer;
        }

        return top switch
        {
            0 => op == ArithmeticOperator.Divide ? BuiltInTypes.Decimal : BuiltInTypes.Integer,
            1 => BuiltInTypes.Decimal,
            2 => BuiltInTypes.Float,
            _ => BuiltInTypes.Double,
        };
    }

    /// <summary>0 integer, 1 decimal, 2 float, 3 double (including untypedAtomic, which becomes double), or -1 when not known to be numeric.</summary>
    private static int Rank(AtomicType t)
    {
        if (t.IsSameOrDerivedFrom(BuiltInTypes.Integer))
        {
            return 0;
        }

        if (t.IsSameOrDerivedFrom(BuiltInTypes.Decimal))
        {
            return 1;
        }

        if (t.IsSameOrDerivedFrom(BuiltInTypes.Float))
        {
            return 2;
        }

        return t.IsSameOrDerivedFrom(BuiltInTypes.Double) || t.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) ? 3 : -1;
    }
}

/// <summary>Unary minus and plus (XPath 2.0 §3.4).</summary>
internal sealed class UnaryExpression : Expression
{
    private readonly bool _negate;
    private readonly Expression _operand;

    public UnaryExpression(bool negate, Expression operand)
    {
        _negate = negate;
        _operand = operand;
    }

    public override Expression[] Children => new[] { _operand };

    public override SequenceType StaticType => new(ItemType.AnyAtomic, _operand.StaticType.AllowsZero, allowsMany: false);

    public override Item? EvaluateItem(DynamicContext context)
    {
        AtomicValue? v = Operands.SingleAtomic(_operand, context, "the operand of a unary operator");
        return v is null ? null : Arithmetic.Unary(_negate, v);
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? r = EvaluateItem(context);
        return r is null ? SequenceIterator.Empty : SequenceIterator.Of(r);
    }
}
