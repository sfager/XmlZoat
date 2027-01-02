using System;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Platform;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// The XPath 1.0 conversion rules (XPath 1.0 §4.2 for <c>number</c>, §4.3 for <c>boolean</c>), shared by the
/// evaluation nodes of the XPath 1.0 dialect (design.md Section 9, "XPath 1.0 dialect").
/// </summary>
internal static class XPath10Conversions
{
    /// <summary>
    /// Converts a string to a number: optional white space, an optional minus sign, then digits with an optional
    /// fraction, then optional white space; anything else, including an exponent or a plus sign, is NaN
    /// (XPath 1.0 §4.4, <c>number</c>, and §3.5 Numbers).
    /// </summary>
    public static double StringToNumber(string text)
    {
        int i = 0;
        int end = text.Length;
        while (i < end && IsSpace(text[i]))
        {
            i++;
        }

        while (end > i && IsSpace(text[end - 1]))
        {
            end--;
        }

        int start = i;
        if (i < end && text[i] == '-')
        {
            i++;
        }

        int digits = 0;
        while (i < end && text[i] >= '0' && text[i] <= '9')
        {
            i++;
            digits++;
        }

        if (i < end && text[i] == '.')
        {
            i++;
            while (i < end && text[i] >= '0' && text[i] <= '9')
            {
                i++;
                digits++;
            }
        }

        if (digits == 0 || i != end)
        {
            return double.NaN;
        }

        return FloatingPoint.ParseDouble(text.Substring(start, end - start));
    }

    /// <summary>The number value of an item: the first item of a node-set is converted through its string value (XPath 1.0 §4.4).</summary>
    public static double ItemToNumber(Item item)
    {
        switch (item)
        {
            case BooleanValue b:
                return b.Value ? 1d : 0d;
            case NumericValue n:
                return n.ToDouble();
            default:
                return StringToNumber(item.GetStringValue());
        }
    }

    /// <summary>The number value of a result: NaN for an empty node-set, otherwise that of the first item.</summary>
    public static double ToNumber(Expression expression, DynamicContext context)
    {
        SequenceIterator it = expression.Iterate(context);
        return it.MoveNext() ? ItemToNumber(it.Current) : double.NaN;
    }

    /// <summary>
    /// The string value of an item (XPath 1.0 §4.2, <c>string</c>): a number is written without an exponent, a
    /// boolean is <c>true</c> or <c>false</c>, and a node is its string-value.
    /// </summary>
    public static string ItemToString(Item item) =>
        item is NumericValue n ? NumericFormat.FormatDoubleXPath10(n.ToDouble()) : item.GetStringValue();

    /// <summary>The string value of a result: empty for an empty node-set, otherwise that of the first item (XPath 1.0 §4.2).</summary>
    public static string ToStringValue(Expression expression, DynamicContext context)
    {
        SequenceIterator it = expression.Iterate(context);
        return it.MoveNext() ? ItemToString(it.Current) : string.Empty;
    }

    /// <summary>
    /// The nodes of an argument that must be a node-set. A string, number or boolean is a type error
    /// (XPath 1.0 §3.1: no conversion to a node-set exists). The array may be the one behind a variable or a key, so it must not be changed.
    /// </summary>
    public static Item[] ToNodeSet(Expression expression, DynamicContext context)
    {
        Item[] items = expression.Iterate(context).ToSharedArray();
        if (items.Length == 1 && items[0] is not NodeItem)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The argument must be a node-set, not " + items[0].GetStringValue() + ".");
        }

        return items;
    }

    private static bool IsSpace(char c) => c == ' ' || c == (char)9 || c == (char)13 || c == (char)10;

    /// <summary>Whether <paramref name="items"/> is a node-set rather than a single string, number or boolean.</summary>
    public static bool IsNodeSet(Item[] items) => items.Length != 1 || items[0] is NodeItem;
}

/// <summary>An arithmetic operator of XPath 1.0 (§3.5): every operand is converted with <c>number()</c> and the result is a number.</summary>
internal sealed class XPath10ArithmeticExpression : Expression
{
    private readonly ArithmeticOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;

    public XPath10ArithmeticExpression(ArithmeticOperator op, Expression left, Expression right)
    {
        _operator = op;
        _left = left;
        _right = right;
    }

    public override SequenceType StaticType => SequenceType.One(BuiltInTypes.Double);

    public override Expression[] Children => new[] { _left, _right };

    public override Item? EvaluateItem(DynamicContext context)
    {
        double a = XPath10Conversions.ToNumber(_left, context);
        double b = XPath10Conversions.ToNumber(_right, context);
        double result = _operator switch
        {
            ArithmeticOperator.Add => a + b,
            ArithmeticOperator.Subtract => a - b,
            ArithmeticOperator.Multiply => a * b,
            ArithmeticOperator.Divide => a / b,
            _ => a % b,
        };
        return DoubleValue.Of(result);
    }

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);
}

