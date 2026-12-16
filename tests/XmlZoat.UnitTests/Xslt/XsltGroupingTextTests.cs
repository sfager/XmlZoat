using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary><c>xsl:for-each-group</c>, <c>xsl:analyze-string</c>, <c>xsl:number</c> and the date formatting functions (XSLT 2.0 §12, §14, §15, §16.5).</summary>
[TestFixture]
public class XsltGroupingTextTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:f='urn:f'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string RunSheet(string declarations, string source = "<a/>") =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string ErrorOf(string declarations, string source = "<a/>") =>
        Assert.Catch<XmlZoatException>(() => RunSheet(declarations, source), declarations)!.ErrorCode.LocalName;

    private static string Root(string body, string source = "<a/>") =>
        RunSheet("<xsl:template match='/'>" + body + "</xsl:template>", source);

    private const string Items = "<r><i k='a'>1</i><i k='b'>2</i><i k='a'>3</i><i k='c'>4</i><i k='c'>5</i></r>";

    // ---- xsl:for-each-group ----

    [Test]
    public void ForEachGroup_GroupBy_GroupsInOrderOfFirstAppearance() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/i' group-by='@k'><xsl:value-of select='current-grouping-key()'/>=<xsl:value-of select='current-group()' separator=''/>;</xsl:for-each-group>", Items),
            Is.EqualTo("a=13;b=2;c=45;"));

    [Test]
    public void ForEachGroup_GroupBy_AnItemWithSeveralKeysJoinsEachGroup() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/i' group-by='tokenize(@k, \"\\s\")'><xsl:value-of select='current-grouping-key()'/>=<xsl:value-of select='current-group()' separator=''/>;</xsl:for-each-group>", "<r><i k='x y'>1</i><i k='y'>2</i></r>"),
            Is.EqualTo("x=1;y=12;"));

    [Test]
    public void ForEachGroup_GroupAdjacent_StartsANewGroupWhenTheKeyChanges() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/i' group-adjacent='@k'><xsl:value-of select='current-grouping-key()'/>=<xsl:value-of select='current-group()' separator=''/>;</xsl:for-each-group>", Items),
            Is.EqualTo("a=1;b=2;a=3;c=45;"));

    [Test]
    public void ForEachGroup_GroupAdjacent_WithAnEmptyKey_IsXTTE1100() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:for-each-group select='/r/i' group-adjacent='@none'/></xsl:template>", Items), Is.EqualTo("XTTE1100"));

    [Test]
    public void ForEachGroup_GroupStartingWith_BeginsAGroupAtEachMatch() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/*' group-starting-with='h'>[<xsl:value-of select='current-group()' separator=','/>]</xsl:for-each-group>", "<r><h>1</h><p>2</p><p>3</p><h>4</h><p>5</p></r>"),
            Is.EqualTo("[1,2,3][4,5]"));

    [Test]
    public void ForEachGroup_GroupEndingWith_EndsAGroupAtEachMatch() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/*' group-ending-with='e'>[<xsl:value-of select='current-group()' separator=','/>]</xsl:for-each-group>", "<r><p>1</p><e>2</e><p>3</p><p>4</p><e>5</e><p>6</p></r>"),
            Is.EqualTo("[1,2][3,4,5][6]"));

    [Test]
    public void ForEachGroup_PatternCanUseALocalVariable() =>
        Assert.That(
            Root("<xsl:variable name='tag' select=\"'h'\"/><xsl:for-each-group select='/r/*' group-starting-with='*[name() = $tag]'>[<xsl:value-of select='current-group()' separator=','/>]</xsl:for-each-group>", "<r><h>1</h><p>2</p><h>3</h></r>"),
            Is.EqualTo("[1,2][3]"));

    [Test]
    public void ForEachGroup_SortOrdersTheGroupsByTheirKeys() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/i' group-by='@k'><xsl:sort select='count(current-group())' order='descending'/><xsl:value-of select='current-grouping-key()'/>;</xsl:for-each-group>", Items),
            Is.EqualTo("a;c;b;"));

    [Test]
    public void ForEachGroup_PositionAndLastCountTheGroups() =>
        Assert.That(
            Root("<xsl:for-each-group select='/r/i' group-by='@k'><xsl:value-of select='position()'/>/<xsl:value-of select='last()'/><xsl:text> </xsl:text></xsl:for-each-group>", Items),
            Is.EqualTo("1/3 2/3 3/3 "));

    [Test]
    public void ForEachGroup_GroupsNaNTogether() =>
        Assert.That(
            Root("<xsl:for-each-group select='(xs:double(\"NaN\"), 1, xs:double(\"NaN\"))' group-by='.'><xsl:value-of select='count(current-group())'/>;</xsl:for-each-group>"),
            Is.EqualTo("2;1;"));

    [Test]
    public void CurrentGroup_OutsideForEachGroup_IsEmpty() =>
        Assert.That(Root("<xsl:value-of select='count(current-group())'/>"), Is.EqualTo("0"));

    [Test]
    public void CurrentGroup_InsideAStylesheetFunction_IsEmpty() =>
        Assert.That(
            RunSheet(
                "<xsl:function name='f:n'><xsl:sequence select='count(current-group())'/></xsl:function>" +
                "<xsl:template match='/'><xsl:for-each-group select='/r/i' group-by='@k'><xsl:value-of select='f:n()'/></xsl:for-each-group></xsl:template>",
                Items),
            Is.EqualTo("000"));

    [Test]
    public void CurrentGroup_InAPattern_IsXTSE1060() =>
        Assert.That(ErrorOf("<xsl:template match='i[current-group()]'/>"), Is.EqualTo("XTSE1060"));

    [Test]
    public void ForEachGroup_WithTwoGroupingAttributes_IsXTSE1080() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:for-each-group select='/r/i' group-by='@k' group-adjacent='@k'/></xsl:template>", Items), Is.EqualTo("XTSE1080"));

    [Test]
    public void ForEachGroup_StartingWithOnAnAtomicItem_IsXTTE1120() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:for-each-group select='1, 2' group-starting-with='x'/></xsl:template>"), Is.EqualTo("XTTE1120"));

    // ---- xsl:analyze-string ----

    [Test]
    public void AnalyzeString_SplitsTheInputIntoMatchingAndNonMatchingSubstrings() =>
        Assert.That(
            Root("<xsl:analyze-string select=\"'a1b22c'\" regex='[0-9]+'><xsl:matching-substring>[<xsl:value-of select='.'/>]</xsl:matching-substring><xsl:non-matching-substring>(<xsl:value-of select='.'/>)</xsl:non-matching-substring></xsl:analyze-string>"),
            Is.EqualTo("(a)[1](b)[22](c)"));

    [Test]
    public void AnalyzeString_RegexGroupGivesTheCapturedSubstrings() =>
        Assert.That(
            Root("<xsl:analyze-string select=\"'2024-05'\" regex='([0-9]+)-([0-9]+)'><xsl:matching-substring><xsl:value-of select='regex-group(2), regex-group(1), regex-group(3), regex-group(0)' separator=','/></xsl:matching-substring></xsl:analyze-string>"),
            Is.EqualTo("05,2024,,2024-05"));

    [Test]
    public void AnalyzeString_PositionAndLastCountTheSubstrings() =>
        Assert.That(
            Root("<xsl:analyze-string select=\"'a1b'\" regex='[0-9]'><xsl:matching-substring><xsl:value-of select='position()'/>/<xsl:value-of select='last()'/></xsl:matching-substring></xsl:analyze-string>"),
            Is.EqualTo("2/3"));

    [Test]
    public void AnalyzeString_FlagsAreApplied() =>
        Assert.That(
            Root("<xsl:analyze-string select=\"'aAa'\" regex='a' flags='i'><xsl:matching-substring>m</xsl:matching-substring><xsl:non-matching-substring>n</xsl:non-matching-substring></xsl:analyze-string>"),
            Is.EqualTo("mmm"));

    [Test]
    public void AnalyzeString_RegexThatMatchesTheEmptyString_IsXTDE1150() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:analyze-string select=\"'a'\" regex='x*'><xsl:matching-substring/></xsl:analyze-string></xsl:template>"), Is.EqualTo("XTDE1150"));

    [Test]
    public void AnalyzeString_InvalidRegex_IsXTDE1140() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:analyze-string select=\"'a'\" regex='('><xsl:matching-substring/></xsl:analyze-string></xsl:template>"), Is.EqualTo("XTDE1140"));

    [Test]
    public void AnalyzeString_InvalidFlags_IsXTDE1145() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:analyze-string select=\"'a'\" regex='a' flags='z'><xsl:matching-substring/></xsl:analyze-string></xsl:template>"), Is.EqualTo("XTDE1145"));

    [Test]
    public void AnalyzeString_WithNoSubstringInstructions_IsXTSE1130() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:analyze-string select=\"'a'\" regex='a'/></xsl:template>"), Is.EqualTo("XTSE1130"));

    [Test]
    public void AnalyzeString_OfTheEmptySequence_IsATypeError() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:analyze-string select='()' regex='a'><xsl:matching-substring/></xsl:analyze-string></xsl:template>"), Is.EqualTo("XPTY0004"));

    // ---- xsl:number ----

    private const string Doc = "<doc><sec><p/><p/><sub><p/></sub></sec><sec><p/></sec></doc>";

    [TestCase("1", 5, "5")]
    [TestCase("01", 5, "05")]
    [TestCase("001", 12, "012")]
    [TestCase("a", 28, "ab")]
    [TestCase("A", 3, "C")]
    [TestCase("i", 14, "xiv")]
    [TestCase("I", 1994, "MCMXCIV")]
    [TestCase("w", 21, "twenty-one")]
    [TestCase("W", 5, "FIVE")]
    [TestCase("Ww", 100, "One Hundred")]
    [TestCase("(1)", 7, "(7)")]
    [TestCase("1.", 3, "3.")]
    public void Number_Value_IsFormattedByTheFormatToken(string format, int value, string expected) =>
        Assert.That(Root("<xsl:number value='" + value + "' format='" + format + "'/>"), Is.EqualTo(expected));

    [Test]
    public void Number_Ordinal_AddsTheEnglishSuffix() =>
        Assert.That(Root("<xsl:number value='1' ordinal='yes'/>,<xsl:number value='12' ordinal='yes'/>,<xsl:number value='23' ordinal='yes'/>"), Is.EqualTo("1st,12th,23rd"));

    [Test]
    public void Number_OrdinalWords() =>
        Assert.That(Root("<xsl:number value='21' format='w' ordinal='yes'/>"), Is.EqualTo("twenty-first"));

    [Test]
    public void Number_Grouping_SeparatesDigits() =>
        Assert.That(Root("<xsl:number value='1234567' grouping-separator=',' grouping-size='3'/>"), Is.EqualTo("1,234,567"));

    [Test]
    public void Number_ASequenceOfValues_IsJoinedBySeparators() =>
        Assert.That(Root("<xsl:number value='(1, 2, 3)' format='A.1.i'/>"), Is.EqualTo("A.2.iii"));

    [Test]
    public void Number_TheLastTokenFormatsTheRemainingNumbers() =>
        Assert.That(Root("<xsl:number value='(1, 2, 3, 4)' format='1-a'/>"), Is.EqualTo("1-b-c-d"));

    [Test]
    public void Number_ValueIsRoundedHalfUp() =>
        Assert.That(Root("<xsl:number value='2.5'/>"), Is.EqualTo("3"));

    [Test]
    public void Number_NegativeValue_IsXTDE0980() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:number value='-1'/></xsl:template>"), Is.EqualTo("XTDE0980"));

    [Test]
    public void Number_Single_CountsPrecedingSiblingsOfTheNearestCountedAncestor() =>
        Assert.That(
            RunSheet("<xsl:template match='p'><xsl:number/>,</xsl:template><xsl:template match='text()'/>", Doc),
            Is.EqualTo("1,2,1,1,"));

    [Test]
    public void Number_Multiple_ListsTheNumberAtEveryLevel() =>
        Assert.That(
            RunSheet("<xsl:template match='p'><xsl:number level='multiple' count='sec|sub|p'/>;</xsl:template><xsl:template match='text()'/>", Doc),
            Is.EqualTo("1.1;1.2;1.3.1;2.1;"));

    [Test]
    public void Number_Any_CountsInDocumentOrder() =>
        Assert.That(
            RunSheet("<xsl:template match='p'><xsl:number level='any'/>;</xsl:template><xsl:template match='text()'/>", Doc),
            Is.EqualTo("1;2;3;4;"));

    [Test]
    public void Number_Any_StartsCountingAtTheFromPattern() =>
        Assert.That(
            RunSheet("<xsl:template match='p'><xsl:number level='any' from='sec'/>;</xsl:template><xsl:template match='text()'/>", Doc),
            Is.EqualTo("1;2;3;1;"));

    [Test]
    public void Number_Select_NumbersThatNode() =>
        Assert.That(Root("<xsl:number select='/doc/sec[2]' count='sec'/>", Doc), Is.EqualTo("2"));

    [Test]
    public void Number_ValueWithLevel_IsXTSE0975() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:number value='1' level='any'/></xsl:template>"), Is.EqualTo("XTSE0975"));

    [Test]
    public void Number_InvalidLang_IsXTSE0020() =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:number value='1' lang='#####'/></xsl:template>"), Is.EqualTo("XTSE0020"));

    // ---- format-date, format-time, format-dateTime ----

    [TestCase("format-date(xs:date('2003-09-07'), '[Y]-[M01]-[D01]')", "2003-09-07")]
    [TestCase("format-date(xs:date('2003-09-07'), '[D1o] [MNn] [Y,2-2]')", "7th September 03")]
    [TestCase("format-date(xs:date('2003-09-07'), '[FNn], [MN,3-3]')", "Sunday, SEP")]
    [TestCase("format-date(xs:date('2003-09-07'), '[d]')", "250")]
    [TestCase("format-date(xs:date('2004-01-01'), '[W]')", "1")]
    [TestCase("format-date(xs:date('2004-01-01'), '[F01]')", "04")]
    [TestCase("format-date(xs:date('0001-01-01'), '[Y] [E]')", "1 AD")]
    [TestCase("format-time(xs:time('13:05:09.5'), '[H01]:[m]:[s].[f001]')", "13:05:09.500")]
    [TestCase("format-time(xs:time('13:05:09'), '[h]:[m01] [PN]')", "1:05 PM")]
    [TestCase("format-time(xs:time('00:05:09'), '[h]:[m01] [Pn]')", "12:05 am")]
    [TestCase("format-dateTime(xs:dateTime('2003-09-07T13:05:09'), '[Y0001]-[M01]-[D01]T[H01]:[m01]')", "2003-09-07T13:05")]
    [TestCase("format-dateTime(xs:dateTime('2003-09-07T13:05:09+05:30'), '[H01][m01][Z]')", "1305+05:30")]
    [TestCase("format-dateTime(xs:dateTime('2003-09-07T13:05:09+05:30'), '[H01][m01][z]')", "1305GMT+05:30")]
    [TestCase("format-dateTime(xs:dateTime('2003-09-07T13:05:09'), '[H01][Z]')", "13")]
    [TestCase("format-date(xs:date('2003-09-07'), '[[x]] [Y]')", "[x] 2003")]
    [TestCase("string(format-date((), '[Y]'))", "")]
    public void FormatDate_FormatsTheComponents(string expression, string expected) =>
        Assert.That(Root("<xsl:value-of select=\"" + expression + "\"/>"), Is.EqualTo(expected));

    [TestCase("format-date(xs:date('2003-09-07'), '[Y')", "XTDE1340")]
    [TestCase("format-date(xs:date('2003-09-07'), '[Q]')", "XTDE1340")]
    [TestCase("format-date(xs:date('2003-09-07'), 'Y]')", "XTDE1340")]
    [TestCase("format-date(xs:date('2003-09-07'), '[H]')", "XTDE1350")]
    [TestCase("format-time(xs:time('13:05:09'), '[Y]')", "XTDE1350")]
    [TestCase("format-date(xs:time('13:05:09'), '[D]')", "XPTY0004")]
    public void FormatDate_Errors(string expression, string code) =>
        Assert.That(ErrorOf("<xsl:template match='/'><xsl:value-of select=\"" + expression + "\"/></xsl:template>"), Is.EqualTo(code));
}
