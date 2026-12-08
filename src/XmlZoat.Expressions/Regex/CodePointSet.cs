using System;
using System.Collections.Generic;
using System.Text;

namespace XmlZoat.Expressions.Regex;

/// <summary>
/// A set of Unicode code points as sorted, disjoint, non-adjacent ranges. The XSD regular expression translator
/// builds every character class as one of these so that negation, subtraction and case closure are exact, then
/// writes it out as a .NET class that matches whole code points even outside the Basic Multilingual Plane.
/// </summary>
internal sealed class CodePointSet
{
    /// <summary>The highest code point.</summary>
    public const int MaxCodePoint = 0x10FFFF;

    private readonly List<int> _bounds = new(); // lo0, hi0, lo1, hi1, ...

    /// <summary>The characters a regular expression can match: every code point except the surrogates.</summary>
    public static CodePointSet Universe()
    {
        var s = new CodePointSet();
        s.Add(0, 0xD7FF);
        s.Add(0xE000, MaxCodePoint);
        return s;
    }

    /// <summary>A set holding one code point.</summary>
    public static CodePointSet Of(int cp)
    {
        var s = new CodePointSet();
        s.Add(cp, cp);
        return s;
    }

    /// <summary>The number of ranges.</summary>
    public int RangeCount => _bounds.Count / 2;

    /// <summary>Whether the set has no code points.</summary>
    public bool IsEmpty => _bounds.Count == 0;

    public int Low(int range) => _bounds[range * 2];

    public int High(int range) => _bounds[(range * 2) + 1];

    /// <summary>Adds the inclusive range <paramref name="lo"/>..<paramref name="hi"/>.</summary>
    public void Add(int lo, int hi)
    {
        if (lo > hi)
        {
            return;
        }

        // Find the first range that touches or follows the new one, and merge forward.
        int i = 0;
        while (i < RangeCount && High(i) < lo - 1)
        {
            i++;
        }

        int mergedLo = lo;
        int mergedHi = hi;
        int j = i;
        while (j < RangeCount && Low(j) <= hi + 1)
        {
            mergedLo = Math.Min(mergedLo, Low(j));
            mergedHi = Math.Max(mergedHi, High(j));
            j++;
        }

        _bounds.RemoveRange(i * 2, (j - i) * 2);
        _bounds.Insert(i * 2, mergedHi);
        _bounds.Insert(i * 2, mergedLo);
    }

    /// <summary>Adds every code point of <paramref name="other"/>.</summary>
    public void AddSet(CodePointSet other)
    {
        for (int i = 0; i < other.RangeCount; i++)
        {
            Add(other.Low(i), other.High(i));
        }
    }

    /// <summary>The code points of <see cref="Universe"/> that are not in this set.</summary>
    public CodePointSet Complement()
    {
        var result = new CodePointSet();
        int next = 0;
        for (int i = 0; i < RangeCount; i++)
        {
            result.Add(next, Low(i) - 1);
            next = High(i) + 1;
        }

        result.Add(next, MaxCodePoint);
        return result.Subtract(Surrogates());
    }

    /// <summary>The code points of this set that are not in <paramref name="other"/>.</summary>
    public CodePointSet Subtract(CodePointSet other)
    {
        var result = new CodePointSet();
        int j = 0;
        for (int i = 0; i < RangeCount; i++)
        {
            int lo = Low(i);
            int hi = High(i);
            while (j < other.RangeCount && other.High(j) < lo)
            {
                j++;
            }

            int k = j;
            while (lo <= hi)
            {
                if (k >= other.RangeCount || other.Low(k) > hi)
                {
                    result.Add(lo, hi);
                    break;
                }

                if (other.Low(k) > lo)
                {
                    result.Add(lo, other.Low(k) - 1);
                }

                lo = Math.Max(lo, other.High(k) + 1);
                k++;
            }
        }

        return result;
    }

