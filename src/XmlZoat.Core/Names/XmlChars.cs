namespace XmlZoat.Core.Names;

/// <summary>
/// Character classes from XML 1.0 (Fifth Edition) §2.3, which XML 1.1 shares. XSD 1.0 and 1.1 take
/// <c>Name</c>, <c>NCName</c> and <c>Nmtoken</c> from the XML version in use; XmlZoat applies the
/// Fifth Edition rules for both (recorded in docs/conformance.md).
/// </summary>
internal static class XmlChars
{
    /// <summary>XML 1.0 §2.3 <c>NameStartChar</c>, for a code point.</summary>
    public static bool IsNameStartChar(int c) =>
        c < 0x80
            ? (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || c == ':'
            : (c >= 0xC0 && c <= 0xD6) || (c >= 0xD8 && c <= 0xF6) || (c >= 0xF8 && c <= 0x2FF) ||
              (c >= 0x370 && c <= 0x37D) || (c >= 0x37F && c <= 0x1FFF) || (c >= 0x200C && c <= 0x200D) ||
              (c >= 0x2070 && c <= 0x218F) || (c >= 0x2C00 && c <= 0x2FEF) || (c >= 0x3001 && c <= 0xD7FF) ||
              (c >= 0xF900 && c <= 0xFDCF) || (c >= 0xFDF0 && c <= 0xFFFD) || (c >= 0x10000 && c <= 0xEFFFF);

    /// <summary>XML 1.0 §2.3 <c>NameChar</c>, for a code point.</summary>
    public static bool IsNameChar(int c) =>
        IsNameStartChar(c) ||
        (c < 0x80
            ? (c >= '0' && c <= '9') || c == '-' || c == '.'
            : c == 0xB7 || (c >= 0x300 && c <= 0x36F) || (c >= 0x203F && c <= 0x2040));

    /// <summary>XML 1.0 §2.3 <c>Name</c>.</summary>
    public static bool IsName(string s) => IsNameLike(s, allowColon: true, requireStartChar: true);

    /// <summary>Namespaces in XML 1.0 §3 <c>NCName</c>.</summary>
    public static bool IsNCName(string s) => IsNameLike(s, allowColon: false, requireStartChar: true);

    /// <summary>XML 1.0 §2.3 <c>Nmtoken</c>.</summary>
    public static bool IsNmtoken(string s) => IsNameLike(s, allowColon: true, requireStartChar: false);

    /// <summary>
    /// Namespaces in XML 1.0 §4 <c>QName</c>: an NCName, or two NCNames separated by one colon.
    /// Returns the colon index (or -1) through <paramref name="colon"/>.
    /// </summary>
    public static bool IsQName(string s, out int colon)
    {
        colon = s.IndexOf(':');
        if (colon < 0)
        {
            return IsNCName(s);
        }

        return colon > 0 &&
               IsNCName(s.Substring(0, colon)) &&
               IsNCName(s.Substring(colon + 1));
    }

    /// <summary>XML whitespace: space, tab, carriage return or line feed (XML 1.0 §2.3 <c>S</c>).</summary>
    public static bool IsWhitespace(char c) => c == ' ' || c == '\t' || c == '\n' || c == '\r';

    private static bool IsNameLike(string s, bool allowColon, bool requireStartChar)
    {
        if (string.IsNullOrEmpty(s))
        {
            return false;
        }

        for (int i = 0; i < s.Length; i++)
        {
            int c = s[i];
            if (char.IsHighSurrogate(s[i]))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                {
                    return false;
                }

                c = char.ConvertToUtf32(s[i], s[i + 1]);
            }
            else if (char.IsLowSurrogate(s[i]))
            {
                return false;
            }

            if (c == ':' && !allowColon)
            {
                return false;
            }

            bool ok = i == 0 && requireStartChar ? IsNameStartChar(c) : IsNameChar(c);
            if (!ok)
            {
                return false;
            }

            if (c > 0xFFFF)
            {
                i++;
            }
        }

        return true;
    }
}
