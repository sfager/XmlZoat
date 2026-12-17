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
}
