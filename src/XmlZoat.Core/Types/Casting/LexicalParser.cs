using System;
using System.Globalization;
using System.Numerics;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Platform;

namespace XmlZoat.Core.Types.Casting;

/// <summary>
/// Parsers for the lexical spaces of the primitive types (XSD 1.1 Part 2 §3.3). Input has already
/// been whitespace-normalised by the caller. Each parser returns <see langword="null"/> on success,
/// or the error code to raise.
/// </summary>
internal static class LexicalParser
{
    /// <summary>XSD 1.1 Part 2 §3.3.2.1: <c>true</c>, <c>false</c>, <c>1</c>, <c>0</c>.</summary>
    public static bool TryParseBoolean(string s, out bool value)
    {
        switch (s)
        {
            case "true":
            case "1":
                value = true;
                return true;
            case "false":
            case "0":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    /// <summary>XSD 1.1 Part 2 §3.3.3.1 <c>decimalLexicalRep</c>. Rounds beyond 28 significant digits (implementation-defined, F&amp;O 1.0 §17.1.1).</summary>
    public static XdmQName? ParseDecimal(string s, out decimal value)
    {
        value = 0m;
        if (!IsDecimalLexical(s, 0, s.Length))
        {
            return ErrorCodes.FORG0001;
        }

        try
        {
            value = decimal.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            return null;
        }
        catch (OverflowException)
        {
            return ErrorCodes.FOAR0002;
        }
    }

    /// <summary>XSD 1.1 Part 2 §3.4.13.1 <c>integerLexicalRep</c>: an optional sign and one or more digits.</summary>
    public static bool TryParseInteger(string s, out long small, out BigInteger big, out bool isBig)
    {
        small = 0;
        big = default;
        isBig = false;
        int i = 0;
        bool negative = false;
        if (s.Length > 0 && (s[0] == '+' || s[0] == '-'))
        {
            negative = s[0] == '-';
            i = 1;
        }

        if (i == s.Length)
        {
            return false;
        }

        ulong acc = 0;
        bool overflow = false;
        for (int j = i; j < s.Length; j++)
        {
            uint d = (uint)(s[j] - '0');
            if (d > 9)
            {
                return false;
            }

            if (!overflow)
            {
                if (acc > (ulong.MaxValue - d) / 10)
                {
                    overflow = true;
                }
                else
                {
                    acc = (acc * 10) + d;
                }
            }
        }

        if (!overflow)
        {
            if (!negative && acc <= long.MaxValue)
            {
                small = (long)acc;
                return true;
            }

            if (negative && acc <= 1UL << 63)
            {
                small = acc == 1UL << 63 ? long.MinValue : -(long)acc;
                return true;
            }
        }

        isBig = true;
        big = BigInteger.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>XSD 1.1 Part 2 §3.3.5.1 <c>doubleRep</c> (and §3.3.4.1 for float). <c>+INF</c> is accepted only under XSD 1.1.</summary>
    public static bool TryParseFloatingLexical(string s, XsdVersion version, out double special, out bool isSpecial)
    {
        special = 0;
        isSpecial = true;
        switch (s)
        {
            case "INF":
                special = double.PositiveInfinity;
                return true;
            case "+INF":
                special = double.PositiveInfinity;
                return version == XsdVersion.Xsd11;
            case "-INF":
                special = double.NegativeInfinity;
                return true;
            case "NaN":
                special = double.NaN;
                return true;
        }

        isSpecial = false;
        int e = s.IndexOfAny(ExponentChars);
        if (e < 0)
        {
            return IsDecimalLexical(s, 0, s.Length);
        }

        if (!IsDecimalLexical(s, 0, e))
        {
            return false;
        }

        int i = e + 1;
        if (i < s.Length && (s[i] == '+' || s[i] == '-'))
        {
            i++;
        }

        if (i == s.Length)
        {
            return false;
        }

        for (; i < s.Length; i++)
        {
            if (s[i] < '0' || s[i] > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static readonly char[] ExponentChars = { 'e', 'E' };

    /// <summary>Parses an <c>xs:double</c>.</summary>
    public static bool TryParseDouble(string s, XsdVersion version, out double value)
    {
        if (!TryParseFloatingLexical(s, version, out value, out bool isSpecial))
        {
            return false;
        }

        if (!isSpecial)
        {
            value = FloatingPoint.ParseDouble(s);
        }

        return true;
    }

    /// <summary>Parses an <c>xs:float</c>.</summary>
    public static bool TryParseFloat(string s, XsdVersion version, out float value)
    {
        if (!TryParseFloatingLexical(s, version, out double special, out bool isSpecial))
        {
            value = 0;
            return false;
        }

        value = isSpecial ? (float)special : FloatingPoint.ParseSingle(s);
        return true;
    }

    /// <summary>
    /// XSD 1.1 Part 2 §3.3.6.1 <c>durationLexicalRep</c>, restricted to the year-month or day-time
    /// fragments when <paramref name="targetCode"/> is one of the derived duration types
    /// (§3.4.26.1, §3.4.27.1).
    /// </summary>
    public static XdmQName? ParseDuration(string s, int targetCode, out int months, out decimal seconds)
    {
        months = 0;
        seconds = 0m;
        int i = 0;
        bool negative = false;
        if (i < s.Length && s[i] == '-')
        {
            negative = true;
            i++;
        }

        if (i >= s.Length || s[i] != 'P')
        {
            return ErrorCodes.FORG0001;
        }

        i++;
        decimal years = 0, monthsPart = 0, days = 0, hours = 0, minutes = 0, secs = 0;
        bool any = false, inTime = false, anyTime = false;
        int lastRank = 0;
        try
        {
            while (i < s.Length)
            {
                if (s[i] == 'T')
                {
                    if (inTime)
                    {
                        return ErrorCodes.FORG0001;
                    }

                    inTime = true;
                    lastRank = 3;
                    i++;
                    if (i == s.Length)
                    {
                        return ErrorCodes.FORG0001;
                    }

                    continue;
                }

                int start = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    i++;
                }

                int intEnd = i;
                bool hasFraction = false;
                if (i < s.Length && s[i] == '.')
                {
                    hasFraction = true;
                    i++;
                    int fracStart = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                    {
                        i++;
                    }

                    if (i == fracStart)
                    {
                        return ErrorCodes.FORG0001;
                    }
                }

                if (intEnd == start || i >= s.Length)
                {
                    return ErrorCodes.FORG0001;
                }

                char designator = s[i];
                int rank = inTime
                    ? designator switch { 'H' => 4, 'M' => 5, 'S' => 6, _ => 0 }
                    : designator switch { 'Y' => 1, 'M' => 2, 'D' => 3, _ => 0 };
                if (rank == 0 || rank <= lastRank || (hasFraction && rank != 6))
                {
                    return ErrorCodes.FORG0001;
                }

                lastRank = rank;
                decimal number = decimal.Parse(s.Substring(start, i - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                switch (rank)
                {
                    case 1: years = number; break;
                    case 2: monthsPart = number; break;
                    case 3: days = number; break;
                    case 4: hours = number; break;
                    case 5: minutes = number; break;
                    default: secs = number; break;
                }

                any = true;
                anyTime |= inTime;
                i++;
            }

            if (!any || (inTime && !anyTime))
            {
                return ErrorCodes.FORG0001;
            }

            // xs:yearMonthDuration has pattern [^DT]*; xs:dayTimeDuration has [^YM]*[DT].*
            if (targetCode == TypeCodes.YearMonthDuration && (inTime || s.IndexOf('D') >= 0))
            {
                return ErrorCodes.FORG0001;
            }

            if (targetCode == TypeCodes.DayTimeDuration && ContainsYearMonthDesignator(s))
            {
                return ErrorCodes.FORG0001;
            }

            decimal totalMonths = (years * 12m) + monthsPart;
            if (totalMonths > int.MaxValue)
            {
                return ErrorCodes.FODT0002;
            }

            months = (int)totalMonths;
            seconds = (days * 86400m) + (hours * 3600m) + (minutes * 60m) + secs;
        }
        catch (OverflowException)
        {
            return ErrorCodes.FODT0002;
        }

        if (negative)
        {
            months = -months;
            seconds = -seconds;
        }

        return null;
    }

    private static bool ContainsYearMonthDesignator(string s)
    {
        int t = s.IndexOf('T');
        int end = t < 0 ? s.Length : t;
        for (int i = 0; i < end; i++)
        {
            if (s[i] == 'Y' || s[i] == 'M')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses the lexical forms of <c>xs:dateTime</c>, <c>xs:date</c>, <c>xs:time</c> and the five
    /// Gregorian types (XSD 1.1 Part 2 §3.3.7-3.3.14 and §D.3). <paramref name="primitiveCode"/> picks
    /// the form. Missing fields take the F&amp;O 1.0 §10.4 reference values.
    /// </summary>
    public static XdmQName? ParseDateTime(string s, int primitiveCode, XsdVersion version, out XsDateTime value)
    {
        value = default;
        int i = 0;
        long year = 1972;
        int month = 12, day = 31, hour = 0, minute = 0;
        decimal second = 0m;
        bool needYear = primitiveCode is TypeCodes.DateTime or TypeCodes.Date or TypeCodes.GYearMonth or TypeCodes.GYear;
        bool needMonth = primitiveCode is TypeCodes.DateTime or TypeCodes.Date or TypeCodes.GYearMonth or TypeCodes.GMonthDay or TypeCodes.GMonth;
        bool needDay = primitiveCode is TypeCodes.DateTime or TypeCodes.Date or TypeCodes.GMonthDay or TypeCodes.GDay;
        bool needTime = primitiveCode is TypeCodes.DateTime or TypeCodes.Time;

        if (needYear)
        {
            bool negative = false;
            if (i < s.Length && s[i] == '-')
            {
                negative = true;
                i++;
            }

            int start = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9')
            {
                i++;
            }

            int digits = i - start;
            if (digits < 4 || (digits > 4 && s[start] == '0'))
            {
                return ErrorCodes.FORG0001;
            }

            if (digits > 10 || !long.TryParse(s.Substring(start, digits), NumberStyles.None, CultureInfo.InvariantCulture, out year) || year > int.MaxValue - 1)
            {
                return ErrorCodes.FODT0001;
            }

            if (year == 0 && version == XsdVersion.Xsd10)
            {
                return ErrorCodes.FORG0001;
            }

            if (negative)
            {
                year = version == XsdVersion.Xsd10 ? 1 - year : -year;
            }

            if (primitiveCode != TypeCodes.GYear && !Expect(s, ref i, '-'))
            {
                return ErrorCodes.FORG0001;
            }

            month = 1;
            day = 1;
        }
        else if (primitiveCode == TypeCodes.GDay)
        {
            if (!Expect(s, ref i, '-') || !Expect(s, ref i, '-') || !Expect(s, ref i, '-'))
            {
                return ErrorCodes.FORG0001;
            }
        }
        else if (needMonth)
        {
            if (!Expect(s, ref i, '-') || !Expect(s, ref i, '-'))
            {
                return ErrorCodes.FORG0001;
            }

            day = 1;
        }

        if (needMonth)
        {
            if (!TryRead2(s, ref i, out month) || month < 1 || month > 12)
            {
                return ErrorCodes.FORG0001;
            }

            if (needDay && !Expect(s, ref i, '-'))
            {
                return ErrorCodes.FORG0001;
            }
        }

        if (needDay)
        {
            if (!TryRead2(s, ref i, out day) || day < 1)
            {
                return ErrorCodes.FORG0001;
            }

            int maxDay = needYear ? XsDateTime.DaysInMonth((int)year, month) : needMonth ? XsDateTime.DaysInMonth(1972, month) : 31;
            if (day > maxDay)
            {
                return ErrorCodes.FORG0001;
            }
        }

        bool endOfDay = false;
        if (needTime)
        {
            if (primitiveCode == TypeCodes.DateTime && !Expect(s, ref i, 'T'))
            {
                return ErrorCodes.FORG0001;
            }

            if (!TryRead2(s, ref i, out hour) || !Expect(s, ref i, ':') ||
                !TryRead2(s, ref i, out minute) || !Expect(s, ref i, ':') ||
                !TryRead2(s, ref i, out int wholeSeconds))
            {
                return ErrorCodes.FORG0001;
            }

            second = wholeSeconds;
            if (i < s.Length && s[i] == '.')
            {
                int fracStart = i;
                i++;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                {
                    i++;
                }

                if (i == fracStart + 1)
                {
                    return ErrorCodes.FORG0001;
                }

                second += decimal.Parse("0" + s.Substring(fracStart, i - fracStart), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            }

            if (minute > 59 || wholeSeconds > 59)
            {
                return ErrorCodes.FORG0001;
            }

            if (hour == 24)
            {
                if (minute != 0 || second != 0m)
                {
                    return ErrorCodes.FORG0001;
                }

                hour = 0;
                endOfDay = true;
            }
            else if (hour > 23)
            {
                return ErrorCodes.FORG0001;
            }
        }

        short tz = XsDateTime.NoTimezone;
        if (i < s.Length)
        {
            if (s[i] == 'Z')
            {
                tz = 0;
                i++;
            }
            else if (s[i] == '+' || s[i] == '-')
            {
                bool negativeTz = s[i] == '-';
                i++;
                if (!TryRead2(s, ref i, out int tzHours) || !Expect(s, ref i, ':') || !TryRead2(s, ref i, out int tzMinutes) ||
                    tzMinutes > 59 || tzHours > 14 || (tzHours == 14 && tzMinutes != 0))
                {
                    return ErrorCodes.FORG0001;
                }

                tz = (short)((tzHours * 60) + tzMinutes);
                if (negativeTz)
                {
                    tz = (short)-tz;
                }
            }

            if (i != s.Length)
            {
                return ErrorCodes.FORG0001;
            }
        }

        if (endOfDay && primitiveCode == TypeCodes.DateTime)
        {
            // 24:00:00 is 00:00:00 on the following day (XSD 1.1 Part 2 §3.3.7.2).
            day++;
            if (day > XsDateTime.DaysInMonth((int)year, month))
            {
                day = 1;
                month++;
                if (month > 12)
                {
                    month = 1;
                    year++;
                    if (year > int.MaxValue - 1)
                    {
                        return ErrorCodes.FODT0001;
                    }
                }
            }
        }

        value = new XsDateTime((int)year, month, day, hour, minute, second, tz, version == XsdVersion.Xsd10);
        return null;
    }

    /// <summary>XSD 1.1 Part 2 §3.3.15.1: an even number of hexadecimal digits.</summary>
    public static bool TryParseHexBinary(string s, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if ((s.Length & 1) != 0)
        {
            return false;
        }

        var result = new byte[s.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            int hi = HexValue(s[2 * i]);
            int lo = HexValue(s[(2 * i) + 1]);
            if (hi < 0 || lo < 0)
            {
                return false;
            }

            result[i] = (byte)((hi << 4) | lo);
        }

        bytes = result;
        return true;
    }

    /// <summary>
    /// XSD 1.1 Part 2 §3.3.16.1 <c>Base64Binary</c>: groups of four base64 characters, each optionally
    /// followed by one space, with the padding rules that make the final bits zero.
    /// </summary>
    public static bool TryParseBase64Binary(string s, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var chars = new char[s.Length];
        int n = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == ' ')
            {
                if (i == 0 || s[i - 1] == ' ')
                {
                    return false;
                }

                continue;
            }

            chars[n++] = c;
        }

        if (n % 4 != 0)
        {
            return false;
        }

        if (n == 0)
        {
            return s.Length == 0;
        }

        int padding = chars[n - 1] == '=' ? (chars[n - 2] == '=' ? 2 : 1) : 0;
        for (int i = 0; i < n - padding; i++)
        {
            if (Base64Value(chars[i]) < 0)
            {
                return false;
            }
        }

        if (padding == 2 && "AQgw".IndexOf(chars[n - 3]) < 0)
        {
            return false;
        }

        if (padding == 1 && "AEIMQUYcgkosw048".IndexOf(chars[n - 2]) < 0)
        {
            return false;
        }

        bytes = Convert.FromBase64CharArray(chars, 0, n);
        return true;
    }

    private static int HexValue(char c) =>
        c >= '0' && c <= '9' ? c - '0' :
        c >= 'a' && c <= 'f' ? c - 'a' + 10 :
        c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    private static int Base64Value(char c) =>
        c >= 'A' && c <= 'Z' ? c - 'A' :
        c >= 'a' && c <= 'z' ? c - 'a' + 26 :
        c >= '0' && c <= '9' ? c - '0' + 52 :
        c == '+' ? 62 : c == '/' ? 63 : -1;

    /// <summary>Optional sign, then digits with at most one decimal point and at least one digit.</summary>
    private static bool IsDecimalLexical(string s, int start, int end)
    {
        int i = start;
        if (i < end && (s[i] == '+' || s[i] == '-'))
        {
            i++;
        }

        bool digits = false, point = false;
        for (; i < end; i++)
        {
            char c = s[i];
            if (c >= '0' && c <= '9')
            {
                digits = true;
            }
            else if (c == '.' && !point)
            {
                point = true;
            }
            else
            {
                return false;
            }
        }

        return digits;
    }

    private static bool Expect(string s, ref int i, char c)
    {
        if (i < s.Length && s[i] == c)
        {
            i++;
            return true;
        }

        return false;
    }

    private static bool TryRead2(string s, ref int i, out int value)
    {
        value = 0;
        if (i + 2 > s.Length)
        {
            return false;
        }

        int a = s[i] - '0', b = s[i + 1] - '0';
        if ((uint)a > 9 || (uint)b > 9)
        {
            return false;
        }

        value = (a * 10) + b;
        i += 2;
        return true;
    }
}
