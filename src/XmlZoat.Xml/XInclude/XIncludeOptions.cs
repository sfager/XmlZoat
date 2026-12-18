using System;

namespace XmlZoat;

/// <summary>Settings for the XInclude 1.0 processor (design.md Section 6, "XInclude 1.0").</summary>
public sealed class XIncludeOptions
{
    /// <summary>The default options: nothing can be fetched, so every inclusion is a resource error.</summary>
    public static XIncludeOptions Default { get; } = new();

    /// <summary>Fetches every included resource. Null allows nothing (every fetch is a resource error), so a host opts in by supplying a resolver.</summary>
    public IResourceResolver? Resolver { get; init; }

    /// <summary>Adds an <c>xml:base</c> attribute to each included top-level element whose base URI differs from that of the <c>xi:include</c> element (XInclude 1.0 §4.5.5, base URI fixup). Default true.</summary>
    public bool FixupBaseUri { get; init; } = true;

    /// <summary>Adds an <c>xml:lang</c> attribute to each included top-level element whose language differs from that of the <c>xi:include</c> element (XInclude 1.0 §4.5.6, language fixup). Default true.</summary>
    public bool FixupLanguage { get; init; } = true;

    /// <summary>
    /// The deepest nesting of inclusions (an included document that itself includes another, and so on). A chain deeper than this
    /// is a fatal error, a backstop to the loop check for chains of distinct resources. Default 64.
    /// </summary>
    public int MaxInclusionDepth { get; init; } = 64;
}