/// <summary>Unary minus of XPath 1.0 (§3.5): the operand is converted with <c>number()</c> and negated.</summary>
internal sealed class XPath10NegateExpression : Expression
{
    private readonly Expression _operand;

    public XPath10NegateExpression(Expression operand) => _operand = operand;

    public override SequenceType StaticType => SequenceType.One(BuiltInTypes.Double);

    public override Expression[] Children => new[] { _operand };

    public override Item? EvaluateItem(DynamicContext context) => DoubleValue.Of(-XPath10Conversions.ToNumber(_operand, context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);
}

/// <summary>
/// The comparison operators of XPath 1.0 (§3.4). A comparison with a node-set is true when some node satisfies it;
/// otherwise <c>=</c> and <c>!=</c> compare as booleans, else numbers, else strings, and the relational operators
/// always compare as numbers.
/// </summary>
internal sealed class XPath10ComparisonExpression : Expression
{
    private enum Kind
    {
        Boolean,
        Number,
        String,
    }

    private readonly ComparisonOperator _operator;
    private readonly Expression _left;
    private readonly Expression _right;

    public XPath10ComparisonExpression(ComparisonOperator op, Expression left, Expression right)
    {
        _operator = op;
        _left = left;
        _right = right;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _left, _right };

    public override bool EffectiveBooleanValue(DynamicContext context)
    {
        Item[] left = _left.Iterate(context).ToArray();
        Item[] right = _right.Iterate(context).ToArray();
        bool leftSet = XPath10Conversions.IsNodeSet(left);
        bool rightSet = XPath10Conversions.IsNodeSet(right);

        if (!leftSet && !rightSet)
        {
            return Compare(left[0], right[0]);
        }

        if (leftSet && rightSet)
        {
            foreach (Item a in left)
            {
                foreach (Item b in right)
                {
                    if (Compare(a, b))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (leftSet)
        {
            return AnyNode(left, right[0], nodeIsLeft: true);
        }

        return AnyNode(right, left[0], nodeIsLeft: false);
    }

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(EvaluateItem(context)!);

    /// <summary>A node-set against a single value: true when some node compares true, or, against a boolean, when the node-set's own boolean does.</summary>
    private bool AnyNode(Item[] nodes, Item other, bool nodeIsLeft)
    {
        if (other is BooleanValue)
        {
            Item asBoolean = BooleanValue.Of(nodes.Length > 0);
            return nodeIsLeft ? Compare(asBoolean, other) : Compare(other, asBoolean);
        }

        foreach (Item node in nodes)
        {
            if (nodeIsLeft ? Compare(node, other) : Compare(other, node))
            {
                return true;
            }
        }

        return false;
    }

    private static Kind KindOf(Item item) => item switch
    {
        BooleanValue => Kind.Boolean,
        NumericValue => Kind.Number,
        _ => Kind.String,
    };

    private static bool ToBoolean(Item item) => item switch
    {
        BooleanValue b => b.Value,
        NumericValue n => !(n.IsZero || n.IsNaN),
        _ => item.GetStringValue().Length > 0,
    };

    /// <summary>Compares two single values by the rules for objects that are not node-sets; a node counts as its string value.</summary>
    private bool Compare(Item a, Item b)
    {
        if (_operator == ComparisonOperator.Eq || _operator == ComparisonOperator.Ne)
        {
            Kind ka = KindOf(a);
            Kind kb = KindOf(b);
            bool equal;
            if (ka == Kind.Boolean || kb == Kind.Boolean)
            {
                equal = ToBoolean(a) == ToBoolean(b);
            }
            else if (ka == Kind.Number || kb == Kind.Number)
            {
                equal = XPath10Conversions.ItemToNumber(a) == XPath10Conversions.ItemToNumber(b);
            }
            else
            {
                equal = string.Equals(a.GetStringValue(), b.GetStringValue(), StringComparison.Ordinal);
            }

            return _operator == ComparisonOperator.Eq ? equal : !equal;
        }

        double x = XPath10Conversions.ItemToNumber(a);
        double y = XPath10Conversions.ItemToNumber(b);
        return _operator switch
        {
            ComparisonOperator.Lt => x < y,
            ComparisonOperator.Le => x <= y,
            ComparisonOperator.Gt => x > y,
            _ => x >= y,
        };
    }
}

/// <summary>
/// The primary expression of a filter expression at XPath 1.0 (§3.3): a predicate applies only to a node-set, so a
/// number, string or boolean there is a type error.
/// </summary>
internal sealed class XPath10NodeSetExpression : Expression
{
    private readonly Expression _operand;

    public XPath10NodeSetExpression(Expression operand) => _operand = operand;

    public override SequenceType StaticType => _operand.StaticType;

    public override Expression[] Children => new[] { _operand };

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(XPath10Conversions.ToNodeSet(_operand, context));
}
