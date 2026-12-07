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

    /// <summary>
    /// Finds the first substring of <paramref name="source"/> at or after <paramref name="startIndex"/> that this
    /// collation considers equal to <paramref name="value"/> (F&amp;O 1.0 §7.5). Returns its index, or -1, and the
    /// length of the matched substring, which can differ from <c>value.Length</c> under a linguistic collation.
    /// </summary>
    int IndexOf(string source, string value, int startIndex, out int matchLength);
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

    /// <inheritdoc />
    public int IndexOf(string source, string value, int startIndex, out int matchLength)
    {
        matchLength = value.Length;
        return source.IndexOf(value, startIndex, System.StringComparison.Ordinal);
    }

    private static char Fixup(char c) => c >= 0xE000 ? (char)(c - 0x800) : (char)(c + 0x2000);
}

/// <summary>
/// <c>http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive</c> (F&amp;O 3.0 §5.3.3, offered
/// for 2.0 as an extension): code point order after mapping the ASCII letters a-z to A-Z.
/// </summary>
internal sealed class HtmlAsciiCaseInsensitiveCollation : ICollation
{
    /// <summary>The collation URI.</summary>
    public const string CollationUri = "http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive";

    private HtmlAsciiCaseInsensitiveCollation()
    {
    }

    /// <summary>The single instance.</summary>
    public static HtmlAsciiCaseInsensitiveCollation Instance { get; } = new();

    /// <inheritdoc />
    public string Uri => CollationUri;

    /// <inheritdoc />
    public int Compare(string x, string y) => CodepointCollation.Instance.Compare(Fold(x), Fold(y));

    /// <inheritdoc />
    public bool AreEqual(string x, string y) => string.Equals(Fold(x), Fold(y), System.StringComparison.Ordinal);

    /// <inheritdoc />
    public int IndexOf(string source, string value, int startIndex, out int matchLength)
    {
        matchLength = value.Length;
        return Fold(source).IndexOf(Fold(value), startIndex, System.StringComparison.Ordinal);
    }

    private static string Fold(string s)
    {
        char[]? chars = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c >= 'a' && c <= 'z')
            {
                chars ??= s.ToCharArray();
                chars[i] = (char)(c - 32);
            }
        }

        return chars is null ? s : new string(chars);
    }
}

/// <summary>
/// A linguistic collation backed by the .NET culture comparison rules, for hosts that register one under their own
/// URI. Its substring search is an approximation: .NET Framework and .NET Standard cannot report the matched length,
/// so candidate lengths close to the search string's are tried.
/// </summary>
internal sealed class CultureCollation : ICollation
{
    private readonly System.Globalization.CompareInfo _compare;
    private readonly System.Globalization.CompareOptions _options;

    public CultureCollation(string uri, System.Globalization.CultureInfo culture, System.Globalization.CompareOptions options)
    {
        Uri = uri;
        _compare = culture.CompareInfo;
        _options = options;
    }

    /// <inheritdoc />
    public string Uri { get; }

    /// <inheritdoc />
    public int Compare(string x, string y) => _compare.Compare(x, y, _options);

    /// <inheritdoc />
    public bool AreEqual(string x, string y) => _compare.Compare(x, y, _options) == 0;

    /// <inheritdoc />
    public int IndexOf(string source, string value, int startIndex, out int matchLength)
    {
        matchLength = 0;
        if (value.Length == 0)
        {
            return startIndex <= source.Length ? startIndex : -1;
        }

        int first = _compare.IndexOf(source, value, startIndex, _options);
        if (first < 0)
        {
            return -1;
        }

        // Find how much of the source the match covers: the shortest substring that equals the value.
        int max = System.Math.Min(source.Length - first, value.Length + 4);
        for (int length = 1; length <= max; length++)
        {
            if (_compare.Compare(source, first, length, value, 0, value.Length, _options) == 0)
            {
                matchLength = length;
                return first;
            }
        }

        matchLength = value.Length;
        return first;
    }
}

/// <summary>Collations known by URI (F&amp;O 1.0 §7.3.1, XPath 2.0 §2.1.1 "statically known collations").</summary>
internal sealed class CollationRegistry
{
    private readonly System.Collections.Generic.Dictionary<string, ICollation> _byUri = new(System.StringComparer.Ordinal);

    /// <summary>The registry every context starts from: the codepoint and HTML ASCII case-insensitive collations.</summary>
    public static CollationRegistry Default { get; } = CreateDefault();

    /// <summary>Creates a registry containing the standard collations.</summary>
    public static CollationRegistry CreateDefault()
    {
        var r = new CollationRegistry();
        r.Register(CodepointCollation.Instance);
        r.Register(HtmlAsciiCaseInsensitiveCollation.Instance);
        return r;
    }

    /// <summary>Makes <paramref name="collation"/> available under its URI.</summary>
    public void Register(ICollation collation) => _byUri[collation.Uri] = collation;

    /// <summary>Finds the collation with this URI, or null if it is not known.</summary>
    public ICollation? Find(string uri) => _byUri.TryGetValue(uri, out ICollation? c) ? c : null;
}
