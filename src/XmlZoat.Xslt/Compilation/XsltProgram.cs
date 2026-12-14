using System.Collections.Generic;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

/// <summary>A compiled named template (<c>xsl:template name</c>).</summary>
internal sealed class NamedTemplate
{
    public NamedTemplate(TemplateBody body, int precedence)
    {
        Body = body;
        Precedence = precedence;
    }

    public TemplateBody Body { get; }

    public int Precedence { get; }
}

/// <summary>The result of compiling a stylesheet: everything a transformation needs, immutable once built.</summary>
internal sealed class XsltProgram
{
    public ModeTable Modes { get; } = new();

    public Dictionary<string, NamedTemplate> NamedTemplates { get; } = new(System.StringComparer.Ordinal);

    public string? BaseUri { get; set; }
}
