using System.Collections.Generic;

namespace XmlZoat.Xml.XInclude;

/// <summary>The state shared by the filters of one processing run: the options and the resources being included right now.</summary>
internal sealed class XIncludeContext
{
    public XIncludeContext(XIncludeOptions options) => Options = options;

    public XIncludeOptions Options { get; }

    /// <summary>The (resolved URI, pointer) keys of the inclusions in progress, outermost first (XInclude 1.0 §4.2.7, "inclusion loops").</summary>
    public List<string> Active { get; } = new();

    public static string KeyOf(string absoluteUri, string? pointer) => pointer is null ? absoluteUri : absoluteUri + "#" + pointer;
}
