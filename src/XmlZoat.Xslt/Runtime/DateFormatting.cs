using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>Which of the three date formatting functions is being evaluated (XSLT 2.0 §16.5).</summary>
internal enum DateKind
{
    DateTime,
    Date,
    Time,
}

/// <summary>Formats a date, time or dateTime by a picture string (XSLT 2.0 §16.5.1), in English with the Gregorian calendar.</summary>
internal static class DateFormatter
{
    private static readonly string[] Months =
    {
        "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
    };

    private static readonly string[] Days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

    // Conventional abbreviations of up to four letters; a smaller maximum width truncates them (§16.5.1).
    private static readonly string[] MonthAbbreviations = { "Jan", "Feb", "Mar", "Apr", "May", "June", "July", "Aug", "Sept", "Oct", "Nov", "Dec" };

    private static readonly string[] DayAbbreviations = { "Mon", "Tues", "Weds", "Thur", "Fri", "Sat", "Sun" };

    public static string Format(XsDateTime value, DateKind kind, string picture, string? language, string? calendar)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(calendar) && !IsGregorian(calendar!))
        {
            sb.Append("[Calendar: AD]");
        }

        if (!string.IsNullOrEmpty(language) && !language!.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            sb.Append("[Language: en]");
        }

        int i = 0;
        while (i < picture.Length)
        {
            char c = picture[i];
            if (c == '[')
            {
                if (i + 1 < picture.Length && picture[i + 1] == '[')
                {
                    sb.Append('[');
                    i += 2;
                    continue;
                }

                int end = picture.IndexOf(']', i + 1);
                if (end < 0)
                {
                    throw XsltErrors.Error("XTDE1340", "The picture '" + picture + "' has a '[' with no closing ']'.");
                }

                sb.Append(Component(value, kind, picture.Substring(i + 1, end - i - 1), picture));
                i = end + 1;
            }
            else if (c == ']')
            {
                if (i + 1 < picture.Length && picture[i + 1] == ']')
                {
                    sb.Append(']');
                    i += 2;
                    continue;
                }

                throw XsltErrors.Error("XTDE1340", "The picture '" + picture + "' has a ']' with no matching '['.");
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        return sb.ToString();
    }

    private static bool IsGregorian(string calendar)
    {
        string name = calendar.Trim();
        int colon = name.IndexOf(':');
        if (colon >= 0)
        {
            name = name.Substring(colon + 1);
        }

        return name is "AD" or "ISO" or "OS" or "gregorian" or "Gregorian";
    }

    private static string Component(XsDateTime v, DateKind kind, string marker, string picture)
    {
        var spec = new StringBuilder();
        foreach (char ch in marker)
        {
            if (!char.IsWhiteSpace(ch))
            {
                spec.Append(ch);
            }
        }

        if (spec.Length == 0)
        {
            throw XsltErrors.Error("XTDE1340", "The picture '" + picture + "' has an empty variable marker.");
        }

        char component = spec[0];
        string rest = spec.ToString(1, spec.Length - 1);
        int? min = null;
        int? max = null;
        int comma = rest.IndexOf(',');
        if (comma >= 0)
        {
            ParseWidth(rest.Substring(comma + 1), picture, out min, out max);
            rest = rest.Substring(0, comma);
        }

        // A trailing t or o is the second presentation modifier.
        string? second = null;
        if (rest.Length > 0 && rest[rest.Length - 1] is 't' or 'o')
        {
            second = rest.Substring(rest.Length - 1);
            rest = rest.Substring(0, rest.Length - 1);
        }

        bool hasDate = kind != DateKind.Time;
        bool hasTime = kind != DateKind.Date;
        switch (component)
        {
            case 'Y' or 'M' or 'D' or 'd' or 'F' or 'W' or 'w' or 'C' or 'E':
                if (!hasDate)
                {
                    throw XsltErrors.Error("XTDE1350", "The component [" + component + "] is not available in a time.");
                }

                break;
            case 'H' or 'h' or 'P' or 'm' or 's' or 'f':
                if (!hasTime)
                {
                    throw XsltErrors.Error("XTDE1350", "The component [" + component + "] is not available in a date.");
                }

                break;
            case 'Z' or 'z':
                break;
            default:
                throw XsltErrors.Error("XTDE1340", "The picture '" + picture + "' has the unknown component specifier '" + component + "'.");
        }

        int year = v.Year;
        switch (component)
        {
            case 'Y':
                return Numeric(year > 0 ? year : 1 - year, rest, "1", second, min, max, truncateHigh: true);
            case 'M':
                return IsName(rest) ? Name(Months[v.Month - 1], rest, min, max, MonthAbbreviations[v.Month - 1]) : Numeric(v.Month, rest, "1", second, min, max);
            case 'D':
                return Numeric(v.Day, rest, "1", second, min, max);
            case 'd':
                return Numeric(DayOfYear(v), rest, "1", second, min, max);
            case 'F':
                {
                    int dow = DayOfWeek(v);
                    return rest.Length == 0 || IsName(rest) ? Name(Days[dow - 1], rest.Length == 0 ? "n" : rest, min, max, DayAbbreviations[dow - 1]) : Numeric(dow, rest, "1", second, min, max);
                }

            case 'W':
                return Numeric(IsoWeek(v), rest, "1", second, min, max);
            case 'w':
                return Numeric(WeekInMonth(v), rest, "1", second, min, max);
            case 'H':
                return Numeric(v.Hour, rest, "1", second, min, max);
            case 'h':
                return Numeric(v.Hour % 12 == 0 ? 12 : v.Hour % 12, rest, "1", second, min, max);
            case 'P':
                {
                    string marker2 = v.Hour < 12 ? "am" : "pm";
                    return rest.Length == 0 || IsName(rest) ? Name(marker2, rest.Length == 0 ? "n" : rest, min, max) : Numeric(v.Hour < 12 ? 0 : 1, rest, "1", second, min, max);
                }

            case 'm':
                return Numeric(v.Minute, rest, "01", second, min, max);
            case 's':
                return Numeric((long)Math.Floor(v.Second), rest, "01", second, min, max);
            case 'f':
                return Fraction(v.Second, rest, min, max);
            case 'C':
                return Name("AD", rest.Length == 0 ? "N" : rest, min, max);
            case 'E':
                return Name(year > 0 ? "AD" : "BC", rest.Length == 0 ? "N" : rest, min, max);
            default:
                return Timezone(v, component == 'z', rest, min, max);
        }
    }

    private static void ParseWidth(string text, string picture, out int? min, out int? max)
    {
        min = null;
        max = null;
        string[] parts = text.Split('-');
        if (parts.Length > 2 || !TryWidth(parts[0], out min) || (parts.Length == 2 && !TryWidth(parts[1], out max)))
        {
            throw XsltErrors.Error("XTDE1340", "The width modifier ',' + '" + text + "' in the picture '" + picture + "' is not valid.");
        }
    }

    private static bool TryWidth(string text, out int? width)
    {
        width = null;
        if (text == "*")
        {
            return true;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0)
        {
            width = n;
            return true;
        }

        return false;
    }

    private static bool IsName(string modifier) => modifier is "n" or "N" or "Nn";

    private static string Name(string name, string modifier, int? min, int? max, string? abbreviation = null)
    {
        if (max is { } limit && name.Length > limit && abbreviation is not null)
        {
            name = abbreviation.Length <= limit ? abbreviation : abbreviation.Substring(0, limit);
        }

        string text = modifier == "N" ? name.ToUpperInvariant() : modifier == "n" ? name.ToLowerInvariant() : name;
        if (max is { } m && text.Length > m)
        {
            text = text.Substring(0, m);
        }

        return min is { } n && text.Length < n ? text.PadRight(n) : text;
    }

    private static string Numeric(long value, string token, string defaultToken, string? second, int? min, int? max, bool truncateHigh = false)
    {
        if (token.Length == 0 || IsName(token))
        {
            token = defaultToken;
        }

        // A token with leading zeros fixes the width (§16.5.1), which a width modifier overrides.
        bool decimalToken = NumberFormatter.DecimalZero(token) is not null;
        if (decimalToken && token.Length > 1 && min is null && max is null && CharUnicodeInfo.GetDecimalDigitValue(token, 0) == 0)
        {
            min = token.Length;
            max = token.Length;
        }

        string text = NumberFormatter.FormatOne(value, token, second == "o" ? "yes" : null, null, 0);
        if (max is { } m && text.Length > m && decimalToken)
        {
            text = truncateHigh ? text.Substring(text.Length - m) : text;
        }

        if (min is { } n && text.Length < n)
        {
            text = decimalToken ? text.PadLeft(n, '0') : text.PadRight(n);
        }

        return text;
    }

    private static string Fraction(decimal seconds, string token, int? min, int? max)
    {
        decimal fraction = seconds - Math.Floor(seconds);
        string digits = fraction == 0 ? string.Empty : fraction.ToString("0.#############################", CultureInfo.InvariantCulture).Substring(2);
        if (token.Length > 1 && char.IsDigit(token[token.Length - 1]) && token[0] == '0' && min is null && max is null)
        {
            min = token.Length;
            max = token.Length;
        }

        if (max is { } m && digits.Length > m)
        {
            decimal rounded = Math.Round(fraction, m, MidpointRounding.ToEven);
            digits = rounded >= 1 ? new string('9', m) : rounded.ToString("F" + m.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture).Substring(2);
        }

        if (digits.Length == 0)
        {
            digits = "0";
        }

        return min is { } n && digits.Length < n ? digits.PadRight(n, '0') : digits;
    }

    private static string Timezone(XsDateTime v, bool gmt, string token, int? min, int? max)
    {
        if (!v.HasTimezone)
        {
            return string.Empty;
        }

        int minutes = v.TimezoneMinutes;
        char sign = minutes < 0 ? '-' : '+';
        int abs = Math.Abs(minutes);
        int hours = abs / 60;
        int mins = abs % 60;
        string prefix = gmt ? "GMT" : string.Empty;
        if (token is "N" or "n" or "Nn" && minutes == 0 && !gmt)
        {
            return "Z";
        }

        bool hoursOnly = max is < 4;
        string body;
        if (token == "0101")
        {
            body = sign + hours.ToString("00", CultureInfo.InvariantCulture) + mins.ToString("00", CultureInfo.InvariantCulture);
        }
        else if (token.Length > 0 && token.All(ch => ch == '0') || hoursOnly)
        {
            int width = token.Length > 0 && token.All(ch => ch == '0') ? token.Length : 2;
            body = sign + hours.ToString(new string('0', width), CultureInfo.InvariantCulture) + (mins != 0 ? ":" + mins.ToString("00", CultureInfo.InvariantCulture) : string.Empty);
        }
        else
        {
            body = sign + hours.ToString("00", CultureInfo.InvariantCulture) + ":" + mins.ToString("00", CultureInfo.InvariantCulture);
        }

        if (min is { } n && body.Length < n)
        {
            body = body.PadRight(n);
        }

        return prefix + body;
    }

    private static int DayOfYear(XsDateTime v)
    {
        int days = v.Day;
        for (int m = 1; m < v.Month; m++)
        {
            days += XsDateTime.DaysInMonth(v.Year, m);
        }

        return days;
    }

    /// <summary>ISO day of week: Monday is 1, Sunday is 7.</summary>
    private static int DayOfWeek(XsDateTime v)
    {
        long days = XsDateTime.DaysFromCivil(v.Year, v.Month, v.Day);

        // 1970-01-01 was a Thursday.
        long dow = ((days + 3) % 7 + 7) % 7;
        return (int)dow + 1;
    }

    private static int IsoWeek(XsDateTime v)
    {
        long days = XsDateTime.DaysFromCivil(v.Year, v.Month, v.Day);
        long thursday = days + 4 - DayOfWeek(v);
        CivilFromDays(thursday, out int year, out _, out _);
        long jan1 = XsDateTime.DaysFromCivil(year, 1, 1);
        return (int)((thursday - jan1) / 7) + 1;
    }

    /// <summary>The week of the month by ISO rules: the week belongs to the month of its Thursday, and week 1 is the one with the month's first Thursday.</summary>
    private static int WeekInMonth(XsDateTime v)
    {
        long days = XsDateTime.DaysFromCivil(v.Year, v.Month, v.Day);
        long thursday = days + 4 - DayOfWeek(v);
        CivilFromDays(thursday, out _, out _, out int day);
        return ((day - 1) / 7) + 1;
    }

    private static void CivilFromDays(long z, out int year, out int month, out int day)
    {
        z += 719468;
        long era = (z >= 0 ? z : z - 146096) / 146097;
        long doe = z - (era * 146097);
        long yoe = (doe - (doe / 1460) + (doe / 36524) - (doe / 146096)) / 365;
        long y = yoe + (era * 400);
        long doy = doe - ((365 * yoe) + (yoe / 4) - (yoe / 100));
        long mp = ((5 * doy) + 2) / 153;
        day = (int)(doy - (((153 * mp) + 2) / 5) + 1);
        month = (int)(mp < 10 ? mp + 3 : mp - 9);
        year = (int)(month <= 2 ? y + 1 : y);
    }
}

