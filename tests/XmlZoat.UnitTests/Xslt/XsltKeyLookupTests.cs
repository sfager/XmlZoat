using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>
/// <c>key()</c> returns the nodes with any of the values, each once and in document order (XSLT 2.0 §16.4), and the same nodes however
/// often it is called and whatever is done with an earlier result.
/// </summary>
[TestFixture]
public class XsltKeyLookupTests
{
    private const string Head =
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:f='urn:f' exclude-result-prefixes='xs f'>";

    private const string Items = "<r><i n='1' k='a' d='2020-01-01'/><i n='2' k='b' d='2021-01-01'/><i n='3' k='a' d='2020-01-01'/><i n='4' k='b' d='2020-01-01'/></r>";

    private const string ByK = "<xsl:key name='k' match='i' use='@k'/>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Run(string select, string declarations = ByK, string source = Items) =>
        XsltExecutable.Compile(Head + declarations + "<xsl:template match='/'><o><xsl:value-of select=\"" + select + "\" separator=' '/></o></xsl:template></xsl:stylesheet>")
            .CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string Wrapped(string value) => value.Length == 0 ? "<o/>" : "<o>" + value + "</o>";

    // ---- An earlier result, whatever was done with it, leaves the next one alone ----

    [TestCase("for $x in reverse(key('k','a')) return string($x/@n)", "3 1")]
    [TestCase("f:sorted(key('k','a'))", "3 1")]
    [TestCase("(key('k','b') | key('k','a'))/@n", "1 2 3 4")]
    [TestCase("for $x in remove(key('k','a'), 1) return string($x/@n)", "3")]
    [TestCase("for $x in insert-before(key('k','a'), 1, /r/i[4]) return string($x/@n)", "4 1 3")]
    [TestCase("for $x in f:same(key('k','a')) return string($x/@n)", "1 3")]
    [TestCase("for $x in reverse(f:same(key('k','a'))) return string($x/@n)", "3 1")]
    public void Lookup_AfterAnotherUsedItsResult_IsUnchanged(string first, string used) =>
        Assert.That(
            Run(
                "(" + first + ", '|', key('k','a')/@n)",
                ByK +
                "<xsl:function name='f:same'><xsl:param name='s'/><xsl:sequence select='$s'/></xsl:function>" +
                "<xsl:function name='f:sorted'><xsl:param name='s'/><xsl:for-each select='$s'><xsl:sort select='@n' order='descending'/><xsl:sequence select='string(@n)'/></xsl:for-each></xsl:function>"),
            Is.EqualTo(Wrapped(used + " | 1 3")));

    [TestCase("key('k','a')[1]/@n", "1")]
    [TestCase("key('k','a')[2]/@n", "3")]
    [TestCase("key('k','a')[3]/@n", "")]
    [TestCase("key('k','a')[last()]/@n", "3")]
    [TestCase("key('k','none')/@n", "")]
    [TestCase("key('k',())/@n", "")]
    [TestCase("key('k',('a','a'))/@n", "1 3")]
    [TestCase("key('k',('b','a'))/@n", "1 2 3 4")]
    [TestCase("key('k',('b','a'))[2]/@n", "2")]
    public void Lookup_ByValues_GivesEachNodeOnceInDocumentOrder(string select, string expected) =>
        Assert.That(Run(select), Is.EqualTo(Wrapped(expected)));

    // ---- What goes into the index ----

    [Test]
    public void NodeWithOneValueTwice_IsFoundOnce() =>
        Assert.That(Run("count(key('k','a'))", "<xsl:key name='k' match='i' use='(@k, @k)'/>"), Is.EqualTo(Wrapped("2")));

    [Test]
    public void DeclarationsThatOverlap_FindEachNodeOnceInDocumentOrder() =>
        Assert.That(
            Run(
                "for $x in key('k','a') return concat(name($x), $x/@n, $x/../@n)",
                "<xsl:key name='k' match='i' use='@k'/><xsl:key name='k' match='@k' use='.'/><xsl:key name='k' match='i[@n=1]' use='@k'/>"),
            Is.EqualTo(Wrapped("i1 k1 i3 k3")));

