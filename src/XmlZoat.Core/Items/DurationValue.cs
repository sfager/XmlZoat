using System;
using System.Globalization;
using System.Text;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Items;

/// <summary>
/// An <c>xs:duration</c>, <c>xs:yearMonthDuration</c> or <c>xs:dayTimeDuration</c>, held as a
/// month count and a second count that never have opposite signs (XSD 1.1 Part 2 §3.3.6.1;
/// F&amp;O 1.0 §10.3).
/// </summary>
internal sealed class DurationValue : AtomicValue
{
    public DurationValue(int months, decimal seconds, AtomicType type)
        : base(type)
    {
        Months = months;
        Seconds = seconds;
    }

    /// <summary>The year-month component, in months.</summary>
    public int Months { get; }

    /// <summary>The day-time component, in seconds.</summary>
    public decimal Seconds { get; }

    /// <summary>Whether the duration is negative.</summary>
    public bool IsNegative => Months < 0 || Seconds < 0m;

    /// <summary>
    /// The canonical form: F&amp;O 1.0 §10.3.1-2 for the two subtypes, and §17.1.2 (year-month part
    /// followed by day-time part) for <c>xs:duration</c>.
    /// </summary>
    public override string GetStringValue()
    {
        int code = Type.CastPrimitiveCode;
        if (code == TypeCodes.YearMonthDuration)
        {
            return Format(Months, 0m, yearMonthZero: true);
        }

        if (code == TypeCodes.DayTimeDuration)
        {
            return Format(0, Seconds, yearMonthZero: false);
        }

        return Format(Months, Seconds, yearMonthZero: Seconds == 0m && Months != 0);
    }

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) =>
        ReferenceEquals(type, Type) ? this : new DurationValue(Months, Seconds, type);

    private static string Format(int months, decimal seconds, bool yearMonthZero)
    {
        if (months == 0 && seconds == 0m)
        {
            return yearMonthZero ? "P0M" : "PT0S";
        }

        var sb = new StringBuilder(24);
        if (months < 0 || seconds < 0m)
        {
            sb.Append('-');
        }

        sb.Append('P');
        long absMonths = Math.Abs((long)months);
        long years = absMonths / 12;
        long remMonths = absMonths % 12;
        if (years != 0)
        {
            sb.Append(years.ToString(CultureInfo.InvariantCulture)).Append('Y');
        }

        if (remMonths != 0)
        {
            sb.Append(remMonths.ToString(CultureInfo.InvariantCulture)).Append('M');
        }

        if (seconds != 0m)
        {
            decimal abs = Math.Abs(seconds);
            decimal days = decimal.Floor(abs / 86400m);
            abs -= days * 86400m;
            decimal hours = decimal.Floor(abs / 3600m);
            abs -= hours * 3600m;
            decimal minutes = decimal.Floor(abs / 60m);
            abs -= minutes * 60m;
            if (days != 0m)
            {
                sb.Append(NumericFormat.FormatDecimal(days)).Append('D');
            }

            if (hours != 0m || minutes != 0m || abs != 0m)
            {
                sb.Append('T');
                if (hours != 0m)
                {
                    sb.Append(NumericFormat.FormatDecimal(hours)).Append('H');
                }

                if (minutes != 0m)
                {
                    sb.Append(NumericFormat.FormatDecimal(minutes)).Append('M');
                }

                if (abs != 0m)
                {
                    sb.Append(NumericFormat.FormatDecimal(abs)).Append('S');
                }
            }
        }

        return sb.ToString();
    }
}
