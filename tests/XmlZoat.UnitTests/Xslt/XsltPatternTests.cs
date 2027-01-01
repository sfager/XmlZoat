using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>Which nodes match a pattern (XSLT 2.0 §5.5.3), checked against the same question asked as an XPath expression.</summary>
[TestFixture]
public class XsltPatternTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>";

    private const string Source =
        "<a x='1'><item id='1' k='y'><name>one</name><b>t1<!--c--></b></item><item id='2'><name>two</name></item>" +
        "<group k='y'><item id='3' k='y'><b><item id='4'><name>four</name></item></b></item><?pi d?></group><b>last</b></a>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Run(string declarations, string source = Source) =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    [TestCase("item")]
    [TestCase("*")]
    [TestCase("node()")]
    [TestCase("text()")]
    [TestCase("comment()")]
    [TestCase("processing-instruction()")]
    [TestCase("@*")]
    [TestCase("/")]
    [TestCase("/a")]
    [TestCase("/item")]
    [TestCase("a/item")]
    [TestCase("group/item/b")]
    [TestCase("a/b")]
    [TestCase("a/@x")]
    [TestCase("item/@id")]
    [TestCase("group//item")]
    [TestCase("group//name")]
    [TestCase("a//item//name")]
    [TestCase("group//@id")]
    [TestCase("//b")]
    [TestCase("//@k")]
    [TestCase("/a//b")]
    [TestCase("item[@k]")]
    [TestCase("item[name = 'two']")]
    [TestCase("item[@k]/name")]
    [TestCase("a[@x]/group[@k]/item[@k]//name")]
    [TestCase("group//item[name]")]
    [TestCase("item[1]")]
    [TestCase("item[2]")]
    [TestCase("item[last()]")]
    [TestCase("item[@k][1]")]
    [TestCase("item[1][@k]")]
    [TestCase("item[count(name)]")]
    [TestCase("item[position() gt 1]/name")]
    [TestCase("group//item[1]")]
    [TestCase("text()[1]")]
    [TestCase("a/item[$two]")]
    [TestCase("item[@id = $two]")]
    [TestCase("@id[. = '3']")]
    [TestCase("name[. = 'one' or ../@id = '4']")]
    [TestCase("b[/a/@x]")]
    [TestCase("document-node()/a", "self::document-node()/a")]
    [TestCase("group/descendant-or-self::node()")]
    public void Pattern_MatchesTheNodesThatItsEquivalentExpressionSelects(string pattern, string? expression = null)
    {
        // Arrange: "matched" is what apply-templates finds, "expected" is the definition of a match written as an expression.
        const string Nodes = "(/ | //node() | //@*)";
        string sheet =
            "<xsl:variable name='two' select='2'/>" +
            "<xsl:template name='main' match='/'><xsl:variable name='matched'><xsl:apply-templates select='" + Nodes + "' mode='m'/></xsl:variable>" +
            "<xsl:variable name='expected'><xsl:for-each select='" + Nodes + "'><xsl:variable name='n' select='.'/>" +
            "<xsl:if test=\"some $c in ancestor-or-self::node() satisfies (some $s in $c/(" + Escape(expression ?? pattern) + ") satisfies $s is $n)\">[<xsl:value-of select='generate-id()'/>]</xsl:if>" +
            "</xsl:for-each></xsl:variable><xsl:value-of select='$matched'/>|<xsl:value-of select='$expected'/></xsl:template>" +
            "<xsl:template match=\"" + Escape(pattern) + "\" mode='m' priority='2'>[<xsl:value-of select='generate-id()'/>]</xsl:template>" +
            "<xsl:template match='node()|@*|/' mode='m' priority='1'/>";

        // Act
        string[] result = Run(sheet).Split('|');

        // Assert
        Assert.That(result[0], Is.EqualTo(result[1]));
    }

    private static string Escape(string pattern) => pattern.Replace("'", "&apos;");

    [Test]
    public void Current_InAPredicateOfAnEarlierStep_IsTheNodeBeingMatched() =>
        Assert.That(
            Run(
                "<xsl:template match='/'><xsl:apply-templates select='//name'/></xsl:template>" +
                "<xsl:template match='name'/>" +
                "<xsl:template match='item[name = current()]/name' priority='2'>[<xsl:value-of select='.'/>]</xsl:template>" +
                "<xsl:template match='group[.//name = current()]//name' priority='3'>{<xsl:value-of select='.'/>}</xsl:template>"),
            Is.EqualTo("[one][two]{four}"));

    // A node with no parent matches the first step of a pattern, predicates and all (the child-or-top and attribute-or-top axes).
    [TestCase("item", "element()", "<item k='y'/>", true)]
    [TestCase("item[@k]", "element()", "<item k='y'/>", true)]
    [TestCase("item[@z]", "element()", "<item k='y'/>", false)]
    [TestCase("item[1]", "element()", "<item/>", true)]
    [TestCase("item[2]", "element()", "<item/>", false)]
    [TestCase("item[last()]", "element()", "<item/>", true)]
    [TestCase("a/item", "element()", "<item/>", false)]
    [TestCase("/item", "element()", "<item/>", false)]
    [TestCase("//item", "element()", "<item/>", false)]
    [TestCase("item[/x]", "element()", "<item/>", false)]
    [TestCase("item/sub", "element()", "<item><sub/></item>", false)]
    public void ParentlessElement_MatchesTheFirstStep(string pattern, string type, string content, bool matches)
    {
        // Arrange
        string sheet =
            "<xsl:template match='/'><xsl:variable name='v' as='" + type + "'>" + content + "</xsl:variable><xsl:apply-templates select='$v'/></xsl:template>" +
            "<xsl:template match='" + pattern + "' priority='2'>yes</xsl:template><xsl:template match='*'>no</xsl:template>";

        // Act
        string result = Run(sheet);

        // Assert
        Assert.That(result, Is.EqualTo(matches ? "yes" : "no"));
    }

    [TestCase("item/sub", "sub")]
    [TestCase("item//deep", "sub/deep")]
    [TestCase("item/@k", "@k")]
    public void ParentlessElement_BeginsAPatternOfSeveralSteps(string pattern, string path) =>
        Assert.That(
            Run(
                "<xsl:template match='/'><xsl:variable name='v' as='element()'><item k='y'><sub><deep/></sub></item></xsl:variable><xsl:apply-templates select='$v/" + path + "'/></xsl:template>" +
                "<xsl:template match='" + pattern + "' priority='2'>yes</xsl:template><xsl:template match='*|@*'>no</xsl:template>"),
            Is.EqualTo("yes"));

    [TestCase("@k[. = 'y']", "yes")]
    [TestCase("@k[2]", "no")]
    [TestCase("item/@k", "no")]
    public void ParentlessAttribute_MatchesTheFirstStep(string pattern, string expected) =>
        Assert.That(
            Run(
                "<xsl:template match='/'><xsl:variable name='v' as='attribute()'><xsl:attribute name='k'>y</xsl:attribute></xsl:variable><xsl:apply-templates select='$v'/></xsl:template>" +
                "<xsl:template match=\"" + Escape(pattern) + "\" priority='2'>yes</xsl:template><xsl:template match='@*'>no</xsl:template>"),
            Is.EqualTo(expected));
}