    /// <summary>Whether <paramref name="cp"/> is in the set.</summary>
    public bool Contains(int cp)
    {
        int lo = 0, hi = RangeCount - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (cp < Low(mid))
            {
                hi = mid - 1;
            }
            else if (cp > High(mid))
            {
                lo = mid + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Adds the simple case variants of every member (used for the <c>i</c> flag): the set a case-insensitive match
    /// of this set accepts. Only the Basic Multilingual Plane has simple invariant case mappings in .NET.
    /// </summary>
    public CodePointSet CaseClosure()
    {
        var result = new CodePointSet();
        result.AddSet(this);
        for (int i = 0; i < RangeCount; i++)
        {
            int hi = Math.Min(High(i), 0xFFFF);
            for (int cp = Low(i); cp <= hi; cp++)
            {
                if (cp >= 0xD800 && cp <= 0xDFFF)
                {
                    continue;
                }

                if (FoldGroups.Value.TryGetValue((char)cp, out char[]? group))
                {
                    foreach (char member in group)
                    {
                        result.Add(member, member);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// For each character with case variants, every character that shares its simple case folding, so that, for example,
    /// the Kelvin sign (U+212A) is in the group of <c>K</c> and <c>k</c>.
    /// </summary>
    private static readonly Lazy<System.Collections.Generic.Dictionary<char, char[]>> FoldGroups = new(BuildFoldGroups);

    /// <summary>Characters whose simple case folding differs from their invariant case mapping on some runtimes (the .NET Framework tables lack them), so every target agrees.</summary>
    private static readonly System.Collections.Generic.Dictionary<char, char> SpecialFolds = new()
    {
        [(char)0x212A] = 'k', // Kelvin sign
        [(char)0x017F] = 's', // long s
        [(char)0x212B] = (char)0x00E5, // Angstrom sign
        [(char)0x00B5] = (char)0x03BC, // micro sign
        [(char)0x03C2] = (char)0x03C3, // final sigma
        [(char)0x03D0] = (char)0x03B2,
        [(char)0x03D1] = (char)0x03B8,
        [(char)0x03D5] = (char)0x03C6,
        [(char)0x03D6] = (char)0x03C0,
        [(char)0x03F0] = (char)0x03BA,
        [(char)0x03F1] = (char)0x03C1,
        [(char)0x03F5] = (char)0x03B5,
    };

    private static System.Collections.Generic.Dictionary<char, char[]> BuildFoldGroups()
    {
        var byKey = new System.Collections.Generic.Dictionary<char, System.Collections.Generic.List<char>>();
        for (int cp = 0; cp <= 0xFFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF)
            {
                continue;
            }

            char c = (char)cp;
            char key = SpecialFolds.TryGetValue(c, out char special) ? special : char.ToLowerInvariant(char.ToUpperInvariant(c));
            if (!byKey.TryGetValue(key, out System.Collections.Generic.List<char>? list))
            {
                byKey[key] = list = new System.Collections.Generic.List<char>();
            }

            list.Add(c);
        }

        var result = new System.Collections.Generic.Dictionary<char, char[]>();
        foreach (System.Collections.Generic.List<char> list in byKey.Values)
        {
            if (list.Count < 2)
            {
                continue;
            }

            char[] group = list.ToArray();
            foreach (char member in group)
            {
                result[member] = group;
            }
        }

        return result;
    }

    private static CodePointSet Surrogates()
    {
        var s = new CodePointSet();
        s.Add(0xD800, 0xDFFF);
        return s;
    }

    /// <summary>
    /// Writes a .NET pattern fragment that matches exactly one code point of this set, where a supplementary
    /// code point is a surrogate pair. The fragment is a single atom, so a quantifier can follow it.
    /// </summary>
    public string ToPattern()
    {
        if (IsEmpty)
        {
            return "(?!)";
        }

        var bmp = new StringBuilder();
        var supplementary = new List<string>();
        for (int i = 0; i < RangeCount; i++)
        {
            int lo = Low(i);
            int hi = High(i);
            if (lo <= 0xFFFF)
            {
                AppendRange(bmp, lo, Math.Min(hi, 0xFFFF));
            }

            if (hi >= 0x10000)
            {
                AddSupplementary(supplementary, Math.Max(lo, 0x10000), hi);
            }
        }

        if (supplementary.Count == 0)
        {
            return "[" + bmp + "]";
        }

        var sb = new StringBuilder("(?:");
        if (bmp.Length > 0)
        {
            sb.Append('[').Append(bmp).Append("]|");
        }

        sb.Append(string.Join("|", supplementary)).Append(')');
        return sb.ToString();
    }

    private static void AppendRange(StringBuilder sb, int lo, int hi)
    {
        sb.Append(Escape(lo));
        if (hi > lo)
        {
            sb.Append('-').Append(Escape(hi));
        }
    }

    private static string Escape(int unit) => "\\u" + unit.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);

    private static void AddSupplementary(List<string> parts, int lo, int hi)
    {
        int hl = HighSurrogate(lo), ll = LowSurrogate(lo);
        int hh = HighSurrogate(hi), lh = LowSurrogate(hi);
        if (hl == hh)
        {
            parts.Add(Escape(hl) + "[" + Escape(ll) + "-" + Escape(lh) + "]");
            return;
        }

        parts.Add(Escape(hl) + "[" + Escape(ll) + "-\\uDFFF]");
        if (hh - hl > 1)
        {
            parts.Add("[" + Escape(hl + 1) + "-" + Escape(hh - 1) + "][\\uDC00-\\uDFFF]");
        }

        parts.Add(Escape(hh) + "[\\uDC00-" + Escape(lh) + "]");
    }

    private static int HighSurrogate(int cp) => 0xD800 + ((cp - 0x10000) >> 10);

    private static int LowSurrogate(int cp) => 0xDC00 + ((cp - 0x10000) & 0x3FF);
}