    [TestCase("i", "concat(@n, ' ')", "i")]
    [TestCase("r/i", "@k", "i i i i")]
    [TestCase("r//i", "@k", "i i i i")]
    [TestCase("/", "'x'", "")]
    [TestCase("r", "'x'", "r")]
    [TestCase("node()", "'x'", "r i i i i")]
    [TestCase("@*", "'x'", "n k d n k d n k d n k d")]
    [TestCase("*/@n", "'x'", "n n n n")]
    [TestCase("i[2] | @d[. = '2021-01-01']", "'x'", "i d")]
    public void PatternOfAnyShape_IndexesWhatItMatches(string match, string use, string names)
    {
        string value = match == "i" ? "'2 '" : match == "r/i" || match == "r//i" ? "('a','b')" : "'x'";

        string result = Run("for $x in key('p', " + value + ") return name($x)", "<xsl:key name='p' match=\"" + match + "\" use=\"" + use + "\"/>");

        Assert.That(result, Is.EqualTo(Wrapped(names)));
    }

    [Test]
    public void Lookup_BelowAnAttribute_LooksAtThatAttributeOnly() =>
        Assert.That(
            Run("count(key('p', 'a', /r/i[1]/@k)), count(key('p', 'b', /r/i[1]/@k))", "<xsl:key name='p' match='@k' use='.'/>"),
            Is.EqualTo(Wrapped("1 0")));

    // ---- Values of other types (XSLT 2.0 §16.3: compared with eq) ----

    [TestCase("1", "xs:integer(@n)", "1")]
    [TestCase("1.0", "xs:integer(@n)", "1")]
    [TestCase("1e0", "xs:integer(@n)", "1")]
    [TestCase("'1'", "xs:integer(@n)", "")]
    [TestCase("'1'", "string(@n)", "1")]
    [TestCase("1", "string(@n)", "")]
    [TestCase("number('x')", "number(@k)", "")]
    [TestCase("0", "xs:double(@n) * 0", "1 2 3 4")]
    [TestCase("-0.0e0", "xs:double(@n) * 0", "1 2 3 4")]
    [TestCase("0", "xs:double(@n) * -0.0e0", "1 2 3 4")]
    [TestCase("true()", "@k = 'a'", "1 3")]
    [TestCase("xs:date('2020-01-01')", "xs:date(@d)", "1 3 4")]
    public void Lookup_ByATypedValue(string value, string use, string expected) =>
        Assert.That(Run("key('k', " + value + ")/@n", "<xsl:key name='k' match='i' use=\"" + use + "\"/>"), Is.EqualTo(Wrapped(expected)));

    [Test]
    public void Lookup_UnderACaseBlindCollation_FindsEveryCase() =>
        Assert.That(
            Run("key('k', 'A')/@n", "<xsl:key name='k' match='i' use='@k' collation='http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive'/>"),
            Is.EqualTo(Wrapped("1 3")));

    // ---- Other trees ----

    [Test]
    public void Lookup_InATemporaryTree_AndInTheSource_AreSeparate() =>
        Assert.That(
            Run(
                "(for $t in $t return key('k','a',$t)/@n), '|', key('k','a')/@n",
                ByK + "<xsl:variable name='t'><r><i n='8' k='a'/><i n='9' k='a'/></r></xsl:variable>"),
            Is.EqualTo(Wrapped("8 9 | 1 3")));

    // ---- XSLT 1.0, where a filtered or counted key() is first checked to be a node-set (XPath 1.0 §3.3, §4.1) ----

    [TestCase("count(/r/i[generate-id() = generate-id(key('k', @k)[1])])", "2")]
    [TestCase("count(/r/i[count(. | key('k', @k)[1]) = 1])", "2")]
    [TestCase("concat(count(key('k','a')), ' ', sum(key('k','a')/@n), ' ', key('k','a')[2]/@n, ' ', key('k','a')/@n, ' ', count(key('k','a')))", "2 4 3 1 2")]
    [TestCase("concat(count(key('one','3')), ' ', key('one','3')[1]/@n, ' ', count(key('one','none')))", "1 3 0")]
    public void Xslt10_Lookup(string select, string expected)
    {
        string sheet = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>" + ByK +
            "<xsl:key name='one' match='i' use='@n'/><xsl:template match='/'><o><xsl:value-of select=\"" + select + "\"/></o></xsl:template></xsl:stylesheet>";

        string result = XsltExecutable.Compile(sheet).CreateTransformer().TransformToString(XdmDocument.Parse(Items), NoDeclaration);

        Assert.That(result, Is.EqualTo(Wrapped(expected)));
    }

    // ---- Grouping the Muenchian way ----

    [TestCase("/r/i[generate-id() = generate-id(key('k', @k)[1])]/@n")]
    [TestCase("/r/i[count(. | key('k', @k)[1]) = 1]/@n")]
    public void MuenchianGrouping_PicksTheFirstOfEachGroup(string select) =>
        Assert.That(Run(select), Is.EqualTo(Wrapped("1 2")));
}
