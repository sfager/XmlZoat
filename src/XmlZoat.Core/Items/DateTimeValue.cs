using System;
using System.Globalization;
using System.Text;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Items;

/// <summary>
/// The fields of a date/time value (XSD 1.1 Part 2 §D.2 "seven-property model"). The year is
/// astronomical (XSD 1.1 numbering: 0 is 1 BCE). Fields a type does not have hold the reference
/// values F&amp;O 1.0 §10.4 uses for comparison (for example 1972-12-31 for <c>xs:time</c>), so all
/// eight types compare through <see cref="ToInstant(int)"/>.
/// </summary>
internal readonly struct XsDateTime
{
    /// <summary>The <see cref="TimezoneMinutes"/> value meaning "no timezone".</summary>
    public const short NoTimezone = short.MinValue;

    public XsDateTime(int year, int month, int day, int hour, int minute, decimal second, short timezoneMinutes, bool xsd10Years)
    {
        Year = year;
        Month = (byte)month;
        Day = (byte)day;
        Hour = (byte)hour;
        Minute = (byte)minute;
        Second = second;
        TimezoneMinutes = timezoneMinutes;
        Xsd10Years = xsd10Years;
    }

    /// <summary>The astronomical year.</summary>
    public int Year { get; }

    public byte Month { get; }

    public byte Day { get; }

    public byte Hour { get; }

    public byte Minute { get; }

    /// <summary>Seconds, 0 &lt;= s &lt; 60, with any fractional part.</summary>
    public decimal Second { get; }

    /// <summary>Timezone offset in minutes, or <see cref="NoTimezone"/>.</summary>
    public short TimezoneMinutes { get; }

    /// <summary>
    /// Whether the value was read under XSD 1.0 rules, where there is no year 0000 and -0001 is
    /// 1 BCE. It only changes how years at or before 1 BCE are written.
    /// </summary>
    public bool Xsd10Years { get; }

    /// <summary>Whether the value has a timezone.</summary>
    public bool HasTimezone => TimezoneMinutes != NoTimezone;

    /// <summary>The year as written in the lexical form.</summary>
    public int LexicalYear => Xsd10Years && Year <= 0 ? Year - 1 : Year;

    /// <summary>Whether <paramref name="year"/> (astronomical) is a leap year in the proleptic Gregorian calendar.</summary>
    public static bool IsLeapYear(int year) => (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;

    /// <summary>The number of days in a month of an astronomical year.</summary>
    public static int DaysInMonth(int year, int month) => month switch
    {
        2 => IsLeapYear(year) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    /// <summary>
    /// The point on the UTC time line in seconds from 1970-01-01T00:00:00Z, using
    /// <paramref name="implicitTimezoneMinutes"/> when the value has no timezone (F&amp;O 1.0 §10.4).
    /// </summary>
    public decimal ToInstant(int implicitTimezoneMinutes)
    {
        int tz = HasTimezone ? TimezoneMinutes : implicitTimezoneMinutes;
        long days = DaysFromCivil(Year, Month, Day);
        long wholeSeconds = (days * 86400L) + (Hour * 3600L) + (Minute * 60L) - (tz * 60L);
        return wholeSeconds + Second;
    }

    /// <summary>Days from 1970-01-01 to the given proleptic Gregorian date (astronomical year).</summary>
    public static long DaysFromCivil(long year, int month, int day)
    {
        long y = month <= 2 ? year - 1 : year;
        long era = (y >= 0 ? y : y - 399) / 400;
        long yoe = y - (era * 400);
        long doy = ((153 * (month + (month > 2 ? -3 : 9))) + 2) / 5 + day - 1;
        long doe = (yoe * 365) + (yoe / 4) - (yoe / 100) + doy;
        return (era * 146097) + doe - 719468;
    }
}

/// <summary>
/// A value of <c>xs:dateTime</c>, <c>xs:date</c>, <c>xs:time</c>, a Gregorian type
/// (<c>xs:gYear</c> and the rest), or a subtype such as <c>xs:dateTimeStamp</c>.
/// </summary>
internal sealed class DateTimeValue : AtomicValue
{
    public DateTimeValue(XsDateTime value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The fields.</summary>
    public XsDateTime Value { get; }

    /// <summary>
    /// The canonical form (F&amp;O 1.0 §17.1.2 and §17.1.5): the local value, a year of at least four
    /// digits, seconds with no trailing fractional zeros, and the timezone as <c>Z</c> or <c>±hh:mm</c>.
    /// </summary>
    public override string GetStringValue()
    {
        var sb = new StringBuilder(32);
        XsDateTime v = Value;
        switch (Type.PrimitiveType.Code)
        {
            case TypeCodes.DateTime:
                AppendDate(sb, v);
                sb.Append('T');
                AppendTime(sb, v);
                break;
            case TypeCodes.Date:
                AppendDate(sb, v);
                break;
            case TypeCodes.Time:
                AppendTime(sb, v);
                break;
            case TypeCodes.GYearMonth:
                AppendYear(sb, v.LexicalYear);
                sb.Append('-');
                Append2(sb, v.Month);
                break;
            case TypeCodes.GYear:
                AppendYear(sb, v.LexicalYear);
                break;
            case TypeCodes.GMonthDay:
                sb.Append("--");
                Append2(sb, v.Month);
                sb.Append('-');
                Append2(sb, v.Day);
                break;
            case TypeCodes.GDay:
                sb.Append("---");
                Append2(sb, v.Day);
                break;
            case TypeCodes.GMonth:
                sb.Append("--");
                Append2(sb, v.Month);
                break;
            default:
                throw new InvalidOperationException("Not a date/time type: " + Type.DisplayName);
        }

        AppendTimezone(sb, v.TimezoneMinutes);
        return sb.ToString();
    }

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new DateTimeValue(Value, type);

    /// <summary>F&amp;O 1.0 §17.1.5 <c>eg:convertTZtoString</c>.</summary>
    internal static void AppendTimezone(StringBuilder sb, short tz)
    {
        if (tz == XsDateTime.NoTimezone)
        {
            return;
        }

        if (tz == 0)
        {
            sb.Append('Z');
            return;
        }

        int abs = Math.Abs((int)tz);
        sb.Append(tz < 0 ? '-' : '+');
        Append2(sb, abs / 60);
        sb.Append(':');
        Append2(sb, abs % 60);
    }

    private static void AppendDate(StringBuilder sb, XsDateTime v)
    {
        AppendYear(sb, v.LexicalYear);
        sb.Append('-');
        Append2(sb, v.Month);
        sb.Append('-');
        Append2(sb, v.Day);
    }

    private static void AppendTime(StringBuilder sb, XsDateTime v)
    {
        Append2(sb, v.Hour);
        sb.Append(':');
        Append2(sb, v.Minute);
        sb.Append(':');

        // F&O 1.0 §17.1.5 eg:convertSecondsToString.
        if (v.Second < 10m)
        {
            sb.Append('0');
        }

        sb.Append(NumericFormat.FormatDecimal(v.Second));
    }

    /// <summary>F&amp;O 1.0 §17.1.5 <c>eg:convertYearToString</c>.</summary>
    private static void AppendYear(StringBuilder sb, int year)
    {
        if (year < 0)
        {
            sb.Append('-');
        }

        string digits = Math.Abs((long)year).ToString(CultureInfo.InvariantCulture);
        sb.Append('0', Math.Max(0, 4 - digits.Length)).Append(digits);
    }

    private static void Append2(StringBuilder sb, int value)
    {
        sb.Append((char)('0' + (value / 10))).Append((char)('0' + (value % 10)));
    }
}
