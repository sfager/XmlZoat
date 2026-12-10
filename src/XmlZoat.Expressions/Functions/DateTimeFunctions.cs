using System;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static readonly SequenceType DateTimeOpt = Sig.Of(BuiltInTypes.DateTime, true, false);
    private static readonly SequenceType DateOpt = Sig.Of(BuiltInTypes.Date, true, false);
    private static readonly SequenceType TimeOpt = Sig.Of(BuiltInTypes.Time, true, false);
    private static readonly SequenceType DurationOpt = Sig.Of(BuiltInTypes.Duration, true, false);
    private static readonly SequenceType DayTimeDurationOpt = Sig.Of(BuiltInTypes.DayTimeDuration, true, false);
    private static readonly SequenceType DecimalOpt = Sig.Of(BuiltInTypes.Decimal, true, false);

    private static void RegisterDateTimeFunctions(Registrar r)
    {
        // Component extraction: fn:year-from-dateTime ... fn:timezone-from-time (F&O 1.0 §10.5.2–§10.5.19).
        ComponentFunctions(r, "dateTime", DateTimeOpt, "year", "month", "day", "hours", "minutes", "seconds", "timezone");
        ComponentFunctions(r, "date", DateOpt, "year", "month", "day", "timezone");
        ComponentFunctions(r, "time", TimeOpt, "hours", "minutes", "seconds", "timezone");

        // fn:years-from-duration ... fn:seconds-from-duration (§10.5.2–§10.5.7 of the duration group).
        foreach (string part in new[] { "years", "months", "days", "hours", "minutes" })
        {
            string p = part;
            r.Add(p + "-from-duration", Sig.IntegerOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is DurationValue d ? DurationPart(d, p) : null }, Dependencies.None, DurationOpt);
        }

        r.Add("seconds-from-duration", DecimalOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is DurationValue d ? DecimalValue.Of(Math.Sign(d.Seconds) * (Math.Abs(d.Seconds) % 60m)) : null }, Dependencies.None, DurationOpt);

        // fn:dateTime (§10.5.1 "Functions Related to Dates and Times": constructing a dateTime from a date and a time).
        r.Add("dateTime", DateTimeOpt, new FunctionBody { Scalar = (c, a) => CombineDateAndTime(a[0].EvaluateItem(c) as DateTimeValue, a[1].EvaluateItem(c) as DateTimeValue) }, Dependencies.None, DateOpt, TimeOpt);

        // fn:adjust-dateTime-to-timezone, fn:adjust-date-to-timezone, fn:adjust-time-to-timezone (§10.7.1–§10.7.3).
        AdjustFunction(r, "adjust-dateTime-to-timezone", DateTimeOpt);
        AdjustFunction(r, "adjust-date-to-timezone", DateOpt);
        AdjustFunction(r, "adjust-time-to-timezone", TimeOpt);

        // fn:current-dateTime, fn:current-date, fn:current-time, fn:implicit-timezone (§15.5.1–§15.5.4).
        r.Add("current-dateTime", Sig.Of(BuiltInTypes.DateTime, false, false), new FunctionBody { Scalar = (c, _) => Current(c, BuiltInTypes.DateTime) }, Dependencies.NonDeterministic);
        r.Add("current-date", Sig.Of(BuiltInTypes.Date, false, false), new FunctionBody { Scalar = (c, _) => Current(c, BuiltInTypes.Date) }, Dependencies.NonDeterministic);
        r.Add("current-time", Sig.Of(BuiltInTypes.Time, false, false), new FunctionBody { Scalar = (c, _) => Current(c, BuiltInTypes.Time) }, Dependencies.NonDeterministic);
        r.Add("implicit-timezone", Sig.Of(BuiltInTypes.DayTimeDuration, false, false), new FunctionBody { Scalar = (c, _) => TimezoneDuration(c.ImplicitTimezoneMinutes) }, Dependencies.NonDeterministic);
    }

    private static void ComponentFunctions(Registrar r, string typeName, SequenceType parameter, params string[] parts)
    {
        foreach (string part in parts)
        {
            string p = part;
            SequenceType result = p switch
            {
                "seconds" => DecimalOpt,
                "timezone" => DayTimeDurationOpt,
                _ => Sig.IntegerOpt,
            };

            r.Add(p + "-from-" + typeName, result, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is DateTimeValue v ? Component(v.Value, p) : null }, Dependencies.None, parameter);
        }
    }

    private static AtomicValue? Component(XsDateTime v, string part)
    {
        switch (part)
        {
            case "year":
                return IntegerValue.Of(v.LexicalYear);
            case "month":
                return IntegerValue.Of(v.Month);
            case "day":
                return IntegerValue.Of(v.Day);
            case "hours":
                return IntegerValue.Of(v.Hour);
            case "minutes":
                return IntegerValue.Of(v.Minute);
            case "seconds":
                return DecimalValue.Of(v.Second);
            default:
                return v.HasTimezone ? TimezoneDuration(v.TimezoneMinutes) : null;
        }
    }

    private static DurationValue TimezoneDuration(int minutes) => new(0, minutes * 60m, BuiltInTypes.DayTimeDuration);

    private static Int64Value DurationPart(DurationValue d, string part)
    {
        long months = Math.Abs((long)d.Months);
        decimal seconds = Math.Abs(d.Seconds);
        int signMonths = Math.Sign(d.Months);
        int signSeconds = Math.Sign(d.Seconds);
        switch (part)
        {
            case "years":
                return IntegerValue.Of(signMonths * (months / 12));
            case "months":
                return IntegerValue.Of(signMonths * (months % 12));
            case "days":
                return IntegerValue.Of(signSeconds * (long)(seconds / 86400m));
            case "hours":
                return IntegerValue.Of(signSeconds * (long)(seconds % 86400m / 3600m));
            default:
                return IntegerValue.Of(signSeconds * (long)(seconds % 3600m / 60m));
        }
    }

    private static DateTimeValue? CombineDateAndTime(DateTimeValue? date, DateTimeValue? time)
    {
        if (date is null || time is null)
        {
            return null;
        }

        XsDateTime d = date.Value;
        XsDateTime t = time.Value;
        short tz = d.TimezoneMinutes;
        if (d.HasTimezone && t.HasTimezone && d.TimezoneMinutes != t.TimezoneMinutes)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0008, "The date and time arguments of fn:dateTime have different timezones.");
        }

        if (!d.HasTimezone)
        {
            tz = t.TimezoneMinutes;
        }

        return new DateTimeValue(new XsDateTime(d.Year, d.Month, d.Day, t.Hour, t.Minute, t.Second, tz, d.Xsd10Years), BuiltInTypes.DateTime);
    }

    private static void AdjustFunction(Registrar r, string name, SequenceType type)
    {
        r.Add(name, type, new FunctionBody { Scalar = (c, a) => Adjust(a[0].EvaluateItem(c) as DateTimeValue, hasArgument: false, null, c.ImplicitTimezoneMinutes) }, Dependencies.NonDeterministic, type);
        r.Add(name, type, new FunctionBody { Scalar = (c, a) => Adjust(a[0].EvaluateItem(c) as DateTimeValue, hasArgument: true, a[1].EvaluateItem(c) as DurationValue, c.ImplicitTimezoneMinutes) }, Dependencies.None, type, DayTimeDurationOpt);
    }

    private static DateTimeValue? Adjust(DateTimeValue? value, bool hasArgument, DurationValue? timezone, int implicitMinutes)
    {
        if (value is null)
        {
            return null;
        }

        int newTz = XsDateTime.NoTimezone;
        if (!hasArgument)
        {
            newTz = implicitMinutes;
        }
        else if (timezone is not null)
        {
            decimal seconds = timezone.Seconds;
            if (seconds % 60m != 0m || Math.Abs(seconds) > 14 * 3600m)
            {
                throw ErrorCodes.CreateException(ErrorCodes.FODT0003, "A timezone must be a whole number of minutes between -PT14H and PT14H.");
            }

            newTz = (int)(seconds / 60m);
        }

        XsDateTime v = value.Value;
        int primitive = value.Type.CastPrimitiveCode;
        if (newTz == XsDateTime.NoTimezone || !v.HasTimezone)
        {
            return new DateTimeValue(new XsDateTime(v.Year, v.Month, v.Day, v.Hour, v.Minute, v.Second, (short)newTz, v.Xsd10Years), value.Type.CastPrimitive);
        }

        // Shift the local fields by the change of offset; a date or dateTime carries into the day, a time wraps around.
        long minutes = (v.Hour * 60L) + v.Minute + (newTz - v.TimezoneMinutes);
        long dayCarry = DateTimeArithmetic.FloorDiv(minutes, 1440);
        minutes -= dayCarry * 1440;
        long year = v.Year;
        int month = v.Month;
        int day = v.Day;
        if (primitive != TypeCodes.Time && dayCarry != 0)
        {
            DateTimeArithmetic.CivilFromDays(XsDateTime.DaysFromCivil(year, month, day) + dayCarry, out year, out month, out day);
        }

        // A date keeps only the date part of the adjusted dateTime (F&O 1.0 §10.7.2).
        bool isDate = primitive == TypeCodes.Date;
        var shifted = isDate
            ? new XsDateTime(DateTimeArithmetic.ToInt(year), month, day, 0, 0, 0m, (short)newTz, v.Xsd10Years)
            : new XsDateTime(DateTimeArithmetic.ToInt(year), month, day, (int)(minutes / 60), (int)(minutes % 60), v.Second, (short)newTz, v.Xsd10Years);
        return new DateTimeValue(shifted, value.Type.CastPrimitive);
    }

    private static DateTimeValue Current(DynamicContext c, AtomicType type)
    {
        DateTime local = c.CurrentDateTime.UtcDateTime.AddMinutes(c.ImplicitTimezoneMinutes);
        decimal second = local.Second + ((local.Ticks % TimeSpan.TicksPerSecond) / 10000000m);
        int tz = c.ImplicitTimezoneMinutes;
        var value = type == BuiltInTypes.Date
            ? new XsDateTime(local.Year, local.Month, local.Day, 0, 0, 0m, (short)tz, false)
            : type == BuiltInTypes.Time
                ? new XsDateTime(1972, 12, 31, local.Hour, local.Minute, second, (short)tz, false)
                : new XsDateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, second, (short)tz, false);
        return new DateTimeValue(value, type);
    }
}
