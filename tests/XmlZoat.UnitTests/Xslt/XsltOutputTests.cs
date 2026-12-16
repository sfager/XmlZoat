using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary><c>xsl:output</c>, <c>xsl:character-map</c>, <c>xsl:result-document</c>, <c>xsl:perform-sort</c> and <c>xsl:namespace-alias</c> (XSLT 2.0 §11.1.4, §13.2, §19, §20).</summary>
[TestFixture]
public class XsltOutputTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:f='urn:f' xmlns:al='urn:alias' xmlns:out='urn:out' exclude-result-prefixes='f al out'>";

    private static XsltTransformer Transformer(string declarations)
    {
        XsltTransformer transformer = XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer();
        return transformer;
    }

    private static string Run(string declarations, string source = "<a/>") =>
        Transformer(declarations).TransformToString(XdmDocument.Parse(source));

    private static string ErrorOf(string declarations, string source = "<a/>") =>
        Assert.Catch<XmlZoatException>(() => Run(declarations, source), declarations)!.ErrorCode.LocalName;

    private sealed class InMemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, string> _documents;

        public InMemoryResolver(Dictionary<string, string> documents) => _documents = documents;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _documents.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }

    // ---- xsl:output ----

    [Test]
    public void Output_MethodText_SerializesTheStringValue() =>
        Assert.That(Run("<xsl:output method='text'/><xsl:template match='/'><r>x</r></xsl:template>"), Is.EqualTo("x"));

    [Test]
    public void Output_OmitXmlDeclaration_DropsTheDeclaration() =>
        Assert.That(Run("<xsl:output omit-xml-declaration='yes'/><xsl:template match='/'><r/></xsl:template>"), Is.EqualTo("<r/>"));

    [Test]
    public void Output_WithoutMethod_AnHtmlRootGivesHtml() =>
        Assert.That(Run("<xsl:template match='/'><HTML><br/></HTML></xsl:template>"), Does.Contain("<br>"));

    [Test]
    public void Output_WithoutMethod_OtherRootsGiveXml() =>
        Assert.That(Run("<xsl:template match='/'><r/></xsl:template>"), Does.StartWith("<?xml"));

    [Test]
    public void Output_HigherImportPrecedenceWins()
    {
        // Arrange: the importing module's declaration beats the imported one, so the result is text.
        const string Imported = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='xml'/></xsl:stylesheet>";
        var resolver = new InMemoryResolver(new Dictionary<string, string> { ["urn:test/imported.xsl"] = Imported });
        XsltExecutable executable = XsltExecutable.Compile(Head + "<xsl:import href='urn:test/imported.xsl'/><xsl:output method='text'/><xsl:template match='/'>t</xsl:template></xsl:stylesheet>", new XsltOptions { Resolver = resolver, BaseUri = "urn:test/main.xsl" });

        // Act
        string result = executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("t"));
    }

    [Test]
    public void Output_ConflictingValuesOfTheSamePrecedence_AreXTSE1560() =>
        Assert.That(ErrorOf("<xsl:output method='text'/><xsl:output method='html'/><xsl:template match='/'/>"), Is.EqualTo("XTSE1560"));

    [Test]
    public void Output_CdataSectionElements_AccumulateAcrossDeclarations() =>
        Assert.That(
            Run("<xsl:output omit-xml-declaration='yes' cdata-section-elements='a'/><xsl:output cdata-section-elements='b'/><xsl:template match='/'><r><a>x</a><b>y</b><c>z</c></r></xsl:template>"),
            Is.EqualTo("<r><a><![CDATA[x]]></a><b><![CDATA[y]]></b><c>z</c></r>"));

    [Test]
    public void Output_InvalidYesNo_IsXTSE0020() =>
        Assert.That(ErrorOf("<xsl:output indent='maybe'/><xsl:template match='/'/>"), Is.EqualTo("XTSE0020"));

    [Test]
    public void Output_StandaloneIsWrittenInTheDeclaration() =>
        Assert.That(Run("<xsl:output standalone='yes'/><xsl:template match='/'><r/></xsl:template>"), Does.Contain("standalone=\"yes\""));

    [Test]
    public void Output_EmptyDoctypeParametersAddNoDoctype() =>
        Assert.That(Run("<xsl:output omit-xml-declaration='yes' doctype-public='' doctype-system=''/><xsl:template match='/'><r/></xsl:template>"), Is.EqualTo("<r/>"));

    [Test]
    public void Output_CallerParametersOverrideTheDeclaration()
    {
        XsltTransformer transformer = Transformer("<xsl:output method='text'/><xsl:template match='/'><r/></xsl:template>");

        string result = transformer.TransformToString(XdmDocument.Parse("<a/>"), new Dictionary<string, string> { ["method"] = "xml", ["omit-xml-declaration"] = "yes" });

        Assert.That(result, Is.EqualTo("<r/>"));
    }

    // ---- xsl:character-map ----

    [Test]
    public void CharacterMap_ReplacesTheMappedCharacters() =>
        Assert.That(
            Run("<xsl:output omit-xml-declaration='yes' use-character-maps='m'/><xsl:character-map name='m'><xsl:output-character character='x' string='[X]'/></xsl:character-map><xsl:template match='/'><r a='x'>axb</r></xsl:template>"),
            Is.EqualTo("<r a=\"[X]\">a[X]b</r>"));

    [Test]
    public void CharacterMap_UsedMapsAreApplied_AndOwnEntriesWin() =>
        Assert.That(
            Run("<xsl:output method='text' use-character-maps='outer'/><xsl:character-map name='outer' use-character-maps='inner'><xsl:output-character character='y' string='Y2'/></xsl:character-map><xsl:character-map name='inner'><xsl:output-character character='y' string='Y1'/><xsl:output-character character='z' string='Z1'/></xsl:character-map><xsl:template match='/'>yz</xsl:template>"),
            Is.EqualTo("Y2Z1"));

    [Test]
    public void CharacterMap_UnknownUsedMap_IsXTSE1590() =>
        Assert.That(ErrorOf("<xsl:output use-character-maps='nope'/><xsl:template match='/'/>"), Is.EqualTo("XTSE1590"));

    [Test]
    public void CharacterMap_Circular_IsXTSE1600() =>
        Assert.That(ErrorOf("<xsl:character-map name='a' use-character-maps='b'/><xsl:character-map name='b' use-character-maps='a'/><xsl:template match='/'/>"), Is.EqualTo("XTSE1600"));

    [Test]
    public void CharacterMap_SameNameAndPrecedence_IsXTSE1580() =>
        Assert.That(ErrorOf("<xsl:character-map name='a'/><xsl:character-map name='a'/><xsl:template match='/'/>"), Is.EqualTo("XTSE1580"));

    // ---- xsl:result-document ----

    [Test]
    public void ResultDocument_CollectsTheSecondaryTreeUnderItsHref()
    {
        XsltTransformer transformer = Transformer("<xsl:template match='/'><p/><xsl:result-document href='out/s.xml' omit-xml-declaration='yes'><s>1</s></xsl:result-document></xsl:template>");

        transformer.Transform(XdmDocument.Parse("<a/>"));

        Assert.That(transformer.ResultDocuments, Has.Count.EqualTo(1));
        Assert.That(transformer.ResultDocuments[0].Uri, Is.EqualTo("out/s.xml"));
        Assert.That(transformer.ResultDocuments[0].Serialize(), Is.EqualTo("<s>1</s>"));
    }

    [Test]
    public void ResultDocument_FormatNamesAnOutputDefinition()
    {
        XsltTransformer transformer = Transformer("<xsl:output name='t' method='text'/><xsl:template match='/'><xsl:result-document href='t.txt' format='t'>hello</xsl:result-document></xsl:template>");

        transformer.Transform(XdmDocument.Parse("<a/>"));

        Assert.That(transformer.ResultDocuments[0].Serialize(), Is.EqualTo("hello"));
    }

    [Test]
    public void ResultDocument_UnknownFormat_IsXTDE1460() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:result-document href='t' format='missing'><x/></xsl:result-document></xsl:template>"), Is.EqualTo("XTDE1460"));

    [Test]
    public void ResultDocument_SameHrefTwice_IsXTDE1490() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:result-document href='t'><x/></xsl:result-document><xsl:result-document href='t'><y/></xsl:result-document></xsl:template>"), Is.EqualTo("XTDE1490"));

    [Test]
    public void ResultDocument_InTemporaryOutputState_IsXTDE1480() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:variable name='v'><xsl:result-document href='t'><x/></xsl:result-document></xsl:variable></xsl:template>"), Is.EqualTo("XTDE1480"));

    [Test]
    public void ResultDocument_WithoutHref_WritesThePrincipalResult() =>
        Assert.That(Run("<xsl:template match='/'><xsl:result-document method='text'>main</xsl:result-document></xsl:template>"), Is.EqualTo("main"));

    [Test]
    public void ResultDocument_WithoutHref_AndAnImplicitResult_IsXTDE1490() =>
        Assert.That(ErrorOf("<xsl:template match='/'><p/><xsl:result-document><x/></xsl:result-document></xsl:template>"), Is.EqualTo("XTDE1490"));

    // ---- xsl:perform-sort ----

    [Test]
    public void PerformSort_SortsTheSelectedItems() =>
        Assert.That(
            Run("<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='s'><xsl:perform-sort select='(3,1,2)'><xsl:sort select='.'/></xsl:perform-sort></xsl:variable><xsl:value-of select='$s'/></xsl:template>"),
            Is.EqualTo("1 2 3"));

    [Test]
    public void PerformSort_SortsTheContentSequence() =>
        Assert.That(
            Run("<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select=\"string-join(for $x in (xsl:perform-sort-placeholder) return $x, '')\"/></xsl:template>".Replace("(xsl:perform-sort-placeholder)", "f:sorted()") + "<xsl:function name='f:sorted'><xsl:perform-sort><xsl:sort select='.' order='descending'/><xsl:sequence select=\"('a','c','b')\"/></xsl:perform-sort></xsl:function>"),
            Is.EqualTo("cba"));

    [Test]
    public void PerformSort_WithoutASort_IsXTSE0010() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:perform-sort select='1'/></xsl:template>"), Is.EqualTo("XTSE0010"));

    [Test]
    public void PerformSort_SelectAndContent_IsXTSE1040() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:perform-sort select='1'><xsl:sort select='.'/><x/></xsl:perform-sort></xsl:template>"), Is.EqualTo("XTSE1040"));

    // ---- xsl:namespace-alias ----

    [Test]
    public void NamespaceAlias_RenamesTheNamespaceOfLiteralResultElementsAndAttributes() =>
        Assert.That(
            Run("<xsl:output omit-xml-declaration='yes'/><xsl:namespace-alias stylesheet-prefix='al' result-prefix='out'/><xsl:template match='/'><al:r al:k='v'/></xsl:template>"),
            Is.EqualTo("<out:r xmlns:out=\"urn:out\" out:k=\"v\"/>"));

    [Test]
    public void NamespaceAlias_UndeclaredPrefix_IsXTSE0812() =>
        Assert.That(ErrorOf("<xsl:namespace-alias stylesheet-prefix='zz' result-prefix='al'/><xsl:template match='/'/>"), Is.EqualTo("XTSE0812"));

    [Test]
    public void NamespaceAlias_TwoResultsForOneNamespaceAtTheSamePrecedence_IsXTSE0810() =>
        Assert.That(ErrorOf("<xsl:namespace-alias stylesheet-prefix='al' result-prefix='f'/><xsl:namespace-alias stylesheet-prefix='al' result-prefix='xsl'/><xsl:template match='/'/>"), Is.EqualTo("XTSE0810"));
}
