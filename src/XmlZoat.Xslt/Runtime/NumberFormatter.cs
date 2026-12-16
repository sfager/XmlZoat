using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace XmlZoat.Xslt.Runtime;

/// <summary>Converts a sequence of integers to a string by a format string (XSLT 2.0 §12.3), as <c>xsl:number</c> and <c>format-date</c> need.</summary>
internal static class NumberFormatter
{
    private static readonly string[] Ones =
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen",
        "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen",
    };

    private static readonly string[] Tens = { string.Empty, string.Empty, "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

    private static readonly string[] OrdinalOnes =
    {
        "zeroth", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth", "thirteenth",
        "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth",
    };

    private static readonly string[] OrdinalTens = { string.Empty, string.Empty, "twentieth", "thirtieth", "fortieth", "fiftieth", "sixtieth", "seventieth", "eightieth", "ninetieth" };

    private static readonly string[] Scales = { string.Empty, "thousand", "million", "billion", "trillion" };

    private static readonly string[] RomanSymbols = { "m", "cm", "d", "cd", "c", "xc", "l", "xl", "x", "ix", "v", "iv", "i" };

    private static readonly int[] RomanValues = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };

    /// <summary>Formats <paramref name="numbers"/>; each is at least zero.</summary>
    /// <param name="numbers">The place marker.</param>
    /// <param name="format">The <c>format</c> attribute: prefix, format tokens, separators and suffix.</param>
    /// <param name="ordinal">The <c>ordinal</c> attribute, or null.</param>
    /// <param name="groupSeparator">The grouping separator, or null; it applies with <paramref name="groupSize"/> to decimal tokens.</param>
    /// <param name="groupSize">The size of a group, or 0.</param>
    public static string Format(IReadOnlyList<long> numbers, string format, string? ordinal, string? groupSeparator, int groupSize)
    {
        // Split the format into maximal runs of alphanumeric and non-alphanumeric characters (§12.3).
        var tokens = new List<string>();
        var separators = new List<string>();
        string prefix = string.Empty;
        string suffix = string.Empty;
        int i = 0;
        bool first = true;
        while (i < format.Length)
        {
            int start = i;
            bool alnum = IsAlphanumeric(format, i);
            while (i < format.Length && IsAlphanumeric(format, i) == alnum)
            {
                i += char.IsHighSurrogate(format[i]) && i + 1 < format.Length ? 2 : 1;
            }

            string run = format.Substring(start, i - start);
            if (alnum)
            {
                tokens.Add(run);
            }
            else if (first)
            {
                prefix = run;
            }
            else if (i >= format.Length)
            {
                suffix = run;
            }
            else
            {
                separators.Add(run);
            }

            first = false;
        }

        if (tokens.Count == 0)
        {
            // A single non-alphanumeric token is both the prefix and the suffix.
            suffix = prefix;
            tokens.Add("1");
        }

        var sb = new StringBuilder(prefix);
        for (int n = 0; n < numbers.Count; n++)
        {
            int t = Math.Min(n, tokens.Count - 1);
            if (n > 0)
            {
                sb.Append(t == 0 || t - 1 >= separators.Count ? "." : separators[t - 1]);
            }

            sb.Append(FormatOne(numbers[n], tokens[t], ordinal, groupSeparator, groupSize));
        }

        return sb.Append(suffix).ToString();
    }

    private static bool IsAlphanumeric(string s, int index)
    {
        switch (CharUnicodeInfo.GetUnicodeCategory(s, index))
        {
            case UnicodeCategory.DecimalDigitNumber:
            case UnicodeCategory.LetterNumber:
            case UnicodeCategory.OtherNumber:
            case UnicodeCategory.UppercaseLetter:
            case UnicodeCategory.LowercaseLetter:
            case UnicodeCategory.TitlecaseLetter:
            case UnicodeCategory.ModifierLetter:
            case UnicodeCategory.OtherLetter:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Formats one number by one format token.</summary>
    public static string FormatOne(long number, string token, string? ordinal, string? groupSeparator, int groupSize)
    {
        bool isOrdinal = !string.IsNullOrEmpty(ordinal);
        switch (token)
        {
            case "a" or "A":
                if (number >= 1)
                {
                    return Alphabetic(number, token[0]);
                }

                break;
            case "i" or "I":
                if (number is >= 1 and <= 4999)
                {
                    string roman = Roman(number);
                    return token == "I" ? roman.ToUpperInvariant() : roman;
                }

                break;
            case "w" or "W" or "Ww":
                string words = Words(number, isOrdinal);
                return token == "w" ? words : token == "W" ? words.ToUpperInvariant() : TitleCase(words);
            case "α" or "Α":
                if (number >= 1)
                {
                    return Greek(number, token == "Α");
                }

                break;
            default:
                if (DecimalZero(token) is { } zero)
                {
                    int width = 0;
                    for (int k = 0; k < token.Length; k += char.IsHighSurrogate(token[k]) ? 2 : 1)
                    {
                        width++;
                    }

                    return Decimal(number, zero, width, isOrdinal, groupSeparator, groupSize);
                }

                break;
        }

        // Any other token, and a number outside the range of its sequence, is formatted by the token 1.
        return Decimal(number, '0', 1, isOrdinal, groupSeparator, groupSize);
    }

    /// <summary>The code point of the zero of the digit family of <paramref name="token"/>, if it is a decimal token: all digits, the last of which has the value one.</summary>
    internal static int? DecimalZero(string token)
    {
        int last = token.Length - 1;
        if (last > 0 && char.IsLowSurrogate(token[last]))
        {
            last--;
        }

        if (CharUnicodeInfo.GetDecimalDigitValue(token, last) != 1)
        {
            return null;
        }

        for (int k = 0; k < last; k += char.IsHighSurrogate(token[k]) ? 2 : 1)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(token, k) != UnicodeCategory.DecimalDigitNumber)
            {
                return null;
            }
        }

        return char.ConvertToUtf32(token, last) - 1;
    }

    private static string Decimal(long number, int zero, int width, bool ordinal, string? groupSeparator, int groupSize)
    {
        string digits = number.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        if (!string.IsNullOrEmpty(groupSeparator) && groupSize > 0 && digits.Length > groupSize)
        {
            var grouped = new StringBuilder();
            for (int k = 0; k < digits.Length; k++)
            {
                if (k > 0 && (digits.Length - k) % groupSize == 0)
                {
                    grouped.Append(groupSeparator);
                }

                grouped.Append(digits[k]);
            }

            digits = grouped.ToString();
        }

        if (zero != '0')
        {
            var mapped = new StringBuilder();
            foreach (char c in digits)
            {
                if (c is >= '0' and <= '9')
                {
                    mapped.Append(char.ConvertFromUtf32(zero + (c - '0')));
                }
                else
                {
                    mapped.Append(c);
                }
            }

            digits = mapped.ToString();
        }

        if (ordinal && zero == '0')
        {
            long tail = number % 100;
            digits += tail is >= 11 and <= 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        }

        return digits;
    }

    private static string Alphabetic(long number, char token)
    {
        char a = token == 'A' ? 'A' : 'a';
        var sb = new StringBuilder();
        while (number > 0)
        {
            number--;
            sb.Insert(0, (char)(a + (int)(number % 26)));
            number /= 26;
        }

        return sb.ToString();
    }

    private static string Greek(long number, bool upper)
    {
        const string lower = "αβγδεζηθικλμνξοπρστυφχψω";
        var sb = new StringBuilder();
        while (number > 0)
        {
            number--;
            sb.Insert(0, lower[(int)(number % lower.Length)]);
            number /= lower.Length;
        }

        return upper ? sb.ToString().ToUpperInvariant() : sb.ToString();
    }

    private static string Roman(long number)
    {
        var sb = new StringBuilder();
        for (int k = 0; k < RomanValues.Length; k++)
        {
            while (number >= RomanValues[k])
            {
                sb.Append(RomanSymbols[k]);
                number -= RomanValues[k];
            }
        }

        return sb.ToString();
    }

    private static string TitleCase(string words)
    {
        var sb = new StringBuilder(words.Length);
        bool start = true;
        foreach (char c in words)
        {
            sb.Append(start ? char.ToUpperInvariant(c) : c);
            start = c is ' ' or '-';
        }

        return sb.ToString();
    }

    /// <summary>English words: <c>one hundred and one</c>, and with <paramref name="ordinal"/> <c>one hundred and first</c>.</summary>
    private static string Words(long number, bool ordinal)
    {
        if (number == 0)
        {
            return ordinal ? OrdinalOnes[0] : Ones[0];
        }

        var groups = new List<string>();
        int scale = 0;
        long rest = number;
        var parts = new List<long>();
        while (rest > 0)
        {
            parts.Add(rest % 1000);
            rest /= 1000;
        }

        if (parts.Count > Scales.Length)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        for (scale = parts.Count - 1; scale >= 0; scale--)
        {
            if (parts[scale] == 0)
            {
                continue;
            }

            string chunk = Below1000(parts[scale], ordinal && scale == 0 && AllLowerZero(parts, scale), groups.Count > 0 && scale == 0);
            if (scale > 0)
            {
                chunk += " " + Scales[scale] + (ordinal && AllLowerZero(parts, scale) ? "th" : string.Empty);
            }

            groups.Add(chunk);
        }

        string text = string.Join(" ", groups);

        // A number that ends in an exact multiple of a scale word, such as one thousand, is ordinal as "one thousandth".
        return text;
    }

    private static bool AllLowerZero(List<long> parts, int scale)
    {
        for (int k = 0; k < scale; k++)
        {
            if (parts[k] != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static string Below1000(long n, bool ordinal, bool needAnd)
    {
        var sb = new StringBuilder();
        long hundreds = n / 100;
        long rest = n % 100;
        if (hundreds > 0)
        {
            sb.Append(Ones[hundreds]).Append(" hundred");
            if (rest == 0 && ordinal)
            {
                sb.Append("th");
            }
        }

        if (rest > 0)
        {
            if (hundreds > 0 || needAnd)
            {
                sb.Append(hundreds > 0 ? " and " : "and ");
            }

            if (rest < 20)
            {
                sb.Append(ordinal ? OrdinalOnes[rest] : Ones[rest]);
            }
            else
            {
                long ten = rest / 10;
                long one = rest % 10;
                if (one == 0)
                {
                    sb.Append(ordinal ? OrdinalTens[ten] : Tens[ten]);
                }
                else
                {
                    sb.Append(Tens[ten]).Append('-').Append(ordinal ? OrdinalOnes[one] : Ones[one]);
                }
            }
        }

        return sb.ToString();
    }
}
