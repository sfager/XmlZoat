using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>
/// The static and dynamic checks of XSLT 2.0 that close out Phase 5: empty elements (§3.5), decimal attributes, patterns (§5.5.2),
/// stylesheet parameters (§9.5), namespace nodes (§11.7, §5.7.1) and the invocation errors of §2.3.
/// </summary>
[TestFixture]
public class XsltStaticChecksTests
{
    private const string Xsl = "http://www.w3.org/1999/XSL/Transform";

    private static string Sheet(string attributes, string body) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='" + Xsl + "' " + attributes + ">" + body + "</xsl:stylesheet>";

    private static string CodeOfCompile(string stylesheet) =>
        Assert.Catch<XmlZoatException>(() => XsltExecutable.Compile(stylesheet))!.ErrorCode.LocalName;

    private static string Run(string stylesheet, string source = "<a/>", string? baseUri = null) =>
        XsltExecutable.Compile(stylesheet).CreateTransformer().TransformToString(XdmDocument.Parse(source, baseUri));

    private static string CodeOfRun(string stylesheet, string source = "<a/>") =>
        Assert.Catch<XmlZoatException>(() => Run(stylesheet, source))!.ErrorCode.LocalName;

    [Test]
    public void Include_WithContent_IsXTSE0260() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:include href='x.xsl'>text</xsl:include>")), Is.EqualTo("XTSE0260"));

    [Test]
    public void CopyOf_WithContent_IsXTSE0260() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='/'><xsl:copy-of select='.'><e/></xsl:copy-of></xsl:template>")), Is.EqualTo("XTSE0260"));

    [Test]
    public void Version_WithAnExponent_IsXTSE0110() =>
        Assert.That(CodeOfCompile("<xsl:stylesheet version='2.0e3' xmlns:xsl='" + Xsl + "'/>"), Is.EqualTo("XTSE0110"));

    [Test]
    public void Priority_WithAnExponent_IsXTSE0530() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='a' priority='2.0e2'/>")), Is.EqualTo("XTSE0530"));

    [Test]
    public void Mode_WithARepeatedToken_IsXTSE0550() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='a' mode='x y x'/>")), Is.EqualTo("XTSE0550"));

    [Test]
    public void ExcludeResultPrefixes_DefaultWithoutDefaultNamespace_IsXTSE0809() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='/'><out xsl:exclude-result-prefixes='#default'/></xsl:template>")), Is.EqualTo("XTSE0809"));

    [Test]
    public void LiteralResultElement_WithTypeAndValidation_IsXTSE1505() =>
        Assert.That(CodeOfCompile(Sheet("xmlns:xs='http://www.w3.org/2001/XMLSchema'", "<xsl:template match='/'><e xsl:type='xs:string' xsl:validation='strict'/></xsl:template>")), Is.EqualTo("XTSE1505"));

    [Test]
    public void Sequence_WithoutSelect_IsXTSE0010() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='/'><xsl:sequence/></xsl:template>")), Is.EqualTo("XTSE0010"));

    [Test]
    public void ApplyImports_WithFallback_IsXTSE0010() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:template match='/'><xsl:apply-imports><xsl:fallback/></xsl:apply-imports></xsl:template>")), Is.EqualTo("XTSE0010"));

    [Test]
    public void DefaultCollation_Unrecognised_IsXTSE0125() =>
        Assert.That(CodeOfCompile(Sheet("default-collation='mailto:nobody@example.com'", "<xsl:template match='/'/>")), Is.EqualTo("XTSE0125"));

    [Test]
    public void Pattern_StartingWithAVariable_IsXTSE0340() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:variable name='x' select='1'/><xsl:template match='$x//a'/>")), Is.EqualTo("XTSE0340"));

    [Test]
    public void Pattern_KeyWithAnExpressionArgument_IsXTSE0340() =>
        Assert.That(CodeOfCompile(Sheet(string.Empty, "<xsl:key name='k' match='*' use='1'/><xsl:template match=\"key('k', 40 + 2)\"/>")), Is.EqualTo("XTSE0340"));

    [Test]
    public void Pattern_DocumentNodeKindTest_MatchesTheDocumentNode() =>
        Assert.That(Run(Sheet(string.Empty, "<xsl:output method='text'/><xsl:template match='document-node()'>doc</xsl:template>")), Is.EqualTo("doc"));

    [Test]
    public void Pattern_ExplicitChildDocumentNode_NeverMatches() =>
        Assert.That(Run(Sheet(string.Empty, "<xsl:output method='text'/><xsl:template match='child::document-node()'>doc</xsl:template><xsl:template match='/'>root</xsl:template>")), Is.EqualTo("root"));

    [Test]
    public void RequiredGlobalParameter_NotSupplied_IsXTDE0050EvenWhenUnused() =>
        Assert.That(CodeOfRun(Sheet(string.Empty, "<xsl:param name='p' required='yes'/><xsl:template match='/'>x</xsl:template>")), Is.EqualTo("XTDE0050"));

