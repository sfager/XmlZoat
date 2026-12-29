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

    /// <summary>The <c>xsl:strip-space</c> and <c>xsl:preserve-space</c> rules for source documents (XSLT 2.0 §4.3).</summary>
    public WhitespaceRules Whitespace { get; } = new();

    /// <summary>The attribute sets (XSLT 2.0 §10.2).</summary>
    public AttributeSetTable AttributeSets { get; } = new();

    /// <summary>The <c>xsl:key</c> declarations (XSLT 2.0 §16.3).</summary>
    public KeyTable Keys { get; } = new();

    /// <summary>The <c>xsl:decimal-format</c> declarations, resolved (XSLT 2.0 §16.4.1).</summary>
    public DecimalFormatTable DecimalFormats { get; } = new();

    /// <summary>The output definitions and character maps (XSLT 2.0 §20).</summary>
    public OutputTable Outputs { get; } = new();

    public Dictionary<string, NamedTemplate> NamedTemplates { get; } = new(System.StringComparer.Ordinal);

    public string? BaseUri { get; set; }

    /// <summary>True for an XSLT 1.0 stylesheet that recovers from misplaced attribute and namespace nodes.</summary>
    public bool RecoverMisplacedAttributes { get; set; }

    /// <summary><c>input-type-annotations="strip"</c> (XSLT 2.0 §3.6.2): the source tree loses its type annotations before the transformation starts.</summary>
    public bool StripInputAnnotations { get; set; }

    /// <summary>The global variables and parameters, in the order the compiler declared them; an expression reads them by index.</summary>
    public XmlZoat.Expressions.Runtime.Nodes.GlobalVariable[] Globals { get; set; } = System.Array.Empty<XmlZoat.Expressions.Runtime.Nodes.GlobalVariable>();

    /// <summary>The stylesheet parameters a caller may supply, by expanded name (Clark notation).</summary>
    public Dictionary<string, GlobalParameter> Parameters { get; } = new(System.StringComparer.Ordinal);
}

/// <summary>A global <c>xsl:param</c>: where its value lives and the type a supplied value must have.</summary>
internal sealed class GlobalParameter
{
    public GlobalParameter(int index, XmlZoat.Expressions.Types.SequenceType? type, bool required)
    {
        Index = index;
        Type = type;
        Required = required;
    }

    /// <summary>Whether the invocation must supply a value (XSLT 2.0 §9.5, XTDE0050).</summary>
    public bool Required { get; }

    public int Index { get; }

    public XmlZoat.Expressions.Types.SequenceType? Type { get; }
}
