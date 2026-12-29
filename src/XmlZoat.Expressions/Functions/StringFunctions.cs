using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Core.Platform;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterStringFunctions(Registrar r)
    {
        // fn:concat (F&O 1.0 §7.4.1): the string values of two or more arguments; an empty argument is "".
        r.AddVariadic("concat", 2, Sig.String, new FunctionBody { Scalar = Concat }, Sig.AtomicOpt);

        // fn:string-join (§7.4.2).
        r.Add("string-join", Sig.String, new FunctionBody { Scalar = StringJoin }, Dependencies.None, Sig.StringStar, Sig.String);

        // fn:string-length (§7.4.4): the number of Unicode code points.
        r.AddWithContextItem("string-length", Sig.Integer, new FunctionBody { Scalar = (c, a) => IntegerValue.Of(CodePointLength(Str(a[0], c))) }, Sig.StringOpt, contextParameter: Sig.ItemOpt);

        // fn:substring (§7.4.3), with positions counted in code points.
        r.Add("substring", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Substring(Str(a[0], c), Dbl(a[1], c), double.PositiveInfinity, toEnd: true)) }, Dependencies.None, Sig.StringOpt, Sig.Double);
        r.Add("substring", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Substring(Str(a[0], c), Dbl(a[1], c), Dbl(a[2], c))) }, Dependencies.None, Sig.StringOpt, Sig.Double, Sig.Double);

        RegisterCollated(r);

        // fn:upper-case (§7.4.7), fn:lower-case (§7.4.8).
        r.Add("upper-case", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(CaseMapping.ToUpper(Str(a[0], c))) }, Dependencies.None, Sig.StringOpt);
        r.Add("lower-case", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(CaseMapping.ToLower(Str(a[0], c))) }, Dependencies.None, Sig.StringOpt);

        // fn:normalize-unicode (§7.4.6).
        r.Add("normalize-unicode", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(NormalizeUnicode(Str(a[0], c), "NFC")) }, Dependencies.None, Sig.StringOpt);
        r.Add("normalize-unicode", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(NormalizeUnicode(Str(a[0], c), Str(a[1], c))) }, Dependencies.None, Sig.StringOpt, Sig.String);

        // fn:normalize-space (§7.4.5) and fn:translate (§7.4.9).
        r.AddWithContextItem("normalize-space", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(NormalizeSpace(Str(a[0], c))) }, Sig.StringOpt, contextParameter: Sig.ItemOpt);
        r.Add("translate", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Translate(Str(a[0], c), Str(a[1], c), Str(a[2], c))) }, Dependencies.None, Sig.StringOpt, Sig.String, Sig.String);

        // fn:compare (§7.3.2) and fn:codepoint-equal (§7.3.3), with the codepoint collation.
        r.Add(
            "codepoint-equal",
            Sig.Of(BuiltInTypes.Boolean, true, false),
            new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is { } x && a[1].EvaluateItem(c) is { } y ? BooleanValue.Of(string.Equals(x.GetStringValue(), y.GetStringValue(), StringComparison.Ordinal)) : null },
            Dependencies.None,
            Sig.StringOpt,
            Sig.StringOpt);

        // fn:string-to-codepoints (§7.2.2) and fn:codepoints-to-string (§7.2.1).
        r.Add("string-to-codepoints", Sig.IntegerStar, new FunctionBody { Sequence = (c, a) => StringToCodepoints(Str(a[0], c)) }, Dependencies.None, Sig.StringOpt);
        r.Add("codepoints-to-string", Sig.String, new FunctionBody { Scalar = CodepointsToString }, Dependencies.None, Sig.IntegerStar);
    }

    private static StringValue Concat(DynamicContext c, Expression[] a)
    {
        var sb = new StringBuilder();
        foreach (Expression e in a)
        {
            sb.Append(Str(e, c));
        }

        return StringValue.Of(sb.ToString());
    }

    private static StringValue StringJoin(DynamicContext c, Expression[] a)
    {
        string separator = Str(a[1], c);
        var sb = new StringBuilder();
        SequenceIterator it = a[0].Iterate(c);
        bool first = true;
        while (it.MoveNext())
        {
            if (!first)
            {
                sb.Append(separator);
            }

            sb.Append(it.Current.GetStringValue());
            first = false;
        }

        return StringValue.Of(sb.ToString());
    }

    private static bool HasSurrogates(string s)
    {
        foreach (char ch in s)
        {
            if (char.IsSurrogate(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static long CodePointLength(string s)
    {
        long n = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                i++;
            }

            n++;
        }

        return n;
    }

    private static int[] ToCodePoints(string s)
    {
        var list = new List<int>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                list.Add(char.ConvertToUtf32(s[i], s[i + 1]));
                i++;
            }
            else
            {
                list.Add(s[i]);
            }
        }

        return list.ToArray();
    }

    private static void AppendCodePoint(StringBuilder sb, int cp)
    {
        if (cp >= 0x10000)
        {
            sb.Append(char.ConvertFromUtf32(cp));
        }
        else
        {
            sb.Append((char)cp);
        }
    }

    /// <summary>fn:substring: the code points at positions p with round(start) &lt;= p &lt; round(start) + round(length) (F&amp;O 1.0 §7.4.3).</summary>
    private static string Substring(string s, double start, double length, bool toEnd = false)
    {
        if (double.IsNaN(start) || (!toEnd && double.IsNaN(length)))
        {
            return string.Empty;
        }

        // The two-argument form runs to the end of the string, even when the start is -INF (F&O 1.0 §7.4.3).
        double first = XRound(start);
        double end = toEnd ? double.PositiveInfinity : first + XRound(length);
        if (double.IsNaN(end))
        {
            return string.Empty;
        }

        bool surrogates = HasSurrogates(s);
        long total = surrogates ? CodePointLength(s) : s.Length;
        double from = Math.Max(first, 1d);
        double to = Math.Min(end, total + 1d);
        if (to <= from)
        {
            return string.Empty;
        }

        int skip = (int)(from - 1);
        int take = (int)(to - from);
        if (!surrogates)
        {
            return s.Substring(skip, take);
        }

        int[] cps = ToCodePoints(s);
        var sb = new StringBuilder();
        for (int i = skip; i < skip + take; i++)
        {
            AppendCodePoint(sb, cps[i]);
        }

        return sb.ToString();
    }

    private static string SubstringBefore(string s, string t)
    {
        int i = t.Length == 0 ? 0 : s.IndexOf(t, StringComparison.Ordinal);
        return i < 0 ? string.Empty : s.Substring(0, i);
    }

    private static string SubstringAfter(string s, string t)
    {
        if (t.Length == 0)
        {
            return s;
        }

        int i = s.IndexOf(t, StringComparison.Ordinal);
        return i < 0 ? string.Empty : s.Substring(i + t.Length);
    }

    /// <summary>Strips leading and trailing whitespace and collapses runs to one space; whitespace here is #x20, #x9, #xD and #xA only (F&amp;O 1.0 §7.4.5).</summary>
    /// <summary>
    /// Normalizes to NFC, NFD, NFKC or NFKD, or not at all for an empty form (F&amp;O 1.0 §7.4.6). The form is
    /// trimmed and compared without regard to case. FULLY-NORMALIZED and other forms are unsupported (FOCH0003).
    /// </summary>
    private static string NormalizeUnicode(string value, string form)
    {
        NormalizationForm target;
        switch (form.Trim().ToUpperInvariant())
        {
            case "":
                return value;
            case "NFC":
                target = NormalizationForm.FormC;
                break;
            case "NFD":
                target = NormalizationForm.FormD;
                break;
            case "NFKC":
                target = NormalizationForm.FormKC;
                break;
            case "NFKD":
                target = NormalizationForm.FormKD;
                break;
            default:
                throw ErrorCodes.CreateException(ErrorCodes.FOCH0003, "The normalization form '" + form + "' is not supported.");
        }

        try
        {
            return UnicodeNormalization.Normalize(value, target);
        }
        catch (ArgumentException)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOCH0001, "The string contains an unpaired surrogate and cannot be normalized.");
        }
    }

    private static string NormalizeSpace(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool pending = false;
        foreach (char ch in s)
        {
            if (ch is ' ' or '\t' or '\r' or '\n')
            {
                pending = sb.Length > 0;
            }
            else
            {
                if (pending)
                {
                    sb.Append(' ');
                    pending = false;
                }

                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static string Translate(string s, string map, string trans)
    {
        int[] from = ToCodePoints(map);
        int[] to = ToCodePoints(trans);
        var sb = new StringBuilder(s.Length);
        foreach (int cp in ToCodePoints(s))
        {
            int i = Array.IndexOf(from, cp);
            if (i < 0)
            {
                AppendCodePoint(sb, cp);
            }
            else if (i < to.Length)
            {
                AppendCodePoint(sb, to[i]);
            }
        }

        return sb.ToString();
    }

    private static SequenceIterator StringToCodepoints(string s)
    {
        int[] cps = ToCodePoints(s);
        var items = new Item[cps.Length];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = IntegerValue.Of(cps[i]);
        }

        return SequenceIterator.Of(items);
    }

    private static StringValue CodepointsToString(DynamicContext c, Expression[] a)
    {
        var sb = new StringBuilder();
        SequenceIterator it = a[0].Iterate(c);
        while (it.MoveNext())
        {
            var i = (IntegerValue)it.Current;
            if (!i.TryGetInt64(out long cp) || !IsXmlChar(cp))
            {
                throw ErrorCodes.CreateException(ErrorCodes.FOCH0001, "The value " + i.GetStringValue() + " is not the code point of a valid XML character.");
            }

            AppendCodePoint(sb, (int)cp);
        }

        return StringValue.Of(sb.ToString());
    }

    private static bool IsXmlChar(long cp) =>
        cp == 0x9 || cp == 0xA || cp == 0xD || (cp >= 0x20 && cp <= 0xD7FF) || (cp >= 0xE000 && cp <= 0xFFFD) || (cp >= 0x10000 && cp <= 0x10FFFF);
}
