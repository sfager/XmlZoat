using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>Value comparison <c>eq ne lt le gt ge</c> (XPath 2.0 §3.5.1).</summary>
internal sealed class ValueComparison : Expression
{
    private readonly ComparisonOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;
    private readonly ICollation _collation;

    public ValueComparison(ComparisonOperator op, Expression left, Expression right, ICollation collation)
    {
        _operator = op;
        _left = left;
        _right = right;
        _collation = collation;
    }

    public override SequenceType StaticType =>
        _left.StaticType.AllowsZero || _right.StaticType.AllowsZero
            ? new SequenceType(new AtomicItemType(BuiltInTypes.Boolean), allowsZero: true, allowsMany: false)
            : SequenceType.Boolean;

    public override Expression[] Children => new[] { _left, _right };

    public override Item? EvaluateItem(DynamicContext context)
    {
        AtomicValue? a = Operands.SingleAtomic(_left, context, "an operand of a value comparison");
        if (a is null)
        {
            return null;
        }

        AtomicValue? b = Operands.SingleAtomic(_right, context, "an operand of a value comparison");
        if (b is null)
        {
            return null;
        }

        return BooleanValue.Of(Compare(a, b, context));
    }

    public override bool EffectiveBooleanValue(DynamicContext context) => EvaluateItem(context) is BooleanValue { Value: true };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? r = EvaluateItem(context);
        return r is null ? SequenceIterator.Empty : SequenceIterator.Of(r);
    }

    private bool Compare(AtomicValue a, AtomicValue b, DynamicContext context)
    {
        // untypedAtomic operands are treated as strings (XPath 2.0 §3.5.1).
        if (a.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            a = StringValue.Of(a.GetStringValue());
        }

        if (b.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            b = StringValue.Of(b.GetStringValue());
        }

        return ValueComparer.Compare(a, _operator, b, new ComparisonContext(_collation, context.ImplicitTimezoneMinutes));
    }
}

/// <summary>General comparison <c>= != &lt; &lt;= &gt; &gt;=</c>: true if some pair of atomized items compares true (XPath 2.0 §3.5.2).</summary>
internal sealed class GeneralComparison : Expression
{
    private readonly ComparisonOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;
    private readonly ICollation _collation;

    public GeneralComparison(ComparisonOperator op, Expression left, Expression right, ICollation collation)
    {
        _operator = op;
        _left = left;
        _right = right;
        _collation = collation;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _left, _right };

    public Expression Left => _left;

    public Expression Right => _right;

    /// <summary>Whether this is <c>=</c> under the code point collation, where strings are equal only if they are the same characters.</summary>
    public bool IsCodepointEquality => _operator == ComparisonOperator.Eq && _collation is CodepointCollation;

    public override bool EffectiveBooleanValue(DynamicContext context)
    {
        SequenceIterator left = Sequences.Atomize(_left.Iterate(context));
        if (!left.MoveNext())
        {
            // Not even the right operand needs evaluating: no pair exists.
            return false;
        }

        var cc = new ComparisonContext(_collation, context.ImplicitTimezoneMinutes);
        var only = (AtomicValue)left.Current;
        if (!left.MoveNext())
        {
            // One left item: stream the right operand so a match stops it, and a huge range is not materialized.
            SequenceIterator rightItems = Sequences.Atomize(_right.Iterate(context));
            while (rightItems.MoveNext())
            {
                if (ComparePair(only, (AtomicValue)rightItems.Current, cc))
                {
                    return true;
                }
            }

            return false;
        }

        Item[] right = Sequences.Atomize(_right.Iterate(context)).ToArray();
        if (right.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < right.Length; i++)
        {
            if (ComparePair(only, (AtomicValue)right[i], cc))
            {
                return true;
            }
        }

        do
        {
            var a = (AtomicValue)left.Current;
            for (int i = 0; i < right.Length; i++)
            {
                if (ComparePair(a, (AtomicValue)right[i], cc))
                {
                    return true;
                }
            }
        }
        while (left.MoveNext());

        return false;
    }

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(BooleanValue.Of(EffectiveBooleanValue(context)));

