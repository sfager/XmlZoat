using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>XSLT 1.0 mode (design.md Section 10): the XPath 1.0 dialect and function set for a stylesheet of version below 2.0, and the <see cref="XsltVersionMode"/> override.</summary>
[TestFixture]
public class XsltVersionModeTests
{
    private static string Sheet(string version, string select) =>
        "<xsl:stylesheet version='" + version + "' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/>"
        + "<xsl:template match='/'><xsl:value-of select=\"" + select + "\"/></xsl:template></xsl:stylesheet>";

    private static string Run(string stylesheet, XsltVersionMode mode = XsltVersionMode.Auto) =>
        XsltExecutable.Compile(stylesheet, new XsltOptions { VersionMode = mode }).CreateTransformer().TransformToString(XdmDocument.Parse("<a><b>1</b><b>2</b></a>"));

    private static string CodeOfCompile(string stylesheet, XsltVersionMode mode = XsltVersionMode.Auto) =>
        Assert.Catch<XmlZoatException>(() => XsltExecutable.Compile(stylesheet, new XsltOptions { VersionMode = mode }))!.ErrorCode.LocalName;

    [Test]
    public void Auto_Version1_RejectsTheValueComparisonOperators() =>
        Assert.That(CodeOfCompile(Sheet("1.0", "1 eq 1")), Is.EqualTo("XPST0003"));

    [Test]
    public void Auto_Version2_AcceptsTheValueComparisonOperators() =>
        Assert.That(Run(Sheet("2.0", "1 eq 1")), Is.EqualTo("true"));

    [Test]
    public void Force20_Version1_RunsInBackwardsCompatibleMode() =>
        Assert.That(Run(Sheet("1.0", "1 eq 1"), XsltVersionMode.Force20), Is.EqualTo("true"));

    [Test]
    public void Force10_Version2_RejectsXPath20Syntax() =>
        Assert.That(CodeOfCompile(Sheet("2.0", "(1, 2)"), XsltVersionMode.Force10), Is.EqualTo("XPST0003"));

    [Test]
    public void Version1_NumbersAreDoubles() =>
        Assert.That(Run(Sheet("1.0", "1 div 3")), Is.EqualTo("0.3333333333333333"));

    [Test]
    public void Version1_NodeSetInBooleanContext() =>
        Assert.That(Run(Sheet("1.0", "boolean(/a/b[. = 2])")), Is.EqualTo("true"));

    [Test]
    public void Version1_CoreFunctionsOfXPath10Work() =>
        Assert.That(Run(Sheet("1.0", "concat(count(/a/b), '-', sum(/a/b), '-', string-length('abc'))")), Is.EqualTo("2-3-3"));

    [Test]
    public void Version1_AXPath20FunctionIsAnErrorOnlyWhenEvaluated()
    {
        const string Style = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template match='/'><xsl:if test='false()'><xsl:value-of select='upper-case(\"a\")'/></xsl:if>ok</xsl:template></xsl:stylesheet>";
        Assert.That(Run(Style), Does.Contain("ok"));
    }

    [Test]
    public void Version1_TheXsltFunctionsAreAvailable() =>
        Assert.That(Run(Sheet("1.0", "concat(function-available('key'), function-available('current'), function-available('format-number'), system-property('xsl:version'))")), Does.StartWith("truetruetrue"));

    [Test]
    public void Version1_UseWhenIsIgnored()
    {
        const string Style = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:template match='/' use-when='false()'>kept</xsl:template></xsl:stylesheet>";
        Assert.That(Run(Style), Is.EqualTo("kept"));
    }

    [Test]
    public void Version1_FormatNumberTakesANodeSetAsItsNumber() =>
        Assert.That(Run(Sheet("1.0", "format-number(/a/b[1], '0.00')")), Is.EqualTo("1.00"));

    private static string Style10(string body, string version = "1.0") =>
        "<xsl:stylesheet version='" + version + "' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='xml' omit-xml-declaration='yes'/>" + body + "</xsl:stylesheet>";

