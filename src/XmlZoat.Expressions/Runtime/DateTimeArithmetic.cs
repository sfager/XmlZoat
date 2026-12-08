using System;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;

namespace XmlZoat.Expressions.Runtime;

/// <summary>
/// Arithmetic on durations, dates and times (XPath 2.0 §B.2; F&amp;O 1.0 §10.6). Date arithmetic follows
/// XSD 1.1 Part 2 Appendix E: months are added first with the day clamped to the new month, then seconds.
/// </summary>
internal static class DateTimeArithmetic
{
    private const long MaxYear = 2147483646;
    private const long SecondsPerDay = 86400;

    public static AtomicValue Evaluate(ArithmeticOperator op, AtomicValue a, AtomicValue b, int implicitTimezoneMinutes)
    {
        DurationValue? da = Duration(a);
        DurationValue? db = Duration(b);
        DateTimeValue? ta = DateLike(a);
        DateTimeValue? tb = DateLike(b);
        switch (op)
        {
            case ArithmeticOperator.Add:
                if (da is not null && db is not null && SameDurationType(da, db))
                {
                    return Sum(da, db, 1);
                }

                if (ta is not null && db is not null)
                {
                    return AddDuration(ta, db, 1);
                }

                if (da is not null && tb is not null)
                {
                    return AddDuration(tb, da, 1);
                }

                break;
            case ArithmeticOperator.Subtract:
                if (da is not null && db is not null && SameDurationType(da, db))
                {
                    return Sum(da, db, -1);
                }

                if (ta is not null && tb is not null && ta.Type.CastPrimitive == tb.Type.CastPrimitive)
                {
                    return new DurationValue(0, ta.Value.ToInstant(implicitTimezoneMinutes) - tb.Value.ToInstant(implicitTimezoneMinutes), BuiltInTypes.DayTimeDuration);
                }

                if (ta is not null && db is not null)
                {
                    return AddDuration(ta, db, -1);
                }

                break;
            case ArithmeticOperator.Multiply:
                if (da is not null && b is NumericValue nb)
                {
                    return Scale(da, nb.ToDouble(), divide: false);
                }

                if (db is not null && a is NumericValue na)
                {
                    return Scale(db, na.ToDouble(), divide: false);
                }

                break;
            case ArithmeticOperator.Divide:
                if (da is not null && b is NumericValue divisor)
                {
                    return Scale(da, divisor.ToDouble(), divide: true);
                }

                if (da is not null && db is not null && SameDurationType(da, db))
                {
                    return Ratio(da, db);
                }

                break;
        }

        throw Arithmetic.NotDefined(op, a, b);
    }

    private static DurationValue? Duration(AtomicValue v) =>
        v is DurationValue d && (d.Type.IsSameOrDerivedFrom(BuiltInTypes.YearMonthDuration) || d.Type.IsSameOrDerivedFrom(BuiltInTypes.DayTimeDuration)) ? d : null;

    private static DateTimeValue? DateLike(AtomicValue v)
    {
        if (v is DateTimeValue d)
        {
            int code = d.Type.CastPrimitiveCode;
            if (code is TypeCodes.DateTime or TypeCodes.Date or TypeCodes.Time)
            {
                return d;
            }
        }

        return null;
    }

    private static bool IsYearMonth(DurationValue d) => d.Type.IsSameOrDerivedFrom(BuiltInTypes.YearMonthDuration);

    private static bool SameDurationType(DurationValue a, DurationValue b) => IsYearMonth(a) == IsYearMonth(b);

    private static DurationValue Make(DurationValue like, decimal months, decimal seconds)
    {
        if (IsYearMonth(like))
        {
            return months > int.MaxValue || months < int.MinValue ? throw DurationOverflow() : new DurationValue((int)months, 0m, BuiltInTypes.YearMonthDuration);
        }

        return new DurationValue(0, seconds, BuiltInTypes.DayTimeDuration);
    }

    private static XmlZoatException DurationOverflow() => ErrorCodes.CreateException(ErrorCodes.FODT0002, "Overflow in a duration calculation.");

    private static DurationValue Sum(DurationValue a, DurationValue b, int sign)
    {
        try
        {
            return Make(a, (decimal)a.Months + (sign * (decimal)b.Months), checked(a.Seconds + (sign * b.Seconds)));
        }
        catch (OverflowException)
        {
            throw DurationOverflow();
        }
    }

