using System.Collections.Generic;
using XmlZoat.XQuery;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>
/// A sequence bound to a parameter or passed to a function may share its storage with the variable it came from
/// (XPath 2.0 §2.1: values do not change). Picking an item by position and converting to a declared type give what they always gave.
/// </summary>
[TestFixture]
public class XsltSequencePassingTests
{
    private const string Head =
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:f='urn:f' exclude-result-prefixes='xs f'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Xslt(string declarations, string body, string source = "<a/>") =>
        XsltExecutable.Compile(Head + declarations + "<xsl:template match='/'><o><xsl:value-of select='" + body + "' separator=','/></o></xsl:template></xsl:stylesheet>")
            .CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string XQuery(string query) =>
        XQueryExecutable.Compile(query).CreateEvaluator().SerializeToString(NoDeclaration);

    private static string Function(string body, string parameterType = "item()*") =>
        "<xsl:function name='f:g'><xsl:param name='s' as='" + parameterType + "'/>" + body + "</xsl:function>";

    // ---- A function that reorders its parameter leaves the caller's value alone ----

    [TestCase("<xsl:sequence select='reverse($s)'/>", "3,1,2")]
    [TestCase("<xsl:for-each select='$s'><xsl:sort select='.'/><xsl:sequence select='.'/></xsl:for-each>", "1,2,3")]
    [TestCase("<xsl:perform-sort select='$s'><xsl:sort select='.'/></xsl:perform-sort>", "1,2,3")]
    [TestCase("<xsl:sequence select='remove($s, 1)'/>", "1,3")]
    [TestCase("<xsl:sequence select='insert-before($s, 1, 9)'/>", "9,2,1,3")]
    [TestCase("<xsl:sequence select='$s'/>", "2,1,3")]
    public void Xslt_CallerSeesItsOwnSequenceAfterTheCall(string body, string returned)
    {
        const string Use = "<xsl:variable name='x' select='(2, 1, 3)'/>";

        Assert.That(Xslt(Use + Function(body), "(f:g($x), $x)"), Is.EqualTo("<o>" + returned + ",2,1,3</o>"));
    }

    [TestCase("reverse($s)", "3 1 2")]
    [TestCase("for $i in $s order by $i return $i", "1 2 3")]
    [TestCase("$s", "2 1 3")]
    public void XQuery_CallerSeesItsOwnSequenceAfterTheCall(string body, string returned) =>
        Assert.That(
            XQuery("declare function local:g($s as item()*) { " + body + " }; let $x := (2, 1, 3) return (local:g($x), $x)"),
            Is.EqualTo(returned + " 2 1 3"));

