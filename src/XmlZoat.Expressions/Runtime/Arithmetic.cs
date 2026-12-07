using System;
using System.Numerics;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Expressions.Runtime;

/// <summary>The binary arithmetic operators (XPath 2.0 §3.4).</summary>
internal enum ArithmeticOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    IntegerDivide,
    Modulo,
}

/// <summary>
/// Arithmetic over atomic values: the operator table of XPath 2.0 §B.2 backed by the operator functions of
/// F&amp;O 1.0 §6 (numerics) and §10.6 (durations, dates and times).
/// </summary>
internal static class Arithmetic
{
    /// <summary>
    /// Evaluates <c>a op b</c>. <c>xs:untypedAtomic</c> operands become <c>xs:double</c> (XPath 2.0 §3.4);
    /// a combination of types the operator is not defined for raises XPTY0004.
    /// </summary>
    public static AtomicValue Evaluate(ArithmeticOperator op, AtomicValue a, AtomicValue b, int implicitTimezoneMinutes)
    {
        a = Prepare(a);
        b = Prepare(b);

        if (a is NumericValue na && b is NumericValue nb)
        {
            return Numeric(op, na, nb);
        }

        if (a is DurationValue || b is DurationValue || a is DateTimeValue || b is DateTimeValue)
        {
            return DateTimeArithmetic.Evaluate(op, a, b, implicitTimezoneMinutes);
        }

        throw NotDefined(op, a, b);
    }

    /// <summary>Unary minus and plus (XPath 2.0 §3.4, F&amp;O 1.0 §6.2.7, §6.2.8).</summary>
    public static AtomicValue Unary(bool negate, AtomicValue value)
    {
        value = Prepare(value);
        if (value is not NumericValue n)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The operand of unary " + (negate ? "minus" : "plus") + " must be numeric, not " + value.Type.DisplayName + ".");
        }