/// <summary><c>format-date</c>, <c>format-time</c> and <c>format-dateTime</c> (XSLT 2.0 §16.5).</summary>
internal sealed class FormatDateExpression : Expression
{
    private readonly DateKind _kind;
    private readonly Expression[] _arguments;

    public FormatDateExpression(DateKind kind, Expression[] arguments)
    {
        _kind = kind;
        _arguments = arguments;
    }

    public override Expression[] Children => _arguments;

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        SequenceIterator atoms = Sequences.Atomize(_arguments[0].Iterate(context));
        if (!atoms.MoveNext())
        {
            return SequenceIterator.Of(Array.Empty<Item>());
        }

        if (atoms.Current is not DateTimeValue value || atoms.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The first argument of the date formatting function is not a single date or time value.");
        }

        int expected = _kind == DateKind.Date ? TypeCodes.Date : _kind == DateKind.Time ? TypeCodes.Time : TypeCodes.DateTime;
        if (value.Type.CastPrimitiveCode != expected)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The first argument of the date formatting function has the wrong type.");
        }

        string picture = _arguments[1].EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string? language = _arguments.Length > 2 ? _arguments[2].EvaluateItem(context)?.GetStringValue() : null;
        string? calendar = _arguments.Length > 3 ? _arguments[3].EvaluateItem(context)?.GetStringValue() : null;
        return SequenceIterator.Of(new Item[] { StringValue.Of(DateFormatter.Format(value.Value, _kind, picture, language, calendar)) });
    }
}
