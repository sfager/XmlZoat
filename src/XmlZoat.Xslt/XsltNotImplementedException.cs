using System;

namespace XmlZoat.Xslt;

/// <summary>A valid stylesheet uses a feature that a later slice of Phase 5 builds. It is kept apart from the XSLT error codes so that an unfinished feature is never mistaken for a stylesheet error.</summary>
internal sealed class XsltNotImplementedException : NotSupportedException
{
    public XsltNotImplementedException(string feature)
        : base(feature + " is not implemented yet.")
    {
    }
}
