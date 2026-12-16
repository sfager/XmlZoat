using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// An extension instruction or later-version instruction with no <c>xsl:fallback</c>: instantiating it is the dynamic error
/// XTDE1450 (XSLT 2.0 §18.2.3, §3.9), so a stylesheet that never evaluates it still runs.
/// </summary>
internal sealed class UnsupportedInstructionExpression : Expression
{
    private readonly string _name;

    public UnsupportedInstructionExpression(string name) => _name = name;

    public override SequenceIterator Iterate(DynamicContext context) =>
        throw XsltErrors.Error("XTDE1450", "The instruction " + _name + " is not supported and has no xsl:fallback.");

    public override Item? EvaluateItem(DynamicContext context) =>
        throw XsltErrors.Error("XTDE1450", "The instruction " + _name + " is not supported and has no xsl:fallback.");
}
