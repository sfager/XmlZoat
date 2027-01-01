using System;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// Applies the function conversion rules to an argument (XPath 2.0 §3.1.5.2): atomization when an atomic type
/// is expected, <c>xs:untypedAtomic</c> cast to the expected type, numeric and <c>xs:anyURI</c> promotion, then a
/// check against the expected type and cardinality (XPTY0004 on failure).
/// </summary>
internal sealed class ArgumentConversion : Expression
{
    private readonly Expression _argument;
    private readonly SequenceType _expected;

    public ArgumentConversion(Expression argument, SequenceType expected)
    {
        _argument = argument;
        _expected = expected;
    }

    public override SequenceType StaticType => _expected;

    public override Expression[] Children => new[] { _argument };

    public override OrderProperties Order => _argument.Order;

    public override SequenceIterator Iterate(DynamicContext context) => new ConvertingIterator(_argument.Iterate(context), _expected);

    public override Item? EvaluateItem(DynamicContext context)
    {
        if (_expected.AllowsMany)
        {
            return base.EvaluateItem(context);
        }

        Item? item = _argument.EvaluateItem(context);
        if (item is null)
        {
            return _expected.AllowsZero ? null : throw Mismatch("an empty sequence");
        }

        return ConvertItem(item, _expected.Item!);
    }

    private static XmlZoatException Mismatch(string what) =>
        ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The argument does not match the required type: " + what + ".");

    /// <summary>Converts one item for an expected item type, or raises XPTY0004.</summary>
    internal static Item ConvertItem(Item item, ItemType expected)
    {
        if (expected is NumericItemType)
        {
            AtomicValue n = Sequences.Atomize(item);
            if (n.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
            {
                n = AtomicCaster.Cast(n, BuiltInTypes.Double, CastContext.Default);
            }

            return n is NumericValue ? n : throw Mismatch(n.Type.DisplayName + " is not numeric");
        }

        if (expected is AtomicItemType atomic)
        {
            AtomicValue v = Sequences.Atomize(item);
            if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
            {
                if (atomic.Type != BuiltInTypes.AnyAtomicType)
                {
                    v = AtomicCaster.Cast(v, atomic.Type, CastContext.Default);
                }
            }
            else
            {
                v = Promote(v, atomic.Type);
            }

            return v.Type.IsDerivedFromEquivalent(atomic.Type) ? v : throw Mismatch(v.Type.DisplayName + " is not " + atomic.Type.DisplayName);
        }

        return expected.Matches(item) ? item : throw Mismatch(item is NodeItem ? "the node does not have the required kind" : "an atomic value where a node is required");
    }

    /// <summary>Numeric promotion and anyURI-to-string promotion (XPath 2.0 §B.1).</summary>
    private static AtomicValue Promote(AtomicValue v, AtomicType expected)
    {
        if (v is NumericValue n)
        {
            if (expected.IsSameOrDerivedFrom(BuiltInTypes.Double) && n.NumericKind != NumericKind.Double && !n.Type.IsSameOrDerivedFrom(BuiltInTypes.Double))
            {
                return DoubleValue.Of(n.ToDouble());
            }

            if (expected.IsSameOrDerivedFrom(BuiltInTypes.Float) && n.NumericKind is NumericKind.Integer or NumericKind.Decimal)
            {
                return FloatValue.Of(n.ToFloat());
            }
        }
        else if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI) && expected.IsSameOrDerivedFrom(BuiltInTypes.String))
        {
            return StringValue.Of(v.GetStringValue());
        }

        return v;
    }

    private sealed class ConvertingIterator : SequenceIterator
    {
        private readonly SequenceIterator _source;
        private readonly SequenceType _expected;
        private int _count;
        private AtomicValue[]? _pending;
        private int _pendingNext;

        public ConvertingIterator(SequenceIterator source, SequenceType expected)
        {
            _source = source;
            _expected = expected;
        }

        public override bool MoveNext()
        {
            while (true)
            {
                if (_pending is not null)
                {
                    if (_pendingNext < _pending.Length)
                    {
                        Count();
                        Current = ConvertItem(_pending[_pendingNext++], _expected.Item!);
                        return true;
                    }

                    _pending = null;
                }

                if (!_source.MoveNext())
                {
                    if (_count == 0 && !_expected.AllowsZero)
                    {
                        throw Mismatch("an empty sequence");
                    }

                    return false;
                }

                if (_expected.Item is null)
                {
                    throw Mismatch("more items than allowed");
                }

                Item item = _source.Current;
                if (_expected.Item is AtomicItemType or NumericItemType && item is NodeItem node && Sequences.ValidatedValue(node) is { Length: not 1 } values)
                {
                    // A validated node of a list type has several atoms and an empty one has none, so it is not converted one-for-one.
                    _pending = values;
                    _pendingNext = 0;
                    continue;
                }

                Count();
                Current = ConvertItem(item, _expected.Item);
                return true;
            }
        }

        private void Count()
        {
            if (++_count > 1 && !_expected.AllowsMany)
            {
                throw Mismatch("more items than allowed");
            }
        }
    }
}

/// <summary>The three ways a built-in function can be evaluated; a function supplies whichever suits it best.</summary>
internal sealed class FunctionBody
{
    /// <summary>Lazy evaluation to a sequence.</summary>
    public Func<DynamicContext, Expression[], SequenceIterator>? Sequence { get; init; }

    /// <summary>Evaluation to at most one item, for functions whose result is a single value.</summary>
    public Func<DynamicContext, Expression[], Item?>? Scalar { get; init; }

    /// <summary>Evaluation to a boolean, avoiding a boxed item when only the truth value is wanted.</summary>
    public Func<DynamicContext, Expression[], bool>? Boolean { get; init; }
}

/// <summary>A call of a built-in function, with its arguments already converted to the declared parameter types.</summary>
internal sealed class FunctionExpression : Expression
{
    private readonly string _name;
    private readonly Expression[] _arguments;
    private readonly SequenceType _returnType;
    private readonly FunctionBody _body;
    private readonly Dependencies _local;

    public FunctionExpression(string name, Expression[] arguments, SequenceType returnType, FunctionBody body, Dependencies local)
    {
        _name = name;
        _arguments = arguments;
        _returnType = returnType;
        _body = body;
        _local = local;
    }

    public string Name => _name;

    public override SequenceType StaticType => _returnType;

    public override Expression[] Children => _arguments;

    protected override Dependencies LocalDependencies => _local;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (_body.Sequence is not null)
        {
            return _body.Sequence(context, _arguments);
        }

        Item? item = EvaluateItem(context);
        return item is null ? SequenceIterator.Empty : SequenceIterator.Of(item);
    }

    public override Item? EvaluateItem(DynamicContext context)
    {
        if (_body.Scalar is not null)
        {
            return _body.Scalar(context, _arguments);
        }

        if (_body.Boolean is not null)
        {
            return BooleanValue.Of(_body.Boolean(context, _arguments));
        }

        return base.EvaluateItem(context);
    }

    public override bool EffectiveBooleanValue(DynamicContext context) =>
        _body.Boolean is not null ? _body.Boolean(context, _arguments) : base.EffectiveBooleanValue(context);
}
