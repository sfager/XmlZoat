namespace XmlZoat.Xml.XInclude;

/// <summary>
/// The error names of XInclude. XInclude 1.0 defines fatal errors and resource errors but gives them no codes, so XmlZoat
/// names them in the XInclude namespace.
/// </summary>
internal static class XIncludeErrors
{
    private const string Namespace = "http://www.w3.org/2001/XInclude";

    /// <summary>XInclude 1.0 §4.1, "fatal error": a malformed <c>xi:include</c> or <c>xi:fallback</c>, an inclusion loop, or a result that is not well-formed.</summary>
    public static readonly XdmQName Fatal = new("xi", Namespace, "FatalError");

    /// <summary>XInclude 1.0 §4.1, "resource error" with no fallback to recover it. Treated as fatal.</summary>
    public static readonly XdmQName Resource = new("xi", Namespace, "ResourceError");

    /// <summary>The processor does not support the requested feature yet.</summary>
    public static readonly XdmQName NotSupported = new("xi", Namespace, "NotSupported");
}
