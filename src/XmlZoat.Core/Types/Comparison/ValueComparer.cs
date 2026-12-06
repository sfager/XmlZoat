using System;
using System.Numerics;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;

namespace XmlZoat.Core.Types.Comparison;

/// <summary>The value comparison operators (XPath 2.0 §3.5.1).</summary>
internal enum ComparisonOperator : byte
{
    Eq,
    Ne,
    Lt,
    Le,
    Gt,
    Ge,
}

/// <summary>The context a comparison needs: the collation for strings and the implicit timezone for date/time values.</summary>
internal readonly struct ComparisonContext
{
    public ComparisonContext(ICollation collation, int implicitTimezoneMinutes)
    {
        Collation = collation;
        ImplicitTimezoneMinutes = implicitTimezoneMinutes;
    }

    /// <summary>Codepoint collation and UTC as the implicit timezone.</summary>
    public static ComparisonContext Default => new(CodepointCollation.Instance, 0);

    /// <summary>The collation for <c>xs:string</c> and <c>xs:anyURI</c>.</summary>
    public ICollation Collation { get; }

    /// <summary>The implicit timezone (XPath 2.0 §C.2), in minutes.</summary>
    public int ImplicitTimezoneMinutes { get; }
}

/// <summary>
/// Value comparison of two atomic values: the operator mapping table of XPath 2.0 §B.2 for
/// <c>eq ne lt le gt ge</c>, with numeric type promotion (§B.1) and <c>xs:untypedAtomic</c> treated as
/// <c>xs:string</c> (§3.5.1).
/// </summary>
internal static class ValueComparer
{
    /// <summary>The comparison families of XPath 2.0 §B.2.</summary>
    private enum Family : byte
    {
        None,
        String,
        Numeric,
        Boolean,
        Duration,
        YearMonthDuration,
        DayTimeDuration,
        DateTime,
        Date,
        Time,
        GYearMonth,
        GYear,
        GMonthDay,
        GDay,
        GMonth,
        HexBinary,
        Base64Binary,
        QName,
        Notation,
    }

    private static readonly Family[] FamilyByCastPrimitive = BuildFamilies();

    /// <summary>
    /// Evaluates <c>a op b</c>. Throws <c>err:XPTY0004</c> when the operator is not defined for the
    /// two types.
    /// </summary>
    public static bool Compare(AtomicValue a, ComparisonOperator op, AtomicValue b, in ComparisonContext context)
    {
        int? order = CompareCore(a, b, op is ComparisonOperator.Eq or ComparisonOperator.Ne, context);
        if (order is not int c)
        {
            // NaN: every comparison is false except ne (IEEE 754; F&O 1.0 §6.3).
            return op == ComparisonOperator.Ne;
        }

        return op switch
        {
            ComparisonOperator.Eq => c == 0,
            ComparisonOperator.Ne => c != 0,
            ComparisonOperator.Lt => c < 0,
            ComparisonOperator.Le => c <= 0,
            ComparisonOperator.Gt => c > 0,
            _ => c >= 0,
        };
    }

    /// <summary>
    /// Orders two values for an ordering operator: negative, zero or positive, or <see langword="null"/>
    /// when either is NaN. Throws <c>err:XPTY0004</c> when the types have no order.
    /// </summary>
    public static int? CompareOrder(AtomicValue a, AtomicValue b, in ComparisonContext context) =>
        CompareCore(a, b, equalityOnly: false, context);

    /// <summary>Whether <c>a</c> and <c>b</c> are comparable with <c>eq</c> (rather than raising XPTY0004).</summary>
    public static bool AreComparable(AtomicValue a, AtomicValue b, bool equalityOnly)
    {
        Family fa = GetFamily(a);
        Family fb = GetFamily(b);
        if (fa == Family.None || fb == Family.None)
        {
            return false;
        }

        if (IsDurationFamily(fa) && IsDurationFamily(fb))
        {
            return equalityOnly || (fa == fb && fa != Family.Duration);
        }

        return fa == fb && (equalityOnly || IsOrdered(fa));
    }

    private static int? CompareCore(AtomicValue a, AtomicValue b, bool equalityOnly, in ComparisonContext context)
    {
        if (!AreComparable(a, b, equalityOnly))
        {
            throw ErrorCodes.CreateException(
                ErrorCodes.XPTY0004,
                "Cannot compare " + a.Type.DisplayName + " with " + b.Type.DisplayName + (equalityOnly ? " for equality." : " for order."));
        }

        switch (GetFamily(a))
        {
            case Family.String:
                return Math.Sign(context.Collation.Compare(a.GetStringValue(), b.GetStringValue()));
            case Family.Numeric:
                return CompareNumeric((NumericValue)a, (NumericValue)b);
            case Family.Boolean:
                return ((BooleanValue)a).Value.CompareTo(((BooleanValue)b).Value);
            case Family.Duration:
            case Family.YearMonthDuration:
            case Family.DayTimeDuration:
            {
                var x = (DurationValue)a;
                var y = (DurationValue)b;
                if (equalityOnly)
                {
                    // F&O 1.0 §10.4.1 op:duration-equal: both components equal.
                    return x.Months == y.Months && x.Seconds == y.Seconds ? 0 : 1;
                }

                int months = x.Months.CompareTo(y.Months);
                return months != 0 ? months : x.Seconds.CompareTo(y.Seconds);
            }

            case Family.HexBinary:
            case Family.Base64Binary:
                return ((BinaryValue)a).OctetsEqual((BinaryValue)b) ? 0 : 1;
            case Family.QName:
            case Family.Notation:
                return ((QNameValue)a).NameCode == ((QNameValue)b).NameCode ? 0 : 1;
            default:
            {
                // F&O 1.0 §10.4: date/time values compare as instants, applying the implicit
                // timezone to values that have none.
                decimal x = ((DateTimeValue)a).Value.ToInstant(context.ImplicitTimezoneMinutes);
                decimal y = ((DateTimeValue)b).Value.ToInstant(context.ImplicitTimezoneMinutes);
                return x.CompareTo(y);
            }
        }
    }

