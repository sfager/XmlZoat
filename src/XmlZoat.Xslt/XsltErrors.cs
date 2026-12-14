using XmlZoat.Core.Errors;
using XmlZoat.Core.Names;

namespace XmlZoat.Xslt;

/// <summary>Raises the XSLT 2.0 error codes (XSLT 2.0 Appendix E).</summary>
internal static class XsltErrors
{
    /// <summary>An exception for <paramref name="code"/> such as <c>XTSE0010</c>; the category follows the code.</summary>
    public static XmlZoatException Error(string code, string message) =>
        ErrorCodes.CreateException(new XdmQName("err", NamespaceUris.Err, code), message);
}
