namespace XmlZoat;

/// <summary>
/// A collation: string ordering and equality identified by a URI (F&amp;O 1.0 §7.3.1).
/// Implementations must be thread-safe and immutable, because compiled executables share them.
/// </summary>
public interface ICollation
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
