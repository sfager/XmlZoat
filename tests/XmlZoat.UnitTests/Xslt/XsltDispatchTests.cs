using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>Modes, tunnel parameters, <c>xsl:next-match</c>, <c>xsl:apply-imports</c>, whitespace stripping and attribute sets (XSLT 2.0 §3.4, §6, §10).</summary>
[TestFixture]
public class XsltDispatchTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string RunSheet(string declarations, string source = "<a/>") =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string ErrorOf(string declarations, string source = "<a/>") =>
        Assert.Catch<XmlZoatException>(() => RunSheet(declarations, source), declarations)!.ErrorCode.LocalName;

    private sealed class InMemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, string> _documents;

        public InMemoryResolver(Dictionary<string, string> documents) => _documents = documents;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _documents.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }

    private static string RunWithImport(string imported, string main, string source = "<a/>") =>
        XsltExecutable.Compile(
                Head + "<xsl:import href='urn:x/imported.xsl'/>" + main + "</xsl:stylesheet>",
                new XsltOptions { BaseUri = "urn:x/main.xsl", Resolver = new InMemoryResolver(new Dictionary<string, string> { ["urn:x/imported.xsl"] = Head + imported + "</xsl:stylesheet>" }) })
            .CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    // ---- Modes ----

    [Test]
    public void CurrentMode_IsKeptByCallTemplateAndNestedApplyTemplates() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a' mode='m'/></xsl:template>" +
                "<xsl:template match='a' mode='m'><xsl:call-template name='t'/></xsl:template>" +
                "<xsl:template name='t'><xsl:apply-templates select='b' mode='#current'/></xsl:template>" +
                "<xsl:template match='b' mode='m'>in-m</xsl:template><xsl:template match='b'>in-default</xsl:template>",
                "<a><b/></a>"),
            Is.EqualTo("in-m"));

    [Test]
    public void CurrentMode_OutsideAnyRule_IsTheDefaultMode() =>
        Assert.That(
            RunSheet("<xsl:template match='/'><xsl:apply-templates select='a' mode='#current'/></xsl:template><xsl:template match='a'>x</xsl:template>"),
            Is.EqualTo("x"));

    [Test]
    public void ModeAll_AppliesInEveryMode() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a' mode='p'/><xsl:apply-templates select='a'/></xsl:template>" +
                "<xsl:template match='a' mode='#all'>all</xsl:template>"),
            Is.EqualTo("allall"));

    // ---- Tunnel parameters ----

    [Test]
    public void TunnelParameter_ReachesADeeperTemplateThroughTheOnesBetween() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a'><xsl:with-param name='p' select='7' tunnel='yes'/></xsl:apply-templates></xsl:template>" +
                "<xsl:template match='a'><xsl:apply-templates select='b'/></xsl:template>" +
                "<xsl:template match='b'><xsl:param name='p' tunnel='yes'/><xsl:value-of select='$p'/></xsl:template>",
                "<a><b/></a>"),
            Is.EqualTo("7"));

    [Test]
    public void TunnelParameter_IsNotVisibleAsAnOrdinaryOne() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a'><xsl:with-param name='p' select='7' tunnel='yes'/></xsl:apply-templates></xsl:template>" +
                "<xsl:template match='a'><xsl:param name='p' select='0'/><xsl:value-of select='$p'/></xsl:template>"),
            Is.EqualTo("0"));

    [Test]
    public void OrdinaryParameters_PassThroughTheBuiltInRule() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a'><xsl:with-param name='p' select='5'/></xsl:apply-templates></xsl:template>" +
                "<xsl:template match='b'><xsl:param name='p'/><xsl:value-of select='$p'/></xsl:template>",
                "<a><b/></a>"),
            Is.EqualTo("5"));

    [Test]
    public void TunnelParameter_Missing_UsesTheDefaultOrRaisesXTDE0700()
    {
        Assert.That(RunSheet("<xsl:template match='/'><xsl:param name='p' select='9' tunnel='yes'/><xsl:value-of select='$p'/></xsl:template>"), Is.EqualTo("9"));
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:param name='p' required='yes' tunnel='yes'/></xsl:template>"), Is.EqualTo("XTDE0700"));
    }

    // ---- next-match and apply-imports ----

    [Test]
    public void NextMatch_AppliesTheNextBestRule() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='a' priority='2'>1<xsl:next-match/></xsl:template>" +
                "<xsl:template match='*' priority='1'>2<xsl:next-match/></xsl:template>" +
                "<xsl:template match='node()' priority='0'>3</xsl:template>" +
                "<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template>"),
            Is.EqualTo("123"));

    [Test]
    public void NextMatch_WithNoFurtherRule_UsesTheBuiltInRule() =>
        Assert.That(
            RunSheet("<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template><xsl:template match='a'>[<xsl:next-match/>]</xsl:template>", "<a>text</a>"),
            Is.EqualTo("[text]"));

    [Test]
    public void NextMatch_PassesParameters() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template>" +
                "<xsl:template match='a' priority='2'><xsl:next-match><xsl:with-param name='p' select='4'/></xsl:next-match></xsl:template>" +
                "<xsl:template match='a'><xsl:param name='p'/><xsl:value-of select='$p'/></xsl:template>"),
            Is.EqualTo("4"));

    [Test]
    public void NextMatch_ThroughAUnionPattern_DoesNotReuseTheSameTemplate() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template>" +
                "<xsl:template match='a|*' priority='5'>x<xsl:next-match/></xsl:template><xsl:template match='node()'>y</xsl:template>"),
            Is.EqualTo("xy"));

    [Test]
    public void NextMatch_WithoutACurrentRule_IsXTDE0560()
    {
        XsltTransformer transformer = XsltExecutable.Compile(Head + "<xsl:template name='main'><xsl:next-match/></xsl:template></xsl:stylesheet>").CreateTransformer().WithInitialTemplate(new XdmQName(string.Empty, "main"));
        Assert.That(Assert.Catch<XmlZoatException>(() => transformer.TransformToString(null))!.ErrorCode.LocalName, Is.EqualTo("XTDE0560"));
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template><xsl:template match='a'><xsl:for-each select='.'><xsl:next-match/></xsl:for-each></xsl:template>"), Is.EqualTo("XTDE0560"));
    }

    [Test]
    public void ApplyImports_UsesOnlyTheImportedModules() =>
        Assert.That(
            RunWithImport(
                "<xsl:template match='a'>imported</xsl:template>",
                "<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template><xsl:template match='a'>main+<xsl:apply-imports/></xsl:template>"),
            Is.EqualTo("main+imported"));

    [Test]
    public void ApplyImports_WithNothingImported_UsesTheBuiltInRule() =>
        Assert.That(
            RunSheet("<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template><xsl:template match='a'>(<xsl:apply-imports/>)</xsl:template>", "<a>t</a>"),
            Is.EqualTo("(t)"));

    // ---- Whitespace ----

    [Test]
    public void StripSpace_RemovesWhitespaceOnlyTextOfTheNamedElements() =>
        Assert.That(
            RunSheet("<xsl:strip-space elements='a'/><xsl:template match='/'><xsl:value-of select='count(a/node())'/></xsl:template>", "<a> <b/> <b/> </a>"),
            Is.EqualTo("2"));

    [Test]
    public void PreserveSpace_BeatsAWildcardStripSpace() =>
        Assert.That(
            RunSheet("<xsl:strip-space elements='*'/><xsl:preserve-space elements='b'/><xsl:template match='/'><xsl:value-of select='count(//text())'/></xsl:template>", "<a> <b> </b> </a>"),
            Is.EqualTo("1"));

    [Test]
    public void StripSpace_NamespaceWildcards() =>
        Assert.That(
            RunSheet(
                "<xsl:strip-space elements='*:x p:*' xmlns:p='urn:p'/><xsl:template match='/'><xsl:value-of select='count(//text())'/></xsl:template>",
                "<a xmlns:p='urn:p'><x> </x><p:y> </p:y><z> </z></a>"),
            Is.EqualTo("1"));

    [Test]
    public void StripSpace_RespectsTheNearestXmlSpace() =>
        Assert.That(
            RunSheet("<xsl:strip-space elements='*'/><xsl:template match='/'><xsl:value-of select='count(//text())'/></xsl:template>", "<a xml:space='preserve'><b> </b><c xml:space='default'> </c></a>"),
            Is.EqualTo("1"));

    [Test]
    public void StripSpace_LeavesNonWhitespaceText() =>
        Assert.That(
            RunSheet("<xsl:strip-space elements='*'/><xsl:template match='/'><xsl:value-of select='string(a)'/></xsl:template>", "<a> x </a>"),
            Is.EqualTo(" x "));

    // ---- Attribute sets ----

    [Test]
    public void AttributeSet_AddsItsAttributesToAnElement() =>
        Assert.That(
            RunSheet(
                "<xsl:attribute-set name='s'><xsl:attribute name='x'>1</xsl:attribute><xsl:attribute name='y'>2</xsl:attribute></xsl:attribute-set>" +
                "<xsl:template match='/'><e xsl:use-attribute-sets='s'/><xsl:element name='f' use-attribute-sets='s'/></xsl:template>"),
            Is.EqualTo("<e x=\"1\" y=\"2\"/><f x=\"1\" y=\"2\"/>"));

    [Test]
    public void AttributeSet_ExplicitAttributesOverrideTheSet() =>
        Assert.That(
            RunSheet(
                "<xsl:attribute-set name='s'><xsl:attribute name='x'>set</xsl:attribute></xsl:attribute-set>" +
                "<xsl:template match='/'><e xsl:use-attribute-sets='s' x='literal'/></xsl:template>"),
            Is.EqualTo("<e x=\"literal\"/>"));

    [Test]
    public void AttributeSet_UsesOtherSetsFirst() =>
        Assert.That(
            RunSheet(
                "<xsl:attribute-set name='a' use-attribute-sets='b'><xsl:attribute name='x'>a</xsl:attribute></xsl:attribute-set>" +
                "<xsl:attribute-set name='b'><xsl:attribute name='x'>b</xsl:attribute><xsl:attribute name='y'>b</xsl:attribute></xsl:attribute-set>" +
                "<xsl:template match='/'><e xsl:use-attribute-sets='a'/></xsl:template>"),
            Is.EqualTo("<e x=\"a\" y=\"b\"/>"));

    [Test]
    public void AttributeSet_DeclarationsWithTheSameNameAreMerged() =>
        Assert.That(
            RunSheet(
                "<xsl:attribute-set name='s'><xsl:attribute name='x'>1</xsl:attribute></xsl:attribute-set>" +
                "<xsl:attribute-set name='s'><xsl:attribute name='y'>2</xsl:attribute></xsl:attribute-set>" +
                "<xsl:template match='/'><e xsl:use-attribute-sets='s'/></xsl:template>"),
            Is.EqualTo("<e x=\"1\" y=\"2\"/>"));

    [Test]
    public void AttributeSet_IsEvaluatedWithTheFocusOfTheUser() =>
        Assert.That(
            RunSheet(
                "<xsl:attribute-set name='s'><xsl:attribute name='n' select='name()'/></xsl:attribute-set>" +
                "<xsl:template match='/'><xsl:for-each select='a/*'><xsl:copy use-attribute-sets='s'/></xsl:for-each></xsl:template>",
                "<a><b/><c/></a>"),
            Is.EqualTo("<b n=\"b\"/><c n=\"c\"/>"));

    [Test]
    public void AttributeSet_Unknown_IsXTSE0710AndCircular_IsXTSE0720()
    {
        Assert.That(ErrorOf("<xsl:template match='/'><e xsl:use-attribute-sets='nope'/></xsl:template>"), Is.EqualTo("XTSE0710"));
        Assert.That(
            ErrorOf(
                "<xsl:attribute-set name='a' use-attribute-sets='b'/><xsl:attribute-set name='b' use-attribute-sets='a'/><xsl:template match='/'/>"),
            Is.EqualTo("XTSE0720"));
    }

    // ---- Priorities ----

    [Test]
    public void SlashPattern_HasPriorityMinusHalf() =>
        Assert.That(
            RunSheet("<xsl:template match='/'>low</xsl:template><xsl:template match='/' priority='-0.4'>high</xsl:template>"),
            Is.EqualTo("high"));
}
