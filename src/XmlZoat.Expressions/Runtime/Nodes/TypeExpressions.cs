using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary><c>instance of</c> (XPath 2.0 §3.10.1).</summary>
internal sealed class InstanceOfExpression : Expression
{
    private readonly Expression _operand;
    private readonly SequenceType _type;

    public InstanceOfExpression(Expression operand, SequenceType type)
    {
        _operand = operand;
        _type = type;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _operand };

    public override bool EffectiveBooleanValue(DynamicContext context) => _type.Matches(_operand.Iterate(context));

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(BooleanValue.Of(EffectiveBooleanValue(context)));
}

/// <summary><c>treat as</c>: the operand unchanged, or XPDY0050 if it does not match (XPath 2.0 §3.10.6).</summary>
internal sealed class TreatExpression : Expression
{
    private readonly Expression _operand;
    private readonly SequenceType _type;

    public TreatExpression(Expression operand, SequenceType type)
    {
        _operand = operand;
        _type = type;
    }

    public override SequenceType StaticType => _type;

    public override OrderProperties Order => _operand.Order;

    public override Expression[] Children => new[] { _operand };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] items = _operand.Iterate(context).ToArray();
        if (!_type.Matches(items))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPDY0050, "The value does not match the required type " + _type + " of 'treat as'.");
        }

        return SequenceIterator.Of(items);
    }
}

/// <summary>
/// <c>cast as</c> and the constructor functions <c>xs:T(...)</c> (XPath 2.0 §3.10.2, §3.1.5.1). The operand is
/// atomized; an empty operand gives the empty sequence when the target allows it and XPTY0004 otherwise.
/// </summary>
internal sealed class CastExpression : Expression
{
    private readonly Expression _operand;
    private readonly AtomicType _target;
    private readonly bool _allowsEmpty;
    private readonly CastContext _castContext;

    public CastExpression(Expression operand, AtomicType target, bool allowsEmpty, CastContext castContext)
    {
        _operand = operand;
        _target = target;
        _allowsEmpty = allowsEmpty;
        _castContext = castContext;
    }

    public override SequenceType StaticType => new(new AtomicItemType(_target), _allowsEmpty, allowsMany: false);

    public override Expression[] Children => new[] { _operand };

    public override Item? EvaluateItem(DynamicContext context)
    {
        AtomicValue? v = Operands.SingleAtomic(_operand, context, "the operand of 'cast as'");
        if (v is null)
        {
            return _allowsEmpty ? null : throw Operands.TypeError("The operand of 'cast as " + _target.DisplayName + "' is the empty sequence.");
        }

        return v.Type == _target ? v : AtomicCaster.Cast(v, _target, _castContext);
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? r = EvaluateItem(context);
        return r is null ? SequenceIterator.Empty : SequenceIterator.Of(r);
    }
}

/// <summary><c>castable as</c> (XPath 2.0 §3.10.3): whether the cast would succeed.</summary>
internal sealed class CastableExpression : Expression
{
    private readonly Expression _operand;
    private readonly AtomicType _target;
    private readonly bool _allowsEmpty;
    private readonly CastContext _castContext;

    public CastableExpression(Expression operand, AtomicType target, bool allowsEmpty, CastContext castContext)
    {
        _operand = operand;
        _target = target;
        _allowsEmpty = allowsEmpty;
        _castContext = castContext;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _operand };

    public override bool EffectiveBooleanValue(DynamicContext context)
    {
        SequenceIterator it = Sequences.Atomize(_operand.Iterate(context));
        if (!it.MoveNext())
        {
            return _allowsEmpty;
        }

        var value = (AtomicValue)it.Current;
        if (it.MoveNext())
        {
            return false;
        }

        return AtomicCaster.TryCast(value, _target, _castContext, out _, out _);
    }

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(BooleanValue.Of(EffectiveBooleanValue(context)));
}

/// <summary>
/// Checks that a value matches a declared sequence type without converting it, as the type of a variable
/// declaration or binding requires (XQuery 1.0 §4.12). A mismatch is XPTY0004.
/// </summary>
internal sealed class TypeMatchExpression : Expression
{
    private readonly Expression _operand;
    private readonly SequenceType _type;

    public TypeMatchExpression(Expression operand, SequenceType type)
    {
        _operand = operand;
        _type = type;
    }

    public override SequenceType StaticType => _type;

    public override OrderProperties Order => _operand.Order;

    public override Expression[] Children => new[] { _operand };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] items = _operand.Iterate(context).ToArray();
        if (!_type.Matches(items))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The value does not match the declared type " + _type + ".");
        }

        return SequenceIterator.Of(items);
    }
}