    /// <summary>A duration times or divided by a number (F&amp;O 1.0 §10.6.4–10.6.7), rounding a year-month result to a whole month.</summary>
    private static DurationValue Scale(DurationValue d, double factor, bool divide)
    {
        if (double.IsNaN(factor))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOCA0005, "A duration cannot be multiplied or divided by NaN.");
        }

        if (IsYearMonth(d))
        {
            double months = divide ? d.Months / factor : d.Months * factor;
            if (double.IsNaN(months) || double.IsInfinity(months))
            {
                throw DurationOverflow();
            }

            double rounded = Math.Floor(months + 0.5);
            return rounded > int.MaxValue || rounded < int.MinValue ? throw DurationOverflow() : new DurationValue((int)rounded, 0m, BuiltInTypes.YearMonthDuration);
        }

        try
        {
            if (divide)
            {
                if (factor == 0d)
                {
                    throw DurationOverflow();
                }

                // Dividing by a magnitude beyond decimal range (including INF) leaves nothing representable: zero.
                if (d.Seconds == 0m || double.IsInfinity(factor) || Math.Abs(factor) > (double)decimal.MaxValue)
                {
                    return new DurationValue(0, 0m, BuiltInTypes.DayTimeDuration);
                }

                return new DurationValue(0, d.Seconds / (decimal)factor, BuiltInTypes.DayTimeDuration);
            }

            if (d.Seconds == 0m)
            {
                return new DurationValue(0, 0m, BuiltInTypes.DayTimeDuration);
            }

            if (double.IsInfinity(factor) || Math.Abs(factor) > (double)decimal.MaxValue)
            {
                throw DurationOverflow();
            }

            return new DurationValue(0, d.Seconds * (decimal)factor, BuiltInTypes.DayTimeDuration);
        }
        catch (OverflowException)
        {
            throw DurationOverflow();
        }
    }

    private static DecimalValue Ratio(DurationValue a, DurationValue b)
    {
        decimal x = IsYearMonth(a) ? a.Months : a.Seconds;
        decimal y = IsYearMonth(b) ? b.Months : b.Seconds;
        if (y == 0m)
        {
            throw Arithmetic.DivideByZero();
        }

        try
        {
            return DecimalValue.Of(x / y);
        }
        catch (OverflowException)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOAR0002, "The ratio of the durations is outside the range of xs:decimal.");
        }
    }

    /// <summary>Adds <paramref name="sign"/> times a duration to a dateTime, date or time (F&amp;O 1.0 §10.6.8–10.6.15).</summary>
    private static DateTimeValue AddDuration(DateTimeValue value, DurationValue duration, int sign)
    {
        XsDateTime v = value.Value;
        int primitive = value.Type.CastPrimitiveCode;
        long months = sign * (long)duration.Months;
        decimal seconds = sign * duration.Seconds;
        if (primitive == TypeCodes.Time && months != 0)
        {
            throw Arithmetic.NotDefined(sign > 0 ? ArithmeticOperator.Add : ArithmeticOperator.Subtract, value, duration);
        }

        long year = v.Year;
        int month = v.Month;
        int day = v.Day;
        if (months != 0)
        {
            long total = (year * 12) + (month - 1) + months;
            year = FloorDiv(total, 12);
            month = (int)(total - (year * 12)) + 1;
            day = Math.Min(day, XsDateTime.DaysInMonth(ToInt(year), month));
        }

        // Seconds are added to the time of day; whole days carry into the date.
        decimal timeOfDay = (v.Hour * 3600m) + (v.Minute * 60m) + v.Second + seconds;
        decimal daysCarry = Math.Floor(timeOfDay / SecondsPerDay);
        timeOfDay -= daysCarry * SecondsPerDay;
        int hour = (int)(timeOfDay / 3600m);
        int minute = (int)((timeOfDay - (hour * 3600m)) / 60m);
        decimal second = timeOfDay - (hour * 3600m) - (minute * 60m);

        if (primitive != TypeCodes.Time && daysCarry != 0m)
        {
            long days = XsDateTime.DaysFromCivil(year, month, day) + (long)daysCarry;
            CivilFromDays(days, out year, out month, out day);
        }

        if (year > MaxYear || year < -MaxYear)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODT0001, "The result of the date/time calculation is outside the supported year range.");
        }

        if (primitive == TypeCodes.Date)
        {
            hour = 0;
            minute = 0;
            second = 0m;
        }

        var result = new XsDateTime(ToInt(year), month, day, hour, minute, second, v.TimezoneMinutes, v.Xsd10Years);
        return new DateTimeValue(result, value.Type.CastPrimitive);
    }

    internal static int ToInt(long year) => year > MaxYear || year < -MaxYear
        ? throw ErrorCodes.CreateException(ErrorCodes.FODT0001, "The result of the date/time calculation is outside the supported year range.")
        : (int)year;

    internal static long FloorDiv(long a, long b) => (a / b) - ((a % b != 0 && ((a < 0) != (b < 0))) ? 1 : 0);

    /// <summary>The proleptic Gregorian date for a day count from 1970-01-01 (the inverse of <see cref="XsDateTime.DaysFromCivil"/>).</summary>
    internal static void CivilFromDays(long days, out long year, out int month, out int day)
    {
        long z = days + 719468;
        long era = (z >= 0 ? z : z - 146096) / 146097;
        long doe = z - (era * 146097);
        long yoe = (doe - (doe / 1460) + (doe / 36524) - (doe / 146096)) / 365;
        long y = yoe + (era * 400);
        long doy = doe - ((365 * yoe) + (yoe / 4) - (yoe / 100));
        long mp = ((5 * doy) + 2) / 153;
        day = (int)(doy - (((153 * mp) + 2) / 5) + 1);
        month = (int)(mp < 10 ? mp + 3 : mp - 9);
        year = month <= 2 ? y + 1 : y;
    }
}