        switch (n.NumericKind)
        {
            case NumericKind.Integer:
                var i = (IntegerValue)n;
                if (!negate)
                {
                    return i.WithType(BuiltInTypes.Integer);
                }

                return i.TryGetInt64(out long l) && l != long.MinValue ? IntegerValue.Of(-l) : IntegerValue.Of(-i.ToBigInteger(), BuiltInTypes.Integer);
            case NumericKind.Decimal:
                decimal d = ((DecimalValue)n).Value;
                return DecimalValue.Of(negate ? -d : d);
            case NumericKind.Float:
                float f = ((FloatValue)n).Value;
                return FloatValue.Of(negate ? -f : f);
            default:
                double x = ((DoubleValue)n).Value;
                return DoubleValue.Of(negate ? -x : x);
        }
    }

    private static AtomicValue Prepare(AtomicValue v) =>
        v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) ? AtomicCaster.Cast(v, BuiltInTypes.Double, CastContext.Default) : v;

    internal static Exception NotDefined(ArithmeticOperator op, AtomicValue a, AtomicValue b) =>
        ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The operator '" + Name(op) + "' is not defined for " + a.Type.DisplayName + " and " + b.Type.DisplayName + ".");

    private static string Name(ArithmeticOperator op) => op switch
    {
        ArithmeticOperator.Add => "+",
        ArithmeticOperator.Subtract => "-",
        ArithmeticOperator.Multiply => "*",
        ArithmeticOperator.Divide => "div",
        ArithmeticOperator.IntegerDivide => "idiv",
        _ => "mod",
    };

    private static AtomicValue Numeric(ArithmeticOperator op, NumericValue a, NumericValue b)
    {
        // Numeric type promotion: integer -> decimal -> float -> double (XPath 2.0 §B.1).
        NumericKind kind = a.NumericKind > b.NumericKind ? a.NumericKind : b.NumericKind;
        switch (kind)
        {
            case NumericKind.Integer:
                return Integers(op, (IntegerValue)a, (IntegerValue)b);
            case NumericKind.Decimal:
                return Decimals(op, ToDecimal(a), ToDecimal(b));
            case NumericKind.Float:
                return Floats(op, a.ToFloat(), b.ToFloat());
            default:
                return Doubles(op, a.ToDouble(), b.ToDouble());
        }
    }

    private static AtomicValue Integers(ArithmeticOperator op, IntegerValue a, IntegerValue b)
    {
        if (a.TryGetInt64(out long x) && b.TryGetInt64(out long y))
        {
            try
            {
                switch (op)
                {
                    case ArithmeticOperator.Add:
                        return IntegerValue.Of(checked(x + y));
                    case ArithmeticOperator.Subtract:
                        return IntegerValue.Of(checked(x - y));
                    case ArithmeticOperator.Multiply:
                        return IntegerValue.Of(checked(x * y));
                    case ArithmeticOperator.Modulo when y != 0:
                        return IntegerValue.Of(y == -1 ? 0 : x % y);
                    case ArithmeticOperator.IntegerDivide when y != 0 && !(x == long.MinValue && y == -1):
                        return IntegerValue.Of(x / y);
                }
            }
            catch (OverflowException)
            {
                // Falls through to the unbounded path below.
            }
        }

        BigInteger p = a.ToBigInteger();
        BigInteger q = b.ToBigInteger();
        switch (op)
        {
            case ArithmeticOperator.Add:
                return IntegerValue.Of(p + q, BuiltInTypes.Integer);
            case ArithmeticOperator.Subtract:
                return IntegerValue.Of(p - q, BuiltInTypes.Integer);
            case ArithmeticOperator.Multiply:
                return IntegerValue.Of(p * q, BuiltInTypes.Integer);
            case ArithmeticOperator.Divide:
                // integer div integer is xs:decimal (F&O 1.0 §6.2.5).
                return Decimals(op, ToDecimal(a), ToDecimal(b));
            default:
                if (q.IsZero)
                {
                    throw DivideByZero();
                }

                return IntegerValue.Of(op == ArithmeticOperator.IntegerDivide ? BigInteger.Divide(p, q) : BigInteger.Remainder(p, q), BuiltInTypes.Integer);
        }
    }

    private static decimal ToDecimal(NumericValue n)
    {
        switch (n)
        {
            case DecimalValue d:
                return d.Value;
            case IntegerValue i:
                BigInteger v = i.ToBigInteger();
                if (v > (BigInteger)decimal.MaxValue || v < (BigInteger)decimal.MinValue)
                {
                    throw Overflow();
                }

                return (decimal)v;
            default:
                throw new InvalidOperationException("Only integers and decimals convert to decimal here.");
        }
    }

    private static AtomicValue Decimals(ArithmeticOperator op, decimal x, decimal y)
    {
        try
        {
            switch (op)
            {
                case ArithmeticOperator.Add:
                    return DecimalValue.Of(x + y);
                case ArithmeticOperator.Subtract:
                    return DecimalValue.Of(x - y);
                case ArithmeticOperator.Multiply:
                    return DecimalValue.Of(x * y);
                case ArithmeticOperator.Divide:
                    return y == 0m ? throw DivideByZero() : DecimalValue.Of(x / y);
                case ArithmeticOperator.IntegerDivide:
                    return y == 0m ? throw DivideByZero() : IntegerValue.Of(new BigInteger(decimal.Truncate(x / y)), BuiltInTypes.Integer);
                default:
                    return y == 0m ? throw DivideByZero() : DecimalValue.Of(x % y);
            }
        }
        catch (OverflowException)
        {
            throw Overflow();
        }
    }

    private static AtomicValue Floats(ArithmeticOperator op, float x, float y)
    {
        switch (op)
        {
            case ArithmeticOperator.Add:
                return FloatValue.Of(x + y);
            case ArithmeticOperator.Subtract:
                return FloatValue.Of(x - y);
            case ArithmeticOperator.Multiply:
                return FloatValue.Of(x * y);
            case ArithmeticOperator.Divide:
                return FloatValue.Of(x / y);
            case ArithmeticOperator.IntegerDivide:
                return FloatingIntegerDivide(x, y);
            default:
                return FloatValue.Of(x % y);
        }
    }

    private static AtomicValue Doubles(ArithmeticOperator op, double x, double y)
    {
        switch (op)
        {
            case ArithmeticOperator.Add:
                return DoubleValue.Of(x + y);
            case ArithmeticOperator.Subtract:
                return DoubleValue.Of(x - y);
            case ArithmeticOperator.Multiply:
                return DoubleValue.Of(x * y);
            case ArithmeticOperator.Divide:
                return DoubleValue.Of(x / y);
            case ArithmeticOperator.IntegerDivide:
                return FloatingIntegerDivide(x, y);
            default:
                return DoubleValue.Of(x % y);
        }
    }

    /// <summary>idiv over floating-point operands (F&amp;O 1.0 §6.2.6): the quotient truncated toward zero.</summary>
    private static AtomicValue FloatingIntegerDivide(double x, double y)
    {
        if (y == 0d)
        {
            throw DivideByZero();
        }

        if (double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOAR0002, "idiv of NaN or of an infinite dividend is not an integer.");
        }

        if (double.IsInfinity(y))
        {
            return IntegerValue.Zero;
        }

        double q = Math.Truncate(x / y);
        return double.IsInfinity(q) ? throw Overflow() : IntegerValue.Of(new BigInteger(q), BuiltInTypes.Integer);
    }

    internal static Exception DivideByZero() => ErrorCodes.CreateException(ErrorCodes.FOAR0001, "Division by zero.");

    internal static Exception Overflow() => ErrorCodes.CreateException(ErrorCodes.FOAR0002, "Numeric operation overflow or underflow.");
}
