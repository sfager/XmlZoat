using System;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;

namespace XmlZoat.Schema.Validation;

/// <summary>
/// The order relations of XSD 1.1 Part 2 §3.3.6.2 (duration) and §3.3.7.2 (date and time types), which are partial: they
/// differ from the F&amp;O comparison, which defines no order for the Gregorian types and for durations.
/// </summary>
internal static class XsdOrdering
{
    private const int FourteenHours = 14 * 60;

    /// <summary>Orders two values of the same primitive type: negative, zero or positive, or null when the order is indeterminate.</summary>
    public static int? Compare(AtomicValue a, AtomicValue b)
    {
        try
        {
            if (a is DurationValue da && b is DurationValue db)
            {
                return CompareDurations(da, db);
            }

            if (a is DateTimeValue ta && b is DateTimeValue tb)
            {
                return CompareDateTimes(Normalise(ta), Normalise(tb));
            }

            return ValueComparer.CompareOrder(a, b, ComparisonContext.Default);
        }
        catch (XmlZoatException)
        {
            return null;
        }
    }

    private static readonly int[] ReferenceYears = { 1696, 1697, 1903, 1903 };
    private static readonly int[] ReferenceMonths = { 9, 2, 3, 7 };

    private static int? CompareDurations(DurationValue a, DurationValue b)
    {
        int? result = null;
        for (int i = 0; i < ReferenceYears.Length; i++)
        {
            int c = Math.Sign(InstantAfter(ReferenceYears[i], ReferenceMonths[i], a).CompareTo(InstantAfter(ReferenceYears[i], ReferenceMonths[i], b)));
            if (result is null)
            {
                result = c;
            }
            else if (result != c)
            {
                return null;
            }
        }

        return result;
    }

    private static decimal InstantAfter(int year, int month, DurationValue d)
    {
        long total = ((long)year * 12) + (month - 1) + d.Months;
        long y = total >= 0 ? total / 12 : -(((-total) + 11) / 12);
        int m = (int)(total - (y * 12)) + 1;
        return (XsDateTime.DaysFromCivil(y, m, 1) * 86400m) + d.Seconds;
    }

    private static XsDateTime Normalise(DateTimeValue v)
    {
        XsDateTime x = v.Value;
        int tz = x.TimezoneMinutes;
        bool x10 = x.Xsd10Years;
        switch (v.Type.CastPrimitive.Code)
        {
            case TypeCodes.Date:
                return new XsDateTime(x.Year, x.Month, x.Day, 0, 0, 0m, (short)tz, x10);
            case TypeCodes.Time:
                return new XsDateTime(1972, 12, 31, x.Hour, x.Minute, x.Second, (short)tz, x10);
            case TypeCodes.GYearMonth:
                return new XsDateTime(x.Year, x.Month, 1, 0, 0, 0m, (short)tz, x10);
            case TypeCodes.GYear:
                return new XsDateTime(x.Year, 1, 1, 0, 0, 0m, (short)tz, x10);
            case TypeCodes.GMonthDay:
                return new XsDateTime(1972, x.Month, x.Day, 0, 0, 0m, (short)tz, x10);
            case TypeCodes.GMonth:
                return new XsDateTime(1972, x.Month, 1, 0, 0, 0m, (short)tz, x10);
            case TypeCodes.GDay:
                return new XsDateTime(1972, 12, x.Day, 0, 0, 0m, (short)tz, x10);
            default:
                return x;
        }
    }

    private static int? CompareDateTimes(XsDateTime a, XsDateTime b)
    {
        if (a.HasTimezone == b.HasTimezone)
        {
            return Math.Sign(a.ToInstant(0).CompareTo(b.ToInstant(0)));
        }

        // One value has a timezone and the other has not: ordered only if every timezone in -14:00..+14:00 agrees.
        decimal ia = a.ToInstant(a.HasTimezone ? 0 : -FourteenHours);
        decimal ib = b.ToInstant(b.HasTimezone ? 0 : -FourteenHours);
        int low = Math.Sign(ia.CompareTo(ib));
        ia = a.ToInstant(a.HasTimezone ? 0 : FourteenHours);
        ib = b.ToInstant(b.HasTimezone ? 0 : FourteenHours);
        int high = Math.Sign(ia.CompareTo(ib));
        return low == high ? low : null;
    }
}