    [Test]
    public void InitialMode_ThatNothingNames_IsXTDE0045()
    {
        XsltTransformer transformer = XsltExecutable.Compile(Sheet(string.Empty, "<xsl:template match='/' mode='#all'/>")).CreateTransformer()
            .WithInitialMode(new XdmQName(string.Empty, "nowhere"));
        Assert.That(Assert.Catch<XmlZoatException>(() => transformer.TransformToString(XdmDocument.Parse("<a/>")))!.ErrorCode.LocalName, Is.EqualTo("XTDE0045"));
    }

    [Test]
    public void TemplateParam_WithAnExplicitDefaultOfTheWrongType_IsXTTE0600() =>
        Assert.That(
            CodeOfRun(Sheet("xmlns:xs='http://www.w3.org/2001/XMLSchema'", "<xsl:template match='/'><xsl:param name='p' as='xs:integer' select=\"'text'\"/><xsl:value-of select='$p'/></xsl:template>")),
            Is.EqualTo("XTTE0600"));

    [Test]
    public void CopyOf_NamespaceNodes_AreAddedToTheElement() =>
        Assert.That(
            Run(
                Sheet(string.Empty, "<xsl:template match='/'><out><xsl:copy-of select='/q/namespace::*[not(name() = \"xml\")]'/></out></xsl:template>"),
                "<q xmlns:a='urn:a' xmlns:b='urn:b'/>"),
            Does.Contain("xmlns:a=\"urn:a\"").And.Contain("xmlns:b=\"urn:b\""));

    [Test]
    public void ForEach_CopyOfANamespaceNode_AddsItToTheElement() =>
        Assert.That(
            Run(
                Sheet(string.Empty, "<xsl:template match='/'><out><xsl:for-each select='/q/namespace::*[name() = \"a\"]'><xsl:copy/></xsl:for-each></out></xsl:template>"),
                "<q xmlns:a='urn:a'/>"),
            Does.Contain("xmlns:a=\"urn:a\""));

    [Test]
    public void Namespace_AfterOtherContent_IsXTDE0410() =>
        Assert.That(
            CodeOfRun(Sheet(string.Empty, "<xsl:template match='/'><out>text<xsl:namespace name='p'>urn:p</xsl:namespace></out></xsl:template>")),
            Is.EqualTo("XTDE0410"));

    [Test]
    public void Namespace_XmlPrefixWithAnotherUri_IsXTDE0925() =>
        Assert.That(
            CodeOfRun(Sheet(string.Empty, "<xsl:template match='/'><out><xsl:namespace name='xml'>urn:other</xsl:namespace></out></xsl:template>")),
            Is.EqualTo("XTDE0925"));

    [Test]
    public void Namespace_DefaultNamespaceOnAnElementInNoNamespace_IsXTDE0440() =>
        Assert.That(
            CodeOfRun(Sheet(string.Empty, "<xsl:template match='/'><out><xsl:namespace name=''>urn:d</xsl:namespace></out></xsl:template>")),
            Is.EqualTo("XTDE0440"));

    [Test]
    public void UnparsedEntityUri_WithNoContextNode_IsXTDE1370() =>
        Assert.That(
            CodeOfRun(Sheet("xmlns:my='urn:my'", "<xsl:function name='my:f'><xsl:sequence select=\"unparsed-entity-uri('x')\"/></xsl:function><xsl:template match='/'><xsl:sequence select='my:f()'/></xsl:template>")),
            Is.EqualTo("XTDE1370"));

    private const string Dtd = "<!DOCTYPE d [<!NOTATION n SYSTEM 'viewer'><!ENTITY pic SYSTEM 'img/p.gif' NDATA n><!ENTITY logo PUBLIC '-//A  B//EN' 'logo.gif' NDATA n>]><d/>";

    [Test]
    public void UnparsedEntityUri_ReturnsTheAbsoluteSystemId() =>
        Assert.That(
            Run(Sheet(string.Empty, "<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select=\"unparsed-entity-uri('pic')\"/></xsl:template>"), Dtd.Replace("<!DOCTYPE", "<!DOCTYPE"), "file:///dir/src.xml"),
            Is.EqualTo("file:///dir/img/p.gif"));

    [Test]
    public void UnparsedEntityPublicId_ReturnsTheNormalizedPublicId() =>
        Assert.That(
            Run(Sheet(string.Empty, "<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select=\"unparsed-entity-public-id('logo')\"/></xsl:template>"), Dtd),
            Is.EqualTo("-//A B//EN"));

    [Test]
    public void UnparsedEntityFunctions_ForAnUndeclaredName_ReturnTheEmptyString() =>
        Assert.That(
            Run(Sheet(string.Empty, "<xsl:output method='text'/><xsl:template match='/'>[<xsl:value-of select=\"unparsed-entity-uri('none')\"/>][<xsl:value-of select=\"unparsed-entity-public-id('pic')\"/>]</xsl:template>"), Dtd),
            Is.EqualTo("[][]"));
}
