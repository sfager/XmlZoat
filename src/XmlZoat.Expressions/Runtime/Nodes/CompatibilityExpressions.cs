using System;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// The conversions of XPath 1.0 compatibility mode (XPath 2.0 §3.6), which an XSLT stylesheet turns on where its effective
/// version is below 2.0 (XSLT 2.0 §3.8). It is XPath 2.0 with its types, not the XPath 1.0 dialect: numbers keep the
/// XPath 2.0 string form and <c>xs:date</c> and the other new types still exist.
/// </summary>
internal static class CompatibilityConversions
{
    /// <summary>The first item of <paramref name="expression"/>, or null for the empty sequence (XPath 2.0 §3.1.5, "Function Conversion Rules" in compatibility mode).</summary>
    public static Item? First(Expression expression, DynamicContext context)
    {
        SequenceIterator it = expression.Iterate(context);
        return it.MoveNext() ? it.Current : null;
    }

    /// <summary><c>fn:number</c> of one item (F&amp;O 1.0 §6.2.1): a boolean is 1 or 0, a number is itself, and a string or untyped value that is not an <c>xs:double</c> is NaN.</summary>
    public static double Number(Item item)
    {
        switch (item)
        {
            case BooleanValue b:
                return b.Value ? 1d : 0d;
            case NumericValue n:
                return n.ToDouble();
        }

        AtomicValue atomic = Sequences.Atomize(item);
        if (atomic is NumericValue number)
        {
            return number.ToDouble();
        }

        if (atomic is BooleanValue flag)
        {
            return flag.Value ? 1d : 0d;
        }

        if (atomic is DateTimeValue || atomic is DurationValue)
        {
            return double.NaN;
        }

        string text = atomic.GetStringValue().Trim();
        return LexicalParser.TryParseDouble(text, XsdVersion.Xsd11, out double value) ? value : double.NaN;
    }

    /// <summary>The effective boolean value of a sequence, for comparing it with a boolean: empty is false, a first node is true, and a single atomic value is its own.</summary>
    public static bool Boolean(Item[] items)
    {
        if (items.Length == 0)
        {
            return false;
        }

        if (items[0] is NodeItem)
        {
            return true;
        }

        return items.Length == 1 && Sequences.EffectiveBooleanValue(SequenceIterator.Of(items[0]));
    }
}

/// <summary>
/// An argument converted for a parameter by the function conversion rules in compatibility mode (XPath 2.0 §3.1.5): only the
/// first item is kept, then a value for <c>xs:string</c> goes through <c>fn:string</c> and one for a numeric type through
/// <c>fn:number</c>. Other expected types take the first item and the usual conversion.
/// </summary>
internal sealed class CompatibilityArgumentExpression : Expression
{
    /// <summary>What the first item is turned into.</summary>
    internal enum Target
    {
        /// <summary>It is kept as it is.</summary>
        Item,

        /// <summary>Its string value (<c>fn:string</c>).</summary>
        String,

        /// <summary>Its string value as XPath 1.0 writes it (<c>string()</c>): a number never has an exponent.</summary>
        XPath10String,

        /// <summary>An <c>xs:double</c> (<c>fn:number</c>).</summary>
        Double,
    }

    private readonly Expression _argument;
    private readonly Target _target;
    private readonly bool _allowsZero;

    public CompatibilityArgumentExpression(Expression argument, Target target, bool allowsZero)
    {
        _argument = argument;
        _target = target;
        _allowsZero = allowsZero;
    }

    public override SequenceType StaticType => _target switch
    {
        Target.String or Target.XPath10String => new SequenceType(new AtomicItemType(BuiltInTypes.String), allowsZero: false, allowsMany: false),
        Target.Double => new SequenceType(new AtomicItemType(BuiltInTypes.Double), allowsZero: false, allowsMany: false),
        _ => new SequenceType(ItemType.AnyItem, _allowsZero, allowsMany: false),
    };

    public override Expression[] Children => new[] { _argument };

