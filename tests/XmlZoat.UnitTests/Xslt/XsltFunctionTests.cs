using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>Stylesheet functions, keys, <c>current()</c>, <c>document()</c>, <c>generate-id</c>, the availability functions, <c>xsl:decimal-format</c> and <c>format-number</c> (XSLT 2.0 §10.3, §12.4, §16, §18).</summary>
[TestFixture]
public class XsltFunctionTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:f='urn:f'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string RunSheet(string declarations, string source = "<a/>", XsltOptions? options = null) =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>", options).CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string ErrorOf(string declarations, string source = "<a/>") =>
        Assert.Catch<XmlZoatException>(() => RunSheet(declarations, source), declarations)!.ErrorCode.LocalName;

    /// <summary>A stylesheet whose root template outputs the value of <paramref name="select"/>.</summary>
    private static string Value(string select, string declarations = "", string source = "<a/>") =>
        RunSheet("<xsl:template match='/'><xsl:value-of select=\"" + select + "\"/></xsl:template>" + declarations, source);

    private sealed class InMemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, string> _documents;

        public InMemoryResolver(Dictionary<string, string> documents) => _documents = documents;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _documents.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }

    // ---- xsl:function ----

    [Test]
    public void Function_IsCalledWithItsArgumentsAndOverloadedByArity() =>
        Assert.That(
            Value(
                "concat(f:add(1, 2), '/', f:add(1, 2, 3))",
                "<xsl:function name='f:add'><xsl:param name='x'/><xsl:param name='y'/><xsl:sequence select='$x + $y'/></xsl:function>" +
                "<xsl:function name='f:add'><xsl:param name='x'/><xsl:param name='y'/><xsl:param name='z'/><xsl:sequence select='$x + $y + $z'/></xsl:function>"),
            Is.EqualTo("3/6"));

    [Test]
    public void Function_ConvertsItsArgumentsToTheDeclaredTypes() =>
        Assert.That(
            Value(
                "f:twice(/a)",
                "<xsl:function name='f:twice' as='xs:integer'><xsl:param name='n' as='xs:integer'/><xsl:sequence select='$n * 2'/></xsl:function>",
                "<a>21</a>"),
            Is.EqualTo("42"));

    [Test]
    public void Function_ArgumentOfTheWrongType_IsXTTE0790() =>
        Assert.That(
            ErrorOf("<xsl:template match='/'><xsl:value-of select=\"f:n('x')\"/></xsl:template><xsl:function name='f:n'><xsl:param name='n' as='xs:integer'/><xsl:sequence select='$n'/></xsl:function>"),
            Is.EqualTo("XTTE0790"));

    [Test]
    public void Function_ResultOfTheWrongType_IsXTTE0780() =>
        Assert.That(
            ErrorOf("<xsl:template match='/'><xsl:value-of select='f:s()'/></xsl:template><xsl:function name='f:s' as='xs:integer'><xsl:sequence select=\"'x'\"/></xsl:function>"),
            Is.EqualTo("XTTE0780"));

    [Test]
    public void Function_HasNoContextItem() =>
        Assert.That(
            ErrorOf("<xsl:template match='/'><xsl:value-of select='f:s()'/></xsl:template><xsl:function name='f:s'><xsl:sequence select='.'/></xsl:function>"),
            Is.EqualTo("XPDY0002"));

    [Test]
    public void Function_SeesGlobalVariables() =>
        Assert.That(
            Value("f:g()", "<xsl:variable name='v' select='5'/><xsl:function name='f:g'><xsl:sequence select='$v'/></xsl:function>"),
            Is.EqualTo("5"));

    [Test]
    public void Function_ThatIsDeclaredTwiceAtTheSamePrecedence_IsXTSE0770() =>
        Assert.That(
            ErrorOf("<xsl:function name='f:a'><xsl:sequence select='1'/></xsl:function><xsl:function name='f:a'><xsl:sequence select='2'/></xsl:function>"),
            Is.EqualTo("XTSE0770"));

    [Test]
    public void Function_WithAnUnprefixedName_IsXTSE0740() =>
        Assert.That(ErrorOf("<xsl:function name='plain'><xsl:sequence select='1'/></xsl:function>"), Is.EqualTo("XTSE0740"));

    [Test]
    public void Function_ThatCallsItselfInTailPosition_RunsInConstantDepth() =>
        Assert.That(
            Value(
                "f:count(100000, 0)",
                "<xsl:function name='f:count' as='xs:integer'><xsl:param name='n' as='xs:integer'/><xsl:param name='acc' as='xs:integer'/>" +
                "<xsl:choose><xsl:when test='$n = 0'><xsl:sequence select='$acc'/></xsl:when><xsl:otherwise><xsl:sequence select='f:count($n - 1, $acc + 1)'/></xsl:otherwise></xsl:choose></xsl:function>"),
            Is.EqualTo("100000"));

    [Test]
    public void Function_TailCallAfterOutput_KeepsTheEarlierOutputInOrder() =>
        Assert.That(
            Value(
                "f:list(3)",
                "<xsl:function name='f:list'><xsl:param name='n'/><xsl:if test='$n gt 0'><xsl:sequence select='$n'/><xsl:sequence select='f:list($n - 1)'/></xsl:if></xsl:function>"),
            Is.EqualTo("3 2 1"));

    [Test]
    public void Function_ThatRecursesWithoutATailCall_RaisesACatchableDepthError() =>
        Assert.That(
            ErrorOf("<xsl:template match='/'><xsl:value-of select='f:deep(1000000)'/></xsl:template><xsl:function name='f:deep'><xsl:param name='n'/><xsl:sequence select='if ($n = 0) then 0 else 1 + f:deep($n - 1)'/></xsl:function>"),
            Is.EqualTo("FOER0000"));

    // ---- xsl:key ----

    private const string Items = "<r><i k='a' n='1'/><i k='b' n='2'/><i k='a' n='3'/><j k='a'/></r>";

    [Test]
    public void Key_SelectsTheMatchingNodesInDocumentOrder() =>
        Assert.That(
            Value("key('k', 'a')/@n", "<xsl:key name='k' match='i' use='@k'/>", Items),
            Is.EqualTo("1 3"));

    [Test]
    public void Key_DeclarationsOfOneNameAddUp() =>
        Assert.That(
            Value("count(key('k', 'a'))", "<xsl:key name='k' match='i' use='@k'/><xsl:key name='k' match='j' use='@k'/>", Items),
            Is.EqualTo("3"));

    [Test]
    public void Key_CanIndexAttributes() =>
        Assert.That(
            Value("name(key('k', '2')[1]/..)", "<xsl:key name='k' match='@n' use='.'/>", Items),
            Is.EqualTo("i"));

    [Test]
    public void Key_WithSeveralValues_FindsNodesWithAnyOfThem() =>
        Assert.That(
            Value("count(key('k', ('a', 'b')))", "<xsl:key name='k' match='i' use='@k'/>", Items),
            Is.EqualTo("3"));

    [Test]
    public void Key_ComparesNumbersByValue() =>
        Assert.That(
            Value("count(key('k', 1.0))", "<xsl:key name='k' match='i' use='xs:integer(@n)'/>", Items),
            Is.EqualTo("1"));

    [Test]
    public void Key_WithAThirdArgument_SearchesOnlyTheSubtreeOfThatNode() =>
        Assert.That(
            Value("count(key('k', 'a')), count(key('k', 'a', /r/i[1]))", "<xsl:key name='k' match='i' use='@k'/>", Items),
            Is.EqualTo("2 1"));

    [Test]
    public void Key_UsedInAPattern_Matches() =>
        Assert.That(
            RunSheet(
                "<xsl:key name='k' match='i' use='@k'/><xsl:template match='/'><xsl:apply-templates select='r/*'/></xsl:template>" +
                "<xsl:template match=\"key('k', 'a')\">A</xsl:template><xsl:template match='*'>-</xsl:template>",
                Items),
            Is.EqualTo("A-A-"));

    [Test]
    public void Key_WithAnUnknownName_IsXTDE1260() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:value-of select=\"key('nope', 1)\"/></xsl:template>"), Is.EqualTo("XTDE1260"));

    [Test]
    public void Key_WithBothUseAndContent_IsXTSE1205() =>
        Assert.That(ErrorOf("<xsl:key name='k' match='i' use='@k'>x</xsl:key>"), Is.EqualTo("XTSE1205"));

    [Test]
    public void Key_ThatNeedsItselfToBeBuilt_IsXTDE0640() =>
        Assert.That(
            ErrorOf("<xsl:key name='k' match=\"i[key('k', 'a')]\" use='@k'/><xsl:template match='/'><xsl:value-of select=\"key('k', 'a')\"/></xsl:template>", Items),
            Is.EqualTo("XTDE0640"));

    // ---- current() ----

    [Test]
    public void Current_InAPredicate_IsTheItemOfTheOuterFocus() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:for-each select='r/i'><xsl:value-of select=\"count(/r/i[@k = current()/@k])\"/>,</xsl:for-each></xsl:template>",
                Items),
            Is.EqualTo("2,1,2,"));

     [Test]
    public void Current_InAMatchPattern_IsTheNodeBeingMatched() =>
        Assert.That(
            RunSheet(
                "<xsl:template match='/'><xsl:apply-templates select='r/i'/></xsl:template><xsl:template match=\"i[@n = current()/@n]\">same </xsl:template>",
                Items),
            Is.EqualTo("same same same "));

    // ---- document(), generate-id, system-property, availability ----

     [Test]
    public void Document_ReadsThroughTheResolver()
    {
        var options = new XsltOptions { BaseUri = "urn:x/main.xsl", Resolver = new InMemoryResolver(new Dictionary<string, string> { ["urn:x/d.xml"] = "<d v='7'/>" }) };

        string result = RunSheet("<xsl:template match='/'><xsl:value-of select=\"document('d.xml')/d/@v\"/></xsl:template>", "<a/>", options);

        Assert.That(result, Is.EqualTo("7"));
    }

    [Test]
    public void GenerateId_IsTheSameForTheSameNodeAndDifferentForDifferentOnes() =>
        Assert.That(
            Value("(generate-id(/r/i[1]) = generate-id(/r/i[1]), generate-id(/r/i[1]) = generate-id(/r/i[2]), generate-id(/r/i[1]/@k) = generate-id(/r/i[1]))", string.Empty, Items),
            Is.EqualTo("true false false"));

    [Test]
    public void GenerateId_IsAValidNCName() =>
        Assert.That(Value("generate-id(/r) castable as xs:NCName", string.Empty, Items), Is.EqualTo("true"));

    [Test]
    public void SystemProperty_ReportsTheVersionAndSchemaAwareness() =>
        Assert.That(Value("system-property('xsl:version'), system-property('xsl:is-schema-aware'), system-property('xsl:nothing') = ''"), Is.EqualTo("2.0 no true"));

    [Test]
    public void FunctionAvailable_KnowsCoreStylesheetAndMissingFunctions() =>
        Assert.That(
            Value(
                "function-available('concat'), function-available('f:mine', 1), function-available('f:mine', 2), function-available('nothing'), function-available('xs:integer', 1), function-available('xs:anyAtomicType', 1)",
                "<xsl:function name='f:mine'><xsl:param name='p'/><xsl:sequence select='$p'/></xsl:function>"),
            Is.EqualTo("true true false false true false"));

    [Test]
    public void ElementAvailable_KnowsInstructions() =>
        Assert.That(
            Value("element-available('xsl:value-of'), element-available('xsl:nothing'), element-available('f:x')"),
            Is.EqualTo("true false false"));

    // ---- format-number and xsl:decimal-format ----

    [TestCase("1234.5", "#,##0.00", "1,234.50")]
    [TestCase("-1234.5", "#,##0.00", "-1,234.50")]
    [TestCase("-1234.5", "#,##0.00;(#,##0.00)", "(1,234.50)")]
    [TestCase("0.256", "0%", "26%")]
    [TestCase("0.5", "#.00", ".50")]
    [TestCase("0.125", "0.00", "0.12")]
    [TestCase("0.135", "0.00", "0.14")]
    [TestCase("5", "000", "005")]
    [TestCase("987654321", "###,##0,00.00", "9876,543,21.00")]
    [TestCase("12", "[#]", "[12]")]
    [TestCase("0", "#", "0")]
    public void FormatNumber_FollowsThePicture(string number, string picture, string expected) =>
        Assert.That(Value("format-number(" + number + ", '" + picture + "')"), Is.EqualTo(expected));

    [Test]
    public void FormatNumber_OfAnEmptySequence_IsNaN() => Assert.That(Value("format-number((), '0')"), Is.EqualTo("NaN"));

    [Test]
    public void FormatNumber_OfInfinity_UsesTheInfinityString() =>
        Assert.That(Value("format-number(1 div 0e0, '0'), format-number(-1 div 0e0, '0')"), Is.EqualTo("Infinity -Infinity"));

    [Test]
    public void FormatNumber_OfADecimal_IsNotRoundedThroughADouble() =>
        Assert.That(Value("format-number(1234567890123456789.12, '0.00')"), Is.EqualTo("1234567890123456789.12"));

    [Test]
    public void FormatNumber_UsesTheShortestRepresentationOfADouble() =>
        Assert.That(Value("format-number(1E25, '0')"), Is.EqualTo("10000000000000000000000000"));

    [Test]
    public void DecimalFormat_ChangesTheCharactersOfThePicture() =>
        Assert.That(
            Value("format-number(1234.5, '#.##0,00', 'eu')", "<xsl:decimal-format name='eu' decimal-separator=',' grouping-separator='.'/>"),
            Is.EqualTo("1.234,50"));

    [Test]
    public void DecimalFormat_DefaultFormatCanBeChanged() =>
        Assert.That(
            Value("format-number(-5, '0'), format-number(1 div 0e0, '0'), format-number(number('x'), '0')", "<xsl:decimal-format minus-sign='~' infinity='inf' NaN='nan'/>"),
            Is.EqualTo("~5 inf nan"));

    [Test]
    public void DecimalFormat_HigherImportPrecedenceOverridesAConflictBelow() =>
        Assert.That(
            XsltExecutable.Compile(
                    Head + "<xsl:import href='urn:x/lower.xsl'/><xsl:decimal-format name='q' decimal-separator=','/><xsl:template match='/'><xsl:value-of select=\"format-number(1.5, '0,0', 'q')\"/></xsl:template></xsl:stylesheet>",
                    new XsltOptions
                    {
                        BaseUri = "urn:x/main.xsl",
                        Resolver = new InMemoryResolver(new Dictionary<string, string>
                        {
                            ["urn:x/lower.xsl"] = Head + "<xsl:decimal-format name='q' decimal-separator='.' grouping-separator='_'/><xsl:decimal-format name='q' decimal-separator=':' grouping-separator='_'/></xsl:stylesheet>",
                        }),
                    })
                .CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"), NoDeclaration),
            Is.EqualTo("1,5"));

    [Test]
    public void DecimalFormat_ConflictAtTheSamePrecedence_IsXTSE1290() =>
        Assert.That(
            ErrorOf("<xsl:decimal-format name='q' decimal-separator='.'/><xsl:decimal-format name='q' decimal-separator=','/>"),
            Is.EqualTo("XTSE1290"));

    [Test]
    public void DecimalFormat_SameCharacterForTwoPurposes_IsXTSE1300() =>
        Assert.That(ErrorOf("<xsl:decimal-format decimal-separator=';'/>"), Is.EqualTo("XTSE1300"));

    [Test]
    public void DecimalFormat_ZeroDigitThatIsNotADigit_IsXTSE1295() =>
        Assert.That(ErrorOf("<xsl:decimal-format zero-digit='a'/>"), Is.EqualTo("XTSE1295"));

    [Test]
    public void FormatNumber_WithAnUnknownFormatName_IsXTDE1280() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:value-of select=\"format-number(1, '0', 'nope')\"/></xsl:template>"), Is.EqualTo("XTDE1280"));

    [TestCase("")]
    [TestCase("abc")]
    [TestCase("0.0.0")]
    [TestCase("0;0;0")]
    [TestCase("0%%")]
    [TestCase("0%0‰")]
    [TestCase("0a0")]
    [TestCase("0#")]
    [TestCase(".0#0")]
    [TestCase("0,,0")]
    public void FormatNumber_WithAnInvalidPicture_IsXTDE1310(string picture) =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:value-of select=\"format-number(1, '" + picture + "')\"/></xsl:template>"), Is.EqualTo("XTDE1310"));
}
