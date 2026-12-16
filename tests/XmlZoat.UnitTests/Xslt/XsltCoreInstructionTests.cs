using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>XSLT 2.0 variables, parameters, flow control, sorting and the node constructors (XSLT 2.0 §5 to §13).</summary>
[TestFixture]
public class XsltCoreInstructionTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' exclude-result-prefixes='xs'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Run(string body, string source = "<a/>", string match = "/") =>
        XsltExecutable.Compile(Head + "<xsl:template match='" + match + "'>" + body + "</xsl:template></xsl:stylesheet>")
            .CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string RunSheet(string declarations, string source = "<a/>") =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string ErrorOf(string body, string source = "<a/>")
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(body, source), body);
        return ex!.ErrorCode.LocalName;
    }

    // ---- Variables and parameters ----

    [Test]
    public void LocalVariable_IsVisibleToTheFollowingSiblings() =>
        Assert.That(Run("<xsl:variable name='x' select='2'/><xsl:variable name='y' select='$x * 3'/><xsl:value-of select='$x + $y'/>"), Is.EqualTo("8"));

    [Test]
    public void LocalVariable_ShadowsAnOuterOneOnlyInsideItsScope() =>
        Assert.That(
            Run("<xsl:variable name='x' select='1'/><xsl:for-each select='1 to 2'><xsl:variable name='x' select='. * 10'/><xsl:value-of select='$x'/>,</xsl:for-each><xsl:value-of select='$x'/>"),
            Is.EqualTo("10,20,1"));

    [Test]
    public void VariableWithContent_IsADocumentNode() =>
        Assert.That(Run("<xsl:variable name='t'><e>1</e><e>2</e></xsl:variable><xsl:value-of select='count($t/e), $t/e[2]' separator='-'/>"), Is.EqualTo("2-2"));

    [Test]
    public void VariableWithAs_IsTheSequenceItself() =>
        Assert.That(Run("<xsl:variable name='s' as='xs:integer*'><xsl:sequence select='1 to 3'/></xsl:variable><xsl:value-of select='sum($s)'/>"), Is.EqualTo("6"));

    [Test]
    public void VariableWithoutValue_IsTheEmptyString() =>
        Assert.That(Run("<xsl:variable name='v'/><xsl:value-of select='string-length($v), $v instance of xs:string' separator='|'/>"), Is.EqualTo("0|true"));

    [Test]
    public void Variable_AsMismatch_IsXTTE0570() =>
        Assert.That(ErrorOf("<xsl:variable name='v' as='xs:integer' select=\"'x'\"/>"), Is.EqualTo("XTTE0570"));

    [Test]
    public void Variable_SelectAndContent_IsXTSE0620() =>
        Assert.That(ErrorOf("<xsl:variable name='v' select='1'>x</xsl:variable>"), Is.EqualTo("XTSE0620"));

    [Test]
    public void GlobalVariables_CanReferToEachOtherInAnyOrder() =>
        Assert.That(
            RunSheet("<xsl:variable name='b' select='$a + 1'/><xsl:variable name='a' select='5'/><xsl:template match='/'><xsl:value-of select='$b'/></xsl:template>"),
            Is.EqualTo("6"));

    [Test]
    public void GlobalVariable_UsesTheSourceDocumentAsItsContext() =>
        Assert.That(
            RunSheet("<xsl:variable name='n' select='count(//i)'/><xsl:template match='/'><xsl:value-of select='$n'/></xsl:template>", "<a><i/><i/></a>"),
            Is.EqualTo("2"));

    [Test]
    public void GlobalVariables_ThatDependOnEachOther_AreXTDE0640()
    {
        var ex = Assert.Catch<XmlZoatException>(() =>
            RunSheet("<xsl:variable name='a' select='$b'/><xsl:variable name='b' select='$a'/><xsl:template match='/'><xsl:value-of select='$a'/></xsl:template>"));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XTDE0640"));
    }

    [Test]
    public void GlobalVariable_OfLowerPrecedenceIsHidden()
    {
        var resolver = new Dictionary<string, string>
        {
            ["urn:x/imported.xsl"] = Head + "<xsl:variable name='v' select=\"'imported'\"/></xsl:stylesheet>",
        };
        string main = Head + "<xsl:import href='urn:x/imported.xsl'/><xsl:variable name='v' select=\"'main'\"/><xsl:template match='/'><xsl:value-of select='$v'/></xsl:template></xsl:stylesheet>";
        string result = XsltExecutable.Compile(main, new XsltOptions { BaseUri = "urn:x/main.xsl", Resolver = new InMemoryResolver(resolver) })
            .CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"), NoDeclaration);
        Assert.That(result, Is.EqualTo("main"));
    }

    [Test]
    public void GlobalParameter_TakesTheSuppliedValueOrItsDefault()
    {
        XsltExecutable executable = XsltExecutable.Compile(Head + "<xsl:param name='p' select='1' as='xs:integer'/><xsl:template match='/'><xsl:value-of select='$p + 1'/></xsl:template></xsl:stylesheet>");
        XdmNode source = XdmDocument.Parse("<a/>");
        Assert.That(executable.CreateTransformer().TransformToString(source, NoDeclaration), Is.EqualTo("2"));
        Assert.That(
            executable.CreateTransformer().WithParameter(new XdmQName(string.Empty, "p"), new XdmValue(XdmAtomicValue.FromInt64(10))).TransformToString(source, NoDeclaration),
            Is.EqualTo("11"));
    }

    [Test]
    public void GlobalParameter_Required_IsXTDE0050WhenMissing()
    {
        XsltExecutable executable = XsltExecutable.Compile(Head + "<xsl:param name='p' required='yes'/><xsl:template match='/'><xsl:value-of select='$p'/></xsl:template></xsl:stylesheet>");
        var ex = Assert.Catch<XmlZoatException>(() => executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"), NoDeclaration));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XTDE0050"));
    }

    [Test]
    public void TemplateParameters_TakeTheirDefaultsAndTheSuppliedValues()
    {
        string sheet = "<xsl:template match='/'><xsl:call-template name='t'/>|<xsl:call-template name='t'><xsl:with-param name='n' select='7'/></xsl:call-template></xsl:template>"
            + "<xsl:template name='t'><xsl:param name='n' select='1'/><xsl:param name='m' select='$n * 2'/><xsl:value-of select='$n, $m'/></xsl:template>";
        Assert.That(RunSheet(sheet), Is.EqualTo("1 2|7 14"));
    }

    [Test]
    public void ApplyTemplates_PassesParameters()
    {
        string sheet = "<xsl:template match='/'><xsl:apply-templates select='//i'><xsl:with-param name='p' select=\"'x'\"/></xsl:apply-templates></xsl:template>"
            + "<xsl:template match='i'><xsl:param name='p'/><xsl:value-of select='$p, position()' separator=''/>;</xsl:template>";
        Assert.That(RunSheet(sheet, "<a><i/><i/></a>"), Is.EqualTo("x1;x2;"));
    }

    [Test]
    public void RequiredTemplateParameter_NotSupplied_IsXTDE0700() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => RunSheet("<xsl:template match='/'><xsl:apply-templates select='*'/></xsl:template><xsl:template match='a'><xsl:param name='p' required='yes'/></xsl:template>"))!.ErrorCode.LocalName,
            Is.EqualTo("XTDE0700"));

    [Test]
    public void CallTemplate_ToAnUnknownTemplate_IsXTSE0650() =>
        Assert.That(ErrorOf("<xsl:call-template name='nope'/>"), Is.EqualTo("XTSE0650"));

    [Test]
    public void CallTemplate_WithAnUndeclaredParameter_IsXTSE0680() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => RunSheet("<xsl:template match='/'><xsl:call-template name='t'><xsl:with-param name='z' select='1'/></xsl:call-template></xsl:template><xsl:template name='t'/>"))!.ErrorCode.LocalName,
            Is.EqualTo("XTSE0680"));

    [Test]
    public void TemplateAs_ChecksTheResult() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => RunSheet("<xsl:template match='/' as='xs:integer'><xsl:sequence select=\"'x'\"/></xsl:template>"))!.ErrorCode.LocalName,
            Is.EqualTo("XTTE0505"));

    // ---- Flow control ----

    [Test]
    public void If_RunsItsContentWhenTheTestHolds() =>
        Assert.That(Run("<xsl:if test='1 = 1'>yes</xsl:if><xsl:if test='1 = 2'>no</xsl:if>"), Is.EqualTo("yes"));

    [Test]
    public void Choose_TakesTheFirstWhenThatHolds() =>
        Assert.That(
            Run("<xsl:for-each select='1 to 4'><xsl:choose><xsl:when test='. = 1'>one</xsl:when><xsl:when test='. &lt; 3'>small</xsl:when><xsl:otherwise>big</xsl:otherwise></xsl:choose>,</xsl:for-each>"),
            Is.EqualTo("one,small,big,big,"));

    [Test]
    public void Choose_WithoutAWhen_IsXTSE0010() =>
        Assert.That(ErrorOf("<xsl:choose><xsl:otherwise/></xsl:choose>"), Is.EqualTo("XTSE0010"));

    [Test]
    public void ForEach_SetsPositionAndLast() =>
        Assert.That(Run("<xsl:for-each select='//i'><xsl:value-of select='position(), last()' separator='/'/>;</xsl:for-each>", "<a><i/><i/><i/></a>"), Is.EqualTo("1/3;2/3;3/3;"));

    [Test]
    public void ForEach_RestoresTheOuterFocus() =>
        Assert.That(Run("<xsl:for-each select='//i'>.</xsl:for-each><xsl:value-of select='name(*)'/>", "<a><i/></a>"), Is.EqualTo(".a"));

    [Test]
    public void Sort_OrdersTextAndNumbers()
    {
        const string source = "<a><i>10</i><i>9</i><i>100</i></a>";
        Assert.That(Run("<xsl:for-each select='//i'><xsl:sort select='.'/><xsl:value-of select='.'/><xsl:text> </xsl:text></xsl:for-each>", source), Is.EqualTo("10 100 9 "));
        Assert.That(Run("<xsl:for-each select='//i'><xsl:sort select='.' data-type='number'/><xsl:value-of select='.'/><xsl:text> </xsl:text></xsl:for-each>", source), Is.EqualTo("9 10 100 "));
        Assert.That(Run("<xsl:for-each select='//i'><xsl:sort select='xs:integer(.)' order='descending'/><xsl:value-of select='.'/><xsl:text> </xsl:text></xsl:for-each>", source), Is.EqualTo("100 10 9 "));
    }

    [Test]
    public void Sort_UsesLaterKeysForTiesAndIsStable() =>
        Assert.That(
            Run("<xsl:apply-templates select='//i'><xsl:sort select='@k'/><xsl:sort select='@j' order='descending'/></xsl:apply-templates>", "<a><i k='1' j='1'>a</i><i k='0' j='1'>b</i><i k='1' j='2'>c</i><i k='1' j='2'>d</i></a>"),
            Is.EqualTo("bcda"));

    [Test]
    public void Sort_EmptyKeysSortFirst() =>
        Assert.That(Run("<xsl:for-each select='//i'><xsl:sort select='@k'/><xsl:value-of select='.'/></xsl:for-each>", "<a><i k='b'>1</i><i>2</i><i k='a'>3</i></a>"), Is.EqualTo("231"));

    [Test]
    public void Sort_InvalidDataType_IsXTDE0030() =>
        Assert.That(ErrorOf("<xsl:for-each select='1 to 2'><xsl:sort select='.' data-type='x'/></xsl:for-each>"), Is.EqualTo("XTDE0030"));

    // ---- Sequence constructors and node constructors ----

    [Test]
    public void Sequence_ReturnsItsItemsWithoutCopying() =>
        Assert.That(Run("<xsl:variable name='n' as='node()'><xsl:sequence select='/a/b'/></xsl:variable><xsl:value-of select='$n is /a/b'/>", "<a><b/></a>"), Is.EqualTo("true"));

    [Test]
    public void CopyOf_MakesDeepCopiesWithNoParent() =>
        Assert.That(
            Run("<xsl:variable name='c' as='element()'><xsl:copy-of select='/a/b'/></xsl:variable><xsl:value-of select='$c is /a/b, exists($c/..)' separator='|'/><xsl:copy-of select='/a/b'/>", "<a><b x='1'><c/></b></a>"),
            Is.EqualTo("false|false<b x=\"1\"><c/></b>"));

    [Test]
    public void Copy_IsShallowAndTakesItsContentFromTheInstruction() =>
        Assert.That(
            Run("<xsl:copy><xsl:copy-of select='@*'/><new/></xsl:copy>", "<a x='1'><b/></a>", "a"),
            Is.EqualTo("<a x=\"1\"><new/></a>"));

    [Test]
    public void Copy_OfAnAtomicValueIsTheValue() =>
        Assert.That(Run("<xsl:for-each select='1 to 2'><xsl:copy/></xsl:for-each>"), Is.EqualTo("1 2"));

    [Test]
    public void Copy_CopyNamespacesNo_DropsTheUnusedNamespaces() =>
        Assert.That(
            Run("<xsl:copy copy-namespaces='no'/>", "<a xmlns:p='urn:p'/>", "a"),
            Is.EqualTo("<a/>"));

    [Test]
    public void Element_ComputesItsNameAndNamespace() =>
        Assert.That(
            Run("<xsl:element name='p:{name(*)}' namespace='urn:p'>x</xsl:element>", "<a><b/></a>"),
            Is.EqualTo("<p:a xmlns:p=\"urn:p\">x</p:a>"));

    [Test]
    public void Element_WithAnInvalidName_IsXTDE0820() =>
        Assert.That(ErrorOf("<xsl:element name='a b'/>"), Is.EqualTo("XTDE0820"));

    [Test]
    public void Attribute_JoinsItsContentWithTheSeparator() =>
        Assert.That(
            Run("<e><xsl:attribute name='a' select='1 to 3'/><xsl:attribute name='b' separator='-'><xsl:sequence select='4 to 6'/></xsl:attribute></e>"),
            Is.EqualTo("<e a=\"1 2 3\" b=\"4-5-6\"/>"));

    [Test]
    public void Attribute_AddedTwice_TheLastOneWins() =>
        Assert.That(Run("<e a='1'><xsl:attribute name='a'>2</xsl:attribute></e>"), Is.EqualTo("<e a=\"2\"/>"));

    [Test]
    public void Attribute_AfterContent_IsXTDE0410() =>
        Assert.That(ErrorOf("<e>x<xsl:attribute name='a'>1</xsl:attribute></e>"), Is.EqualTo("XTDE0410"));

    [Test]
    public void CommentAndProcessingInstruction() =>
        Assert.That(
            Run("<xsl:comment>a--b-</xsl:comment><xsl:processing-instruction name='t'> x?>y</xsl:processing-instruction>"),
            Is.EqualTo("<!--a- -b- --><?t x? >y?>"));

    [Test]
    public void ProcessingInstruction_NamedXml_IsXTDE0890() =>
        Assert.That(ErrorOf("<xsl:processing-instruction name='XML'>x</xsl:processing-instruction>"), Is.EqualTo("XTDE0890"));

    [Test]
    public void Namespace_AddsANamespaceNodeToTheElement() =>
        Assert.That(Run("<e><xsl:namespace name='p' select=\"'urn:p'\"/></e>"), Is.EqualTo("<e xmlns:p=\"urn:p\"/>"));

    [Test]
    public void Message_GoesToTheHandlerAndTerminateStops()
    {
        var messages = new List<string>();
        XsltExecutable executable = XsltExecutable.Compile(
            Head + "<xsl:template match='/'><xsl:message>hello <xsl:value-of select='1 + 1'/></xsl:message><xsl:message terminate='yes' select=\"'bye'\"/><x/></xsl:template></xsl:stylesheet>");
        var ex = Assert.Catch<XmlZoatException>(() =>
            executable.CreateTransformer().WithMessageHandler(m => messages.Add(m.ToString())).Transform(XdmDocument.Parse("<a/>")));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XTMM9000"));
        Assert.That(messages, Is.EqualTo(new[] { "hello 2", "bye" }));
    }

    [Test]
    public void UnknownAttributeOnAnInstruction_IsXTSE0090() =>
        Assert.That(ErrorOf("<xsl:value-of select='1' bogus='x'/>"), Is.EqualTo("XTSE0090"));

    [Test]
    public void WhitespaceInsideChoose_IsIgnoredEvenWhenPreserved() =>
        Assert.That(Run("<xsl:choose xml:space='preserve'>  <xsl:when test='true()'>t</xsl:when>  </xsl:choose>"), Is.EqualTo("t"));

    private sealed class InMemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, string> _documents;

        public InMemoryResolver(Dictionary<string, string> documents) => _documents = documents;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _documents.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }
}
