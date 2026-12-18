using System.Collections.Generic;

namespace XmlZoat.Xml.XInclude;

/// <summary>The state shared by the filters of one processing run: the options and the resources being included right now.</summary>
internal sealed class XIncludeContext
{
    public XIncludeContext(XIncludeOptions options, IXPointerXPath? xpath)
    {
        Options = options;
        XPath = xpath;
    }

    /// <summary>Evaluates <c>xpointer()</c> parts, or null if the host supplies no XPath engine (the scheme is then not understood and its part is skipped).</summary>
    public IXPointerXPath? XPath { get; }

    public XIncludeOptions Options { get; }

    /// <summary>The (resolved URI, pointer) keys of the inclusions in progress, outermost first (XInclude 1.0 §4.2.7, "inclusion loops").</summary>
    public List<string> Active { get; } = new();

    public static string KeyOf(string absoluteUri, string? pointer) => pointer is null ? absoluteUri : absoluteUri + "#" + pointer;
}
