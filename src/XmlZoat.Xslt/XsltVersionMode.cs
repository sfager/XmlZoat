namespace XmlZoat.Xslt;

/// <summary>Which XSLT language a stylesheet runs as (design.md Section 10, "XSLT 1.0 mode").</summary>
public enum XsltVersionMode
{
    /// <summary>The <c>version</c> attribute of the stylesheet decides: below 2.0 is XSLT 1.0 mode, 2.0 and above is XSLT 2.0.</summary>
    Auto,

    /// <summary>Always XSLT 1.0 mode: the XPath 1.0 dialect and the XSLT 1.0 instruction set, with forwards-compatible processing for a higher <c>version</c>.</summary>
    Force10,

    /// <summary>Always XSLT 2.0; a stylesheet with <c>version="1.0"</c> runs in XSLT 2.0 backwards-compatible mode (XSLT 2.0 §3.8).</summary>
    Force20,
}