    private bool ComparePair(AtomicValue a, AtomicValue b, in ComparisonContext cc)
    {
        bool aUntyped = a.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic);
        bool bUntyped = b.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic);
        if (aUntyped && bUntyped)
        {
            a = StringValue.Of(a.GetStringValue());
            b = StringValue.Of(b.GetStringValue());
        }
        else if (aUntyped)
        {
            a = ConvertUntyped(a, b);
        }
        else if (bUntyped)
        {
            b = ConvertUntyped(b, a);
        }

        return ValueComparer.Compare(a, _operator, b, cc);
    }

    /// <summary>Converts an untypedAtomic operand per XPath 2.0 §3.5.2: to xs:double against a number, otherwise to the other operand's type.</summary>
    private static AtomicValue ConvertUntyped(AtomicValue untyped, AtomicValue other)
    {
        AtomicType target = other is NumericValue ? BuiltInTypes.Double : other.Type.CastPrimitive;
        if (other.Type.IsSameOrDerivedFrom(BuiltInTypes.String) || other.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI))
        {
            return StringValue.Of(untyped.GetStringValue());
        }

        return AtomicCaster.Cast(untyped, target, CastContext.Default);
    }
}

/// <summary>Node comparison <c>is &lt;&lt; &gt;&gt;</c> (XPath 2.0 §3.5.3).</summary>
internal sealed class NodeComparison : Expression
{
    private readonly BinaryKind _kind;
    private readonly Expression _left;
    private readonly Expression _right;

    internal enum BinaryKind
    {
        Is,
        Precedes,
        Follows,
    }

    public NodeComparison(BinaryKind kind, Expression left, Expression right)
    {
        _kind = kind;
        _left = left;
        _right = right;
    }

    public override SequenceType StaticType => new(new AtomicItemType(BuiltInTypes.Boolean), allowsZero: true, allowsMany: false);

    public override Expression[] Children => new[] { _left, _right };

    public override Item? EvaluateItem(DynamicContext context)
    {
        NodeItem? a = Operand(_left, context);
        if (a is null)
        {
            return null;
        }

        NodeItem? b = Operand(_right, context);
        if (b is null)
        {
            return null;
        }

        return BooleanValue.Of(_kind switch
        {
            BinaryKind.Is => a.Equals(b),
            BinaryKind.Precedes => NodeOrder.Compare(a, b) < 0,
            _ => NodeOrder.Compare(a, b) > 0,
        });
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? r = EvaluateItem(context);
        return r is null ? SequenceIterator.Empty : SequenceIterator.Of(r);
    }

    private static NodeItem? Operand(Expression e, DynamicContext context)
    {
        Item? item = e.EvaluateItem(context);
        return item switch
        {
            null => null,
            NodeItem n => n,
            _ => throw Operands.TypeError("An operand of a node comparison must be a node."),
        };
    }
}

/// <summary><c>union</c>, <c>|</c>, <c>intersect</c> and <c>except</c> (XPath 2.0 §3.3.3). Results are in document order without duplicates.</summary>
internal sealed class SetExpression : Expression
{
    private readonly SetKind _kind;
    private readonly Expression _left;
    private readonly Expression _right;

    internal enum SetKind
    {
        Union,
        Intersect,
        Except,
    }

    public SetExpression(SetKind kind, Expression left, Expression right)
    {
        _kind = kind;
        _left = left;
        _right = right;
    }

    public override SequenceType StaticType => SequenceType.Nodes;

    public override OrderProperties Order => OrderProperties.Ordered | OrderProperties.Distinct;

    public override Expression[] Children => new[] { _left, _right };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] a = _left.Iterate(context).ToArray();
        Item[] b = _right.Iterate(context).ToArray();
        string what = _kind == SetKind.Union ? "'union'" : _kind == SetKind.Intersect ? "'intersect'" : "'except'";
        if (_kind == SetKind.Union)
        {
            var all = new Item[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return SequenceIterator.Of(NodeSorter.SortDistinctItems(all, ErrorCodes.XPTY0004, what));
        }

        Item[] left = NodeSorter.SortDistinctItems(a, ErrorCodes.XPTY0004, what);
        Item[] right = NodeSorter.SortDistinctItems(b, ErrorCodes.XPTY0004, what);
        var inRight = new HashSet<NodeItem>();
        foreach (Item i in right)
        {
            inRight.Add((NodeItem)i);
        }

        var kept = new List<Item>(left.Length);
        foreach (Item i in left)
        {
            if (inRight.Contains((NodeItem)i) == (_kind == SetKind.Intersect))
            {
                kept.Add(i);
            }
        }

        return SequenceIterator.Of(kept.ToArray());
    }
}
