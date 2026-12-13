namespace XmlZoat.Expressions.Parsing;

/// <summary>
/// The language an expression is parsed as (design.md Section 2, "Language-level gating"). The 3.x levels
/// are added to this enum later; until then 3.0 syntax such as <c>||</c> and <c>!</c> is a syntax error.
/// </summary>
internal enum LanguageLevel
{
    /// <summary>XPath 1.0 grammar (a subset of the 2.0 grammar; evaluation rules differ).</summary>
    XPath10,

    /// <summary>XPath 2.0 (W3C Recommendation, second edition).</summary>
    XPath20,

    /// <summary>XPath 2.0 as used in XSLT 2.0 attributes. The expression grammar is XPath 2.0.</summary>
    Xslt20,

    /// <summary>XQuery 1.0 (W3C Recommendation, second edition): the XPath 2.0 grammar plus the XQuery expressions and prolog.</summary>
    XQuery10,
}

/// <summary>Options for one parse.</summary>
internal sealed class ParserOptions
{
    /// <summary>The language level. Defaults to XPath 2.0.</summary>
    public LanguageLevel Level { get; init; } = LanguageLevel.XPath20;

    /// <summary>The module URI recorded in error locations.</summary>
    public string? ModuleUri { get; init; }

    /// <summary>The most levels of syntactic nesting accepted, so hostile input cannot overflow the parser's stack.</summary>
    public int MaxNesting { get; init; } = 200;
}
