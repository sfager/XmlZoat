namespace XmlZoat.Core.Types.Comparison;

/// <summary>A collation: string ordering and equality identified by a URI (F&amp;O 1.0 §7.3.1).</summary>
internal interface ICollation
{
    /// <summary>The collation URI.</summary>
    string Uri { get; }

    /// <summary>Returns a negative number, zero or a positive number as <paramref name="x"/> sorts before, with or after <paramref name="y"/>.</summary>
    int Compare(string x, string y);

    /// <summary>Whether the two strings are equal under this collation.</summary>
    bool AreEqual(string x, string y);
}

/// <summary>
/// The Unicode codepoint collation (F&amp;O 1.0 §7.3.2): strings compare by Unicode code point, not
/// by UTF-16 code unit, so a supplementary character sorts after U+E000-U+FFFF.
/// </summary>
internal sealed class CodepointCollation : ICollation
{
    /// <summary>The collation URI.</summary>
    public const string CollationUri = "http://www.w3.org/2005/xpath-functions/collation/codepoint";

    private CodepointCollation()
    {
    }

    /// <summary>The single instance.</summary>
    public static CodepointCollation Instance { get; } = new();

    /// <inheritdoc />
    public string Uri => CollationUri;

    /// <inheritdoc />
    public int Compare(string x, string y)
    {
        int length = x.Length < y.Length ? x.Length : y.Length;
        for (int i = 0; i < length; i++)
        {
            char a = x[i];
            char b = y[i];
            if (a != b)
            {
                // Standard fix-up from UTF-16 code unit order to code point order: surrogates
                // (D800-DFFF) move above E000-FFFF; nothing else changes order.
                if (a >= 0xD800 && b >= 0xD800)
                {
                    a = Fixup(a);
                    b = Fixup(b);
                }

                return a - b;
            }
        }

        return x.Length - y.Length;
    }

    /// <inheritdoc />
    public bool AreEqual(string x, string y) => string.Equals(x, y, System.StringComparison.Ordinal);

    private static char Fixup(char c) => c >= 0xE000 ? (char)(c - 0x800) : (char)(c + 0x2000);
}
