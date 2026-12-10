using System.Collections.Generic;
using System.Text;

namespace XmlZoat.Expressions.Functions;

/// <summary>
/// Full case mapping for <c>fn:upper-case</c> and <c>fn:lower-case</c> (F&amp;O 1.0 §7.4.7, §7.4.8): the .NET
/// invariant mapping plus the unconditional one-to-many entries of Unicode SpecialCasing.txt.
/// </summary>
internal static class CaseMapping
{
    // Uppercase expansions (SpecialCasing.txt, unconditional entries).
    private static readonly Dictionary<char, string> Upper = new()
    {
        ['ß'] = "SS",
        ['ŉ'] = "ʼN",
        ['ǰ'] = "J̌",
        ['ΐ'] = "Ϊ́",
        ['ΰ'] = "Ϋ́",
        ['և'] = "ԵՒ",
        ['ẖ'] = "H̱",
        ['ẗ'] = "T̈",
        ['ẘ'] = "W̊",
        ['ẙ'] = "Y̊",
        ['ẚ'] = "Aʾ",
        ['ﬀ'] = "FF",
        ['ﬁ'] = "FI",
        ['ﬂ'] = "FL",
        ['ﬃ'] = "FFI",
        ['ﬄ'] = "FFL",
        ['ﬅ'] = "ST",
        ['ﬆ'] = "ST",
        ['ﬓ'] = "ՄՆ",
        ['ﬔ'] = "ՄԵ",
        ['ﬕ'] = "ՄԻ",
        ['ﬖ'] = "ՎՆ",
        ['ﬗ'] = "ՄԽ",
    };

    /// <summary>Upper-cases a string, expanding characters that map to several.</summary>
    public static string ToUpper(string s)
    {
        var sb = new StringBuilder(s.Length + 4);
        foreach (char c in s)
        {
            if (Upper.TryGetValue(c, out string? expansion))
            {
                sb.Append(expansion);
            }
            else if (c == '\u00B5')
            {
                sb.Append('\u039C');
            }
            else
            {
                sb.Append(char.ToUpperInvariant(c));
            }
        }

        return sb.ToString();
    }

    /// <summary>Lower-cases a string; U+0130 becomes <c>i</c> followed by U+0307.</summary>
    public static string ToLower(string s)
    {
        int dotted = s.IndexOf('İ');
        if (dotted < 0)
        {
            return s.ToLowerInvariant();
        }

        var sb = new StringBuilder(s.Length + 1);
        foreach (char c in s)
        {
            if (c == 'İ')
            {
                sb.Append("i̇");
            }
            else
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString();
    }
}
