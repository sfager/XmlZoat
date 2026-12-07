using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NetMatch = System.Text.RegularExpressions.Match;
using NetRegexTimeout = System.Text.RegularExpressions.RegexMatchTimeoutException;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Regex;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterRegexFunctions(Registrar r)
    {
        // fn:matches (F&O 1.0 §7.6.2): whether the pattern matches anywhere in the input.
        r.Add("matches", Sig.Boolean, new FunctionBody { Boolean = (c, a) => Matches(Str(a[0], c), Str(a[1], c), string.Empty) }, Dependencies.None, Sig.StringOpt, Sig.String);
        r.Add("matches", Sig.Boolean, new FunctionBody { Boolean = (c, a) => Matches(Str(a[0], c), Str(a[1], c), Str(a[2], c)) }, Dependencies.None, Sig.StringOpt, Sig.String, Sig.String);

        // fn:replace (§7.6.3).
        r.Add("replace", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Replace(Str(a[0], c), Str(a[1], c), Str(a[2], c), string.Empty)) }, Dependencies.None, Sig.StringOpt, Sig.String, Sig.String);
        r.Add("replace", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Replace(Str(a[0], c), Str(a[1], c), Str(a[2], c), Str(a[3], c))) }, Dependencies.None, Sig.StringOpt, Sig.String, Sig.String, Sig.String);

        // fn:tokenize (§7.6.4).
        r.Add("tokenize", Sig.StringStar, new FunctionBody { Sequence = (c, a) => Tokenize(Str(a[0], c), Str(a[1], c), string.Empty) }, Dependencies.None, Sig.StringOpt, Sig.String);
        r.Add("tokenize", Sig.StringStar, new FunctionBody { Sequence = (c, a) => Tokenize(Str(a[0], c), Str(a[1], c), Str(a[2], c)) }, Dependencies.None, Sig.StringOpt, Sig.String, Sig.String);
    }

    /// <summary>Runs a match, turning a runaway pattern into a catchable dynamic error rather than a hang.</summary>
    private static T Guard<T>(Func<T> match)
    {
        try
        {
            return match();
        }
        catch (NetRegexTimeout)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOER0000, "The regular expression took longer than " + XsdRegex.MatchTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " seconds to match and was abandoned.");
        }
    }

    private static bool Matches(string input, string pattern, string flags)
    {
        XsdRegex regex = XsdRegex.Get(pattern, flags);
        return Guard(() => regex.Regex.IsMatch(input));
    }

    private static XsdRegex NonEmptyPattern(string pattern, string flags, string function)
    {
        XsdRegex regex = XsdRegex.Get(pattern, flags);
        if (Guard(() => regex.Regex.IsMatch(string.Empty)))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORX0003, "The pattern '" + pattern + "' passed to fn:" + function + " matches a zero-length string.");
        }

        return regex;
    }

    private static string Replace(string input, string pattern, string replacement, string flags)
    {
        XsdRegex regex = NonEmptyPattern(pattern, flags, "replace");
        List<object> parts = ParseReplacement(replacement);
        return Guard(() =>
        {
            var sb = new StringBuilder();
            int last = 0;
            for (NetMatch m = regex.Regex.Match(input); m.Success; m = m.NextMatch())
            {
                sb.Append(input, last, m.Index - last);
                AppendReplacement(sb, parts, m, regex.GroupCount);
                last = m.Index + m.Length;
            }

            return last == 0 && sb.Length == 0 ? input : sb.Append(input, last, input.Length - last).ToString();
        });
    }

    /// <summary>
    /// Splits a replacement string into literal text (string) and group references (int) (F&amp;O 1.0 §7.6.3). A
    /// <c>$</c> must be followed by a digit and a <c>\</c> by <c>\</c> or <c>$</c>; anything else is FORX0004.
    /// </summary>
    private static List<object> ParseReplacement(string replacement)
    {
        var parts = new List<object>();
        var text = new StringBuilder();
        for (int i = 0; i < replacement.Length; i++)
        {
            char c = replacement[i];
            if (c == '\\')
            {
                if (i + 1 >= replacement.Length || (replacement[i + 1] != '\\' && replacement[i + 1] != '$'))
                {
                    throw ErrorCodes.CreateException(ErrorCodes.FORX0004, "In the replacement string, '\\' must be followed by '\\' or '$'.");
                }

                text.Append(replacement[++i]);
            }
            else if (c == '$')
            {
                if (i + 1 >= replacement.Length || replacement[i + 1] < '0' || replacement[i + 1] > '9')
                {
                    throw ErrorCodes.CreateException(ErrorCodes.FORX0004, "In the replacement string, '$' must be followed by a digit.");
                }

                if (text.Length > 0)
                {
                    parts.Add(text.ToString());
                    text.Clear();
                }

                // The digits are resolved against the group count when the replacement is applied.
                int start = ++i;
                while (i + 1 < replacement.Length && replacement[i + 1] >= '0' && replacement[i + 1] <= '9')
                {
                    i++;
                }

                parts.Add(new GroupReference(replacement.Substring(start, i - start + 1)));
            }
            else
            {
                text.Append(c);
            }
        }

        if (text.Length > 0)
        {
            parts.Add(text.ToString());
        }

        return parts;
    }

    private sealed class GroupReference
    {
        public GroupReference(string digits) => Digits = digits;

        public string Digits { get; }
    }

    private static void AppendReplacement(StringBuilder sb, List<object> parts, NetMatch m, int groupCount)
    {
        foreach (object part in parts)
        {
            if (part is string s)
            {
                sb.Append(s);
                continue;
            }

            // $N takes as many digits as still name an existing group, but always at least the first digit.
            string digits = ((GroupReference)part).Digits;
            int take = 1;
            int number = digits[0] - '0';
            while (take < digits.Length && (number * 10) + (digits[take] - '0') <= groupCount)
            {
                number = (number * 10) + (digits[take] - '0');
                take++;
            }

            if (number <= groupCount)
            {
                sb.Append(m.Groups[number].Value);
            }

            sb.Append(digits, take, digits.Length - take);
        }
    }

    private static SequenceIterator Tokenize(string input, string pattern, string flags)
    {
        XsdRegex regex = NonEmptyPattern(pattern, flags, "tokenize");
        if (input.Length == 0)
        {
            return SequenceIterator.Empty;
        }

        return Guard(() =>
        {
            var tokens = new List<Item>();
            int last = 0;
            for (NetMatch m = regex.Regex.Match(input); m.Success; m = m.NextMatch())
            {
                tokens.Add(StringValue.Of(input.Substring(last, m.Index - last)));
                last = m.Index + m.Length;
            }

            tokens.Add(StringValue.Of(input.Substring(last)));
            return SequenceIterator.Of(tokens.ToArray());
        });
    }
}