    /// <summary>
    /// Numeric comparison after type promotion (XPath 2.0 §B.1): to double if either operand is a
    /// double, else to float if either is a float, else exact decimal/integer comparison.
    /// </summary>
    private static int? CompareNumeric(NumericValue a, NumericValue b)
    {
        NumericKind kind = a.NumericKind > b.NumericKind ? a.NumericKind : b.NumericKind;
        if (kind == NumericKind.Double)
        {
            double x = a.ToDouble(), y = b.ToDouble();
            return double.IsNaN(x) || double.IsNaN(y) ? null : x.CompareTo(y);
        }

        if (kind == NumericKind.Float)
        {
            float x = a.ToFloat(), y = b.ToFloat();
            return float.IsNaN(x) || float.IsNaN(y) ? null : x.CompareTo(y);
        }

        if (a is Int64Value la && b is Int64Value lb)
        {
            return la.Value.CompareTo(lb.Value);
        }

        if (a is BigIntegerValue || b is BigIntegerValue)
        {
            return CompareWithBigInteger(a, b);
        }

        return ToDecimal(a).CompareTo(ToDecimal(b));
    }

    private static int CompareWithBigInteger(NumericValue a, NumericValue b)
    {
        if (a is IntegerValue ia && b is IntegerValue ib)
        {
            return ia.ToBigInteger().CompareTo(ib.ToBigInteger());
        }

        // One is a decimal and the other an integer beyond the range of long (and so of decimal's
        // integer part only when large): compare the integer parts, then the fraction.
        if (a is DecimalValue)
        {
            return -CompareWithBigInteger(b, a);
        }

        BigInteger left = ((IntegerValue)a).ToBigInteger();
        decimal d = ((DecimalValue)b).Value;
        decimal truncated = decimal.Truncate(d);
        int c = left.CompareTo(new BigInteger(truncated));
        if (c != 0)
        {
            return c;
        }

        decimal fraction = d - truncated;
        return fraction > 0m ? -1 : fraction < 0m ? 1 : 0;
    }

    private static decimal ToDecimal(NumericValue v) => v switch
    {
        Int64Value l => l.Value,
        DecimalValue d => d.Value,
        _ => throw new InvalidOperationException("Unexpected numeric value."),
    };

    private static Family GetFamily(AtomicValue v) => FamilyByCastPrimitive[v.Type.CastPrimitiveCode];

    private static bool IsDurationFamily(Family f) => f is Family.Duration or Family.YearMonthDuration or Family.DayTimeDuration;

    /// <summary>Whether <c>lt</c>/<c>gt</c> are defined for the family (XPath 2.0 §B.2).</summary>
    private static bool IsOrdered(Family f) =>
        f is Family.String or Family.Numeric or Family.Boolean or Family.YearMonthDuration or Family.DayTimeDuration
            or Family.DateTime or Family.Date or Family.Time;

    private static Family[] BuildFamilies()
    {
        var families = new Family[TypeCodes.BuiltInCount];
        families[TypeCodes.UntypedAtomic] = Family.String;
        families[TypeCodes.String] = Family.String;
        families[TypeCodes.AnyURI] = Family.String;
        families[TypeCodes.Boolean] = Family.Boolean;
        families[TypeCodes.Decimal] = Family.Numeric;
        families[TypeCodes.Integer] = Family.Numeric;
        families[TypeCodes.Float] = Family.Numeric;
        families[TypeCodes.Double] = Family.Numeric;
        families[TypeCodes.Duration] = Family.Duration;
        families[TypeCodes.YearMonthDuration] = Family.YearMonthDuration;
        families[TypeCodes.DayTimeDuration] = Family.DayTimeDuration;
        families[TypeCodes.DateTime] = Family.DateTime;
        families[TypeCodes.Date] = Family.Date;
        families[TypeCodes.Time] = Family.Time;
        families[TypeCodes.GYearMonth] = Family.GYearMonth;
        families[TypeCodes.GYear] = Family.GYear;
        families[TypeCodes.GMonthDay] = Family.GMonthDay;
        families[TypeCodes.GDay] = Family.GDay;
        families[TypeCodes.GMonth] = Family.GMonth;
        families[TypeCodes.HexBinary] = Family.HexBinary;
        families[TypeCodes.Base64Binary] = Family.Base64Binary;
        families[TypeCodes.QName] = Family.QName;
        families[TypeCodes.Notation] = Family.Notation;
        return families;
    }
}
