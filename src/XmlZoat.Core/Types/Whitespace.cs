using System.Text;
using XmlZoat.Core.Names;

namespace XmlZoat.Core.Types;

/// <summary>The value of the <c>whiteSpace</c> facet (XSD 1.1 Part 2 §4.3.6).</summary>
internal enum WhitespaceFacet : byte
{
    /// <summary>No normalisation.</summary>
    Preserve,

    /// <summary>Tab, line feed and carriage return become spaces.</summary>
    Replace,

    /// <summary>As <see cref="Replace"/>, then runs of spaces collapse to one and leading and trailing spaces are removed.</summary>
    Collapse,
}

/// <summary>Whitespace normalisation for the <c>whiteSpace</c> facet (XSD 1.1 Part 2 §4.3.6).</summary>
internal static class Whitespace
{
    /// <summary>Applies <paramref name="facet"/> to <paramref name="value"/>. Returns the same instance when nothing changes.</summary>
    public static string Normalize(string value, WhitespaceFacet facet) => facet switch
    {
        WhitespaceFacet.Replace => Replace(value),
        WhitespaceFacet.Collapse => Collapse(value),
        _ => value,
    };

    /// <summary>The <c>replace</c> normalisation.</summary>
    public static string Replace(string value)
    {
        int i = 0;
        while (i < value.Length && (value[i] == ' ' || !XmlChars.IsWhitespace(value[i])))
        {
            i++;
        }

        if (i == value.Length)
        {
            return value;
        }

        char[] chars = value.ToCharArray();
        for (; i < chars.Length; i++)
        {
            if (XmlChars.IsWhitespace(chars[i]))
            {
                chars[i] = ' ';
            }
        }

        return new string(chars);
    }

    /// <summary>The <c>collapse</c> normalisation.</summary>
    public static string Collapse(string value)
    {
        if (!NeedsCollapse(value))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length);
        bool pendingSpace = false;
        foreach (char c in value)
        {
            if (XmlChars.IsWhitespace(c))
            {
                pendingSpace = sb.Length > 0;
            }
            else
            {
                if (pendingSpace)
                {
                    sb.Append(' ');
                    pendingSpace = false;
                }

                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static bool NeedsCollapse(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        if (XmlChars.IsWhitespace(value[0]) || XmlChars.IsWhitespace(value[value.Length - 1]))
        {
            return true;
        }

        for (int i = 1; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\t' || c == '\n' || c == '\r' || (c == ' ' && value[i - 1] == ' '))
            {
                return true;
            }
        }

        return false;
    }
}
