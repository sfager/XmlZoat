namespace XmlZoat.Schema.Validation;

/// <summary>
/// The XSD 1.0 lexical space of <c>xs:anyURI</c> (XSD 1.0 Part 2 §3.2.17.1): strings that are legal URI references (RFC 2396, amended by
/// RFC 2732) once the escaping of XLink 1.0 §5.4 has been applied. XSD 1.1 accepts every string, as does the Core caster, so only
/// XSD 1.0 validation calls this.
/// </summary>
/// <remarks>
/// The escaping turns every character a URI cannot hold, other than <c>#</c>, <c>%</c>, <c>[</c> and <c>]</c>, into <c>%HH</c>, so only
/// the characters that carry structure are looked at. Where square brackets may appear is not checked.
/// </remarks>
internal static class Xsd10AnyUri
{
    /// <summary>Whether <paramref name="value"/>, with whitespace already collapsed, is a legal URI reference after escaping.</summary>
    public static bool IsValid(string value)
    {
        int fragment = -1;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '%' && !(i + 2 < value.Length && IsHex(value[i + 1]) && IsHex(value[i + 2])))
            {
                return false;
            }

            if (c == '#')
            {
                if (fragment >= 0)
                {
                    return false;
                }

                fragment = i;
            }
        }

        // A colon before the first '/', '?' or '#' ends a scheme: a relative reference cannot have one in its first segment.
        int delimiter = value.IndexOfAny(SchemeEnd);
        if (delimiter < 0 || value[delimiter] != ':')
        {
            return true;
        }

        if (delimiter == 0 || !IsLetter(value[0]))
        {
            return false;
        }

        for (int i = 1; i < delimiter; i++)
        {
            char c = value[i];
            if (!IsLetter(c) && !(c >= '0' && c <= '9') && c != '+' && c != '-' && c != '.')
            {
                return false;
            }
        }

        // What follows the scheme cannot be empty.
        return delimiter + 1 < (fragment < 0 ? value.Length : fragment);
    }

    private static readonly char[] SchemeEnd = { ':', '/', '?', '#' };

    private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
}
