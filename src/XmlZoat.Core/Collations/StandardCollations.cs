using System.Globalization;
using XmlZoat.Core.Types.Comparison;

namespace XmlZoat;

/// <summary>The collations XmlZoat provides, and a factory for linguistic collations.</summary>
public static class StandardCollations
{
    /// <summary>The Unicode codepoint collation, <c>http://www.w3.org/2005/xpath-functions/collation/codepoint</c> (F&amp;O 1.0 §7.3.2). It is the default collation.</summary>
    public static ICollation Codepoint => CodepointCollation.Instance;

    /// <summary>The HTML ASCII case-insensitive collation, <c>http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive</c> (F&amp;O 3.0 §5.3.3, offered for 2.0 as an extension).</summary>
    public static ICollation HtmlAsciiCaseInsensitive => HtmlAsciiCaseInsensitiveCollation.Instance;

    /// <summary>
    /// Creates a linguistic collation from a .NET culture, to register under <paramref name="uri"/>. Ordering follows
    /// the platform: ICU on <c>net8.0</c> (unless NLS or invariant globalization is configured), NLS on .NET Framework.
    /// Substring search (<c>contains</c>, <c>substring-before</c> and the like) is an approximation of the matched length.
    /// </summary>
    /// <param name="uri">The URI the collation is known by.</param>
    /// <param name="culture">The culture whose comparison rules apply.</param>
    /// <param name="options">The comparison options, such as <see cref="CompareOptions.IgnoreCase"/>.</param>
    public static ICollation ForCulture(string uri, CultureInfo culture, CompareOptions options = CompareOptions.None) =>
        new CultureCollation(
            uri ?? throw new System.ArgumentNullException(nameof(uri)),
            culture ?? throw new System.ArgumentNullException(nameof(culture)),
            options);
}