    public override Item? EvaluateItem(DynamicContext context)
    {
        Item? first = CompatibilityConversions.First(_argument, context);
        if (first is null)
        {
            // fn:string and fn:number of the empty sequence are "" and NaN (F&O 1.0 §2.3, §6.2.1).
            if (_target == Target.String || _target == Target.XPath10String)
            {
                return StringValue.Of(string.Empty);
            }

            if (_target == Target.Double)
            {
                return DoubleValue.Of(double.NaN);
            }

            return _allowsZero
                ? null
                : throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The argument does not match the required type: an empty sequence is not allowed.");
        }

        switch (_target)
        {
            case Target.String:
                return StringValue.Of(first.GetStringValue());
            case Target.XPath10String:
                return StringValue.Of(XPath10Conversions.ItemToString(first));
            case Target.Double:
                return DoubleValue.Of(CompatibilityConversions.Number(first));
            default:
                return first;
        }
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? item = EvaluateItem(context);
        return item is null ? SequenceIterator.Empty : SequenceIterator.Of(item);
    }
}

/// <summary>
/// An operand of an arithmetic operator in compatibility mode (XPath 2.0 §3.4): the empty sequence is NaN, only the first
/// item is used, and anything but a date, time or duration is converted with <c>fn:number</c>, so the result is a double.
/// </summary>
internal sealed class CompatibilityOperandExpression : Expression
{
    private readonly Expression _operand;

    public CompatibilityOperandExpression(Expression operand) => _operand = operand;

    public override SequenceType StaticType => new(ItemType.AnyAtomic, allowsZero: false, allowsMany: false);

    public override Expression[] Children => new[] { _operand };

    public override Item? EvaluateItem(DynamicContext context)
    {
        Item? first = CompatibilityConversions.First(_operand, context);
        if (first is null)
        {
            return DoubleValue.Of(double.NaN);
        }

        AtomicValue atomic = Sequences.Atomize(first);
        return atomic is DateTimeValue || atomic is DurationValue ? atomic : DoubleValue.Of(CompatibilityConversions.Number(atomic));
    }

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);
}

/// <summary>
/// A general comparison in compatibility mode (XPath 2.0 §3.5.2): a boolean on either side makes it a comparison of
/// effective boolean values; otherwise a number on either side, or a relational operator, makes it a comparison of
/// <c>fn:number</c> values; otherwise strings and untyped values compare as strings. Pairs of other types, such as two
/// dates, are compared by the ordinary rules.
/// </summary>
internal sealed class CompatibilityComparisonExpression : Expression
{
    private readonly ComparisonOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;
    private readonly Expression _ordinary;

