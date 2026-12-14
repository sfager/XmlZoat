using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>The XSLT 2.0 foundation: modules, template rules, patterns, literal result elements and the basic instructions.</summary>
[TestFixture]
public class XsltFoundationTests
{
    private const string Xsl = "xmlns:xsl='http://www.w3.org/1999/XSL/Transform'";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Run(string stylesheet, string source, XsltOptions? options = null) =>
        XsltExecutable.Compile(stylesheet, options).CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string ErrorOf(string stylesheet, string source = "<a/>")
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(stylesheet, source), stylesheet);
        return ex!.ErrorCode.LocalName;
    }

    [Test]
    public void BuiltInRules_CopyTheText()
    {
        string result = Run($"<xsl:stylesheet version='2.0' {Xsl}/>", "<a>x<b>y</b>z</a>");
        Assert.That(result, Is.EqualTo("xyz"));
    }

    [Test]
    public void LiteralResultElement_WithAttributeValueTemplates()
    {
        string stylesheet = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:template match='/a'><out n='{{@n}}-{{{{}}}}'>hi</out></xsl:template></xsl:stylesheet>";
        Assert.That(Run(stylesheet, "<a n='5'/>"), Is.EqualTo("<out n=\"5-{}\">hi</out>"));
    }

    [Test]
    public void ApplyTemplates_UsesPriorityAndOrder()
    {
        string stylesheet = $@"<xsl:stylesheet version='2.0' {Xsl}>
            <xsl:template match='/'><r><xsl:apply-templates/></r></xsl:template>
            <xsl:template match='*'>[star]</xsl:template>
            <xsl:template match='b'>[b]</xsl:template>
            <xsl:template match='a/b' priority='-1'>[never]</xsl:template>
            <xsl:template match='c'>[c1]</xsl:template>
            <xsl:template match='c'>[c2]</xsl:template>
        </xsl:stylesheet>";
        Assert.That(Run(stylesheet, "<a><b/></a>"), Is.EqualTo("<r>[star]</r>"));
        Assert.That(Run(stylesheet.Replace("match='*'>[star]", "match='a'><xsl:apply-templates/>"), "<a><b/><c/><d/></a>"), Is.EqualTo("<r>[b][c2]</r>"));
    }

    [Test]
    public void ValueOf_JoinsWithTheSeparator()
    {
        string stylesheet = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:template match='/'><xsl:value-of select='1 to 3'/>|<xsl:value-of select='1 to 3' separator=','/></xsl:template></xsl:stylesheet>";
        Assert.That(Run(stylesheet, "<a/>"), Is.EqualTo("1 2 3|1,2,3"));
    }

    [Test]
    public void Modes_AreSeparate()
    {
        string stylesheet = $@"<xsl:stylesheet version='2.0' {Xsl}>
            <xsl:template match='/'><xsl:apply-templates select='a' mode='m'/>,<xsl:apply-templates select='a'/></xsl:template>
            <xsl:template match='a' mode='#all'>ALL</xsl:template>
            <xsl:template match='a' mode='m'>M</xsl:template>
            <xsl:template match='a'>D</xsl:template>
        </xsl:stylesheet>";
        Assert.That(Run(stylesheet, "<a/>"), Is.EqualTo("M,D"));
    }

    [Test]
    public void SimplifiedStylesheet_IsATemplateForTheRoot()
    {
        string stylesheet = $"<out xsl:version='2.0' {Xsl}>[<xsl:value-of select='name(/*)'/>]</out>";
        Assert.That(Run(stylesheet, "<doc/>"), Is.EqualTo("<out>[doc]</out>"));
    }

    [Test]
    public void WhitespaceInTheStylesheet_IsStrippedExceptInText()
    {
        string stylesheet = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:template match='/'><out>  <xsl:text> </xsl:text>  <i/></out></xsl:template></xsl:stylesheet>";
        Assert.That(Run(stylesheet, "<a/>"), Is.EqualTo("<out> <i/></out>"));
    }

    [Test]
    public void NamedTemplate_StartsTheTransformation()
    {
        var executable = XsltExecutable.Compile($"<xsl:stylesheet version='2.0' {Xsl}><xsl:template name='go'><hello/></xsl:template></xsl:stylesheet>");
        string result = executable.CreateTransformer().WithInitialTemplate(new XdmQName(string.Empty, "go")).TransformToString(null, NoDeclaration);
        Assert.That(result, Is.EqualTo("<hello/>"));
    }

    [Test]
    public void ImportPrecedence_PrefersTheImportingModule()
    {
        var modules = new Dictionary<string, string>
        {
            ["file:///base/imported.xsl"] = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:template match='a' priority='5'>imported</xsl:template></xsl:stylesheet>",
            ["file:///base/included.xsl"] = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:template match='b'>included</xsl:template></xsl:stylesheet>",
        };
        string stylesheet = $@"<xsl:stylesheet version='2.0' {Xsl}>
            <xsl:import href='imported.xsl'/><xsl:include href='included.xsl'/>
            <xsl:template match='/'><xsl:apply-templates select='*/*'/></xsl:template>
            <xsl:template match='a'>main</xsl:template>
        </xsl:stylesheet>";
        var options = new XsltOptions { BaseUri = "file:///base/main.xsl", Resolver = new Modules(modules) };
        Assert.That(Run(stylesheet, "<r><a/><b/></r>", options), Is.EqualTo("mainincluded"));
    }

    [Test]
    public void IncludeCycle_IsXTSE0180()
    {
        var modules = new Dictionary<string, string> { ["file:///base/self.xsl"] = $"<xsl:stylesheet version='2.0' {Xsl}><xsl:include href='self.xsl'/></xsl:stylesheet>" };
        var options = new XsltOptions { Resolver = new Modules(modules) };
        var ex = Assert.Throws<XmlZoatStaticException>(() => XsltExecutable.Load("file:///base/self.xsl", options));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XTSE0180"));
    }

    [TestCase("<xsl:stylesheet xmlns:xsl='http://www.w3.org/1999/XSL/Transform'/>", "XTSE0010")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>text</xsl:stylesheet>", "XTSE0120")]
    [TestCase("<out/>", "XTSE0150")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template/></xsl:stylesheet>", "XTSE0500")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template match='1+2'/></xsl:stylesheet>", "XTSE0340")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template match='/'><a b='{'/></xsl:template></xsl:stylesheet>", "XTSE0350")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template match='/'><a b='}'/></xsl:template></xsl:stylesheet>", "XTSE0370")]
    [TestCase("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:template name='t'/><xsl:template name='t'/></xsl:stylesheet>", "XTSE0660")]
    public void StaticErrors(string stylesheet, string code) => Assert.That(ErrorOf(stylesheet), Is.EqualTo(code));

    private sealed class Modules : IResourceResolver
    {
        private readonly Dictionary<string, string> _modules;

        public Modules(Dictionary<string, string> modules) => _modules = modules;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _modules.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }
}