    [Test]
    public void LiteralSequencePassedToAFunction_IsTheSameOnEveryRun()
    {
        XsltExecutable executable = XsltExecutable.Compile(
            Head + Function("<xsl:sequence select='reverse($s)'/>") +
            "<xsl:template match='/'><o><xsl:value-of select='f:g((1, 2, 3))' separator=','/></o></xsl:template></xsl:stylesheet>");

        for (int run = 0; run < 3; run++)
        {
            Assert.That(executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"), NoDeclaration), Is.EqualTo("<o>3,2,1</o>"));
        }
    }

    // ---- Picking by position (XPath 2.0 §3.2.2) ----

    [TestCase("1", "a")]
    [TestCase("3", "c")]
    [TestCase("4", "")]
    [TestCase("0", "")]
    [TestCase("-1", "")]
    [TestCase("1.5", "")]
    [TestCase("2.0", "b")]
    [TestCase("number(\"x\")", "")]
    [TestCase("\"x\"", "a,b,c")]
    [TestCase("\"\"", "")]
    [TestCase("()", "")]
    [TestCase("/a", "a,b,c")]
    public void Predicate_HeldInAVariable_Selects(string value, string expected) =>
        Assert.That(
            Xslt("<xsl:variable name='s' select='(\"a\", \"b\", \"c\")'/><xsl:variable name='p' select='" + value.Replace("\"", "&quot;") + "'/>", "$s[$p]"),
            Is.EqualTo(expected.Length == 0 ? "<o/>" : "<o>" + expected + "</o>"));

    [TestCase("$s[$p][1]", "b")]
    [TestCase("$s[$p][2]", "")]
    [TestCase("$s[2][$p]", "")]
    [TestCase("$s[3][1]", "c")]
    public void Predicate_AfterAnother_SeesWhatItLeft(string expression, string expected) =>
        Assert.That(
            Xslt("<xsl:variable name='s' select='(\"a\", \"b\", \"c\")'/><xsl:variable name='p' select='2'/>", expression),
            Is.EqualTo(expected.Length == 0 ? "<o/>" : "<o>" + expected + "</o>"));

    [Test]
    public void Predicate_OfTwoNumbers_IsForg0006() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Xslt("<xsl:variable name='p' select='(1, 2)'/>", "(1, 2, 3)[$p]"))!.ErrorCode.LocalName,
            Is.EqualTo("FORG0006"));

    // ---- Conversion to the declared type (XSLT 2.0 §10.3.1) ----

    [TestCase("xs:integer*", "//n", "xs:integer", "1,2")]
    [TestCase("xs:double*", "(1, 2)", "xs:double", "1,2")]
    [TestCase("xs:integer*", "(1, 2)", "xs:integer", "1,2")]
    public void Argument_IsConvertedToTheDeclaredType(string declared, string argument, string type, string expected) =>
        Assert.That(
            Xslt(
                Function("<xsl:sequence select='for $i in $s return if ($i instance of " + type + ") then string($i) else \"wrong\"'/>", declared),
                "f:g(" + argument + ")",
                "<d><n>1</n><n>2</n></d>"),
            Is.EqualTo("<o>" + expected + "</o>"));

    [TestCase("element(n)*", "(//n, 1)")]
    [TestCase("element(n)*", "//m")]
    [TestCase("element(n)", "//n")]
    [TestCase("xs:integer*", "(1, \"a\")")]
    public void Argument_OfTheWrongTypeOrCount_IsXtte0790(string declared, string argument) =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Xslt(Function("<xsl:sequence select='count($s)'/>", declared), "f:g(" + argument + ")", "<d><n>1</n><n>2</n><m/></d>"))!.ErrorCode.LocalName,
            Is.EqualTo("XTTE0790"));

    // ---- Recursion that passes the sequence down ----

    [TestCase("element(item)*")]
    [TestCase("item()*")]
    public void Recursion_OverASequenceParameter_GivesTheSum(string declared)
    {
        const string Body =
            "<xsl:choose><xsl:when test='$at gt count($s)'><xsl:sequence select='$total'/></xsl:when>" +
            "<xsl:otherwise><xsl:sequence select='f:sum($s, $at + 1, $total + xs:integer($s[$at]))'/></xsl:otherwise></xsl:choose>";
        string declarations = "<xsl:function name='f:sum' as='xs:integer'><xsl:param name='s' as='" + declared + "'/><xsl:param name='at' as='xs:integer'/>" +
            "<xsl:param name='total' as='xs:integer'/>" + Body + "</xsl:function>";

        string result = Xslt(declarations, "f:sum(//item, 1, 0)", "<d>" + string.Concat(System.Linq.Enumerable.Repeat("<item>2</item>", 3000)) + "</d>");

        Assert.That(result, Is.EqualTo("<o>6000</o>"));
    }

    [Test]
    public void Recursion_WithAJoinOverItsParameter_ReadsTheRightSequence() =>
        Assert.That(
            XQuery(
                "declare function local:f($s as item()*, $d as xs:integer) { if ($d = 0) then () else " +
                "(count(for $t in $s where $t = 'a' return $t), local:f($s, $d - 1), local:f(($s, 'a'), 0), " +
                "count(for $t in ($s) where $t = 'a' return $t)) }; " +
                "local:f(('a','b','c','d','e','f','g','h'), 2), local:f(('a','a','c','d','e','f','g','h'), 1)"),
            Is.EqualTo("1 1 1 1 2 2"));
}