    [Test]
    public void Version1_Xslt20Instruction_IsRejected() =>
        Assert.That(CodeOfCompile(Style10("<xsl:template match='/'><xsl:sequence select='1'/></xsl:template>")), Is.EqualTo("XTSE0010"));

    [Test]
    public void Force20_Version1_AcceptsAnXslt20Instruction() =>
        Assert.That(Run(Style10("<xsl:template match='/'><xsl:sequence select='1'/></xsl:template>"), XsltVersionMode.Force20), Is.EqualTo("1"));

    [Test]
    public void Version1_Xslt20Declaration_IsRejected() =>
        Assert.That(CodeOfCompile(Style10("<xsl:character-map name='c'/><xsl:template match='/'/>")), Is.EqualTo("XTSE0010"));

    [Test]
    public void ForwardsCompatible_UnknownInstructionUsesItsFallback() =>
        Assert.That(Run(Style10("<xsl:template match='/'><xsl:for-each-group select='*' group-by='.'><xsl:fallback>fb</xsl:fallback></xsl:for-each-group></xsl:template>", "1.1")), Is.EqualTo("fb"));

    [Test]
    public void ForwardsCompatible_UnknownInstructionWithoutFallback_IsAnErrorWhenEvaluated() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Run(Style10("<xsl:template match='/'><xsl:for-each-group select='*' group-by='.'/></xsl:template>", "1.1")))!.ErrorCode.LocalName,
            Is.EqualTo("XTDE1450"));

    [Test]
    public void ForwardsCompatible_UnknownDeclarationIsIgnored() =>
        Assert.That(Run(Style10("<xsl:future/><xsl:template match='/'>ok</xsl:template>", "1.1")), Is.EqualTo("ok"));

    [Test]
    public void ResultTreeFragment_UsedAsANodeSet_IsAnError() =>
        Assert.That(
            CodeOfCompile(Style10("<xsl:template match='/'><xsl:variable name='f'><x/></xsl:variable><xsl:value-of select='count($f/x)'/></xsl:template>")),
            Is.EqualTo("XTTE0000"));

    [Test]
    public void ResultTreeFragment_ConvertedAndCopied_Works() =>
        Assert.That(
            Run(Style10("<xsl:template match='/'><xsl:variable name='f'><x>a</x></xsl:variable><xsl:value-of select='$f'/>|<xsl:copy-of select='$f'/></xsl:template>")),
            Is.EqualTo("a|<x>a</x>"));

    [Test]
    public void SelectBoundVariable_IsANodeSet() =>
        Assert.That(
            Run(Style10("<xsl:template match='/'><xsl:variable name='n' select='/a/b'/><xsl:value-of select='count($n/..)'/></xsl:template>")),
            Is.EqualTo("1"));

    [Test]
    public void Version1_AttributeAfterContent_IsIgnored() =>
        Assert.That(Run(Style10("<xsl:template match='/'><e>text<xsl:attribute name='a'>v</xsl:attribute></e></xsl:template>")), Is.EqualTo("<e>text</e>"));

    [Test]
    public void Version1_AttributeAfterContent_IsAnErrorWhenRecoveryIsOff()
    {
        const string Style = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template match='/'><e>text<xsl:attribute name='a'>v</xsl:attribute></e></xsl:template></xsl:stylesheet>";
        XsltExecutable executable = XsltExecutable.Compile(Style, new XsltOptions { RaiseRecoverableErrors = true });
        Assert.That(Assert.Catch<XmlZoatException>(() => executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>")))!.ErrorCode.LocalName, Is.EqualTo("XTDE0410"));
    }

    [Test]
    public void Force20_AttributeAfterContent_IsXTDE0410() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Run(Style10("<xsl:template match='/'><e>text<xsl:attribute name='a'>v</xsl:attribute></e></xsl:template>"), XsltVersionMode.Force20))!.ErrorCode.LocalName,
            Is.EqualTo("XTDE0410"));
}