    /// <param name="op">The comparison operator.</param>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <param name="ordinary">The comparison with the XPath 2.0 rules, used for operand types that compatibility mode leaves alone.</param>
    public CompatibilityComparisonExpression(ComparisonOperator op, Expression left, Expression right, Expression ordinary)
    {
        _operator = op;
        _left = left;
        _right = right;
        _ordinary = ordinary;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _left, _right };

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);

    public override bool EffectiveBooleanValue(DynamicContext context)
    {
        Item[] left = _left.Iterate(context).ToArray();
        Item[] right = _right.Iterate(context).ToArray();

        // An operand that is a single boolean makes the other one a boolean too.
        if ((left.Length == 1 && left[0] is BooleanValue) || (right.Length == 1 && right[0] is BooleanValue))
        {
            return Apply(CompareBooleans(CompatibilityConversions.Boolean(left), CompatibilityConversions.Boolean(right)));
        }

        var atomsLeft = new AtomicValue[left.Length];
        var atomsRight = new AtomicValue[right.Length];
        for (int i = 0; i < left.Length; i++)
        {
            atomsLeft[i] = Sequences.Atomize(left[i]);
        }

        for (int i = 0; i < right.Length; i++)
        {
            atomsRight[i] = Sequences.Atomize(right[i]);
        }

        foreach (AtomicValue a in atomsLeft)
        {
            foreach (AtomicValue b in atomsRight)
            {
                if (IsNeutral(a) && IsNeutral(b))
                {
                    // Neither value is one compatibility mode converts, so the XPath 2.0 rules decide the whole comparison.
                    return _ordinary.EffectiveBooleanValue(context);
                }

                if (ComparePair(a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>A value that compatibility mode leaves to the ordinary comparison rules: not a boolean, number, string or untyped value.</summary>
    private static bool IsNeutral(AtomicValue value) =>
        !(value is NumericValue || value is BooleanValue || IsTextual(value));

    private static bool IsTextual(AtomicValue value) =>
        value.Type.IsSameOrDerivedFrom(BuiltInTypes.String)
        || value.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic)
        || value.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI);

    private bool ComparePair(AtomicValue a, AtomicValue b)
    {
        bool relational = _operator != ComparisonOperator.Eq && _operator != ComparisonOperator.Ne;
        if (relational || a is NumericValue || b is NumericValue)
        {
            double x = CompatibilityConversions.Number(a);
            double y = CompatibilityConversions.Number(b);
            return _operator switch
            {
                ComparisonOperator.Eq => x == y,
                ComparisonOperator.Ne => x != y,
                ComparisonOperator.Lt => x < y,
                ComparisonOperator.Le => x <= y,
                ComparisonOperator.Gt => x > y,
                _ => x >= y,
            };
        }

        if (a is BooleanValue || b is BooleanValue)
        {
            return Apply(CompareBooleans(CompatibilityConversions.Boolean(new Item[] { a }), CompatibilityConversions.Boolean(new Item[] { b })));
        }

        bool equal = string.Equals(a.GetStringValue(), b.GetStringValue(), StringComparison.Ordinal);
        return _operator == ComparisonOperator.Eq ? equal : !equal;
    }

    private static int CompareBooleans(bool a, bool b) => a == b ? 0 : (a ? 1 : -1);

    private bool Apply(int order) => _operator switch
    {
        ComparisonOperator.Eq => order == 0,
        ComparisonOperator.Ne => order != 0,
        ComparisonOperator.Lt => order < 0,
        ComparisonOperator.Le => order <= 0,
        ComparisonOperator.Gt => order > 0,
        _ => order >= 0,
    };
}

/// <summary>
/// A call that could not be resolved where the stylesheet asks for backwards or forwards-compatible behaviour: the error is
/// raised only if the call is evaluated (XSLT 2.0 §3.8 and §3.9; XPath 2.0 §3.1.5).
/// </summary>
internal sealed class DeferredErrorExpression : Expression
{
    private readonly XdmQName _code;
    private readonly string _message;

    public DeferredErrorExpression(XdmQName code, string message)
    {
        _code = code;
        _message = message;
    }

    public override Item? EvaluateItem(DynamicContext context) => throw ErrorCodes.CreateException(_code, _message);

    public override SequenceIterator Iterate(DynamicContext context) => throw ErrorCodes.CreateException(_code, _message);
}

/// <summary>
/// A sequence of values with the string of each number or boolean added after it, as XPath 1.0 compared them with strings:
/// the <c>use</c> values of an <c>xsl:key</c> and the second argument of <c>key()</c> in backwards-compatible code
/// (XSLT 2.0 §16.3), so that <c>key('k', 1.0)</c> finds the nodes whose key is "1" and the ones whose key is the number 1.
/// </summary>
internal sealed class CompatibilityKeyValuesExpression : Expression
{
    private readonly Expression _operand;

    public CompatibilityKeyValuesExpression(Expression operand) => _operand = operand;

    public override Expression[] Children => new[] { _operand };

    public override SequenceIterator Iterate(DynamicContext context)
    {
        SequenceIterator atoms = Sequences.Atomize(_operand.Iterate(context));
        var result = new System.Collections.Generic.List<Item>();
        while (atoms.MoveNext())
        {
            Item item = atoms.Current;
            result.Add(item);
            if (item is NumericValue || item is BooleanValue)
            {
                result.Add(StringValue.Of(item.GetStringValue()));
            }
        }

        return SequenceIterator.Of(result.ToArray());
    }
}
