using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>
/// <c>xsl:number</c> keeps counts between calls (XSLT 2.0 §12.2). Numbering many nodes in one run gives what numbering each of them
/// in a run of its own gives, whatever the order.
/// </summary>
[TestFixture]
public class XsltNumberCountingTests
{
    private const string Source =
        "<doc><c n='1'><t>x</t><i k='a'/><i k='b'/><s><i k='a'/><j/></s><!--m--><i k='c'/></c>" +
        "<c n='2'><i k='b'/><h/><i k='a'/><s><c n='3'><i k='a'/></c><i k='b'/></s>y<j/></c><j/><i k='c'/>" +
        "<c n='4'><i k='a'/><s><i k='b'/><t>z</t><i k='a'/></s><j/><i k='b'/></c><s><i k='c'/><c n='5'><i k='a'/><i k='b'/></c></s></doc>";

    /// <summary>Elements that take a document past the size below which nothing is kept.</summary>
    private static readonly string Padding = "<pad>" + string.Concat(Enumerable.Repeat("<p/>", 40)) + "</pad>";

    private const string Nodes = "(//node() | //@*)";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Stylesheet(string body) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:param name='p' select='0'/>" + body + "</xsl:stylesheet>";

    private static string Run(XsltExecutable executable, int only, string source) =>
        executable.CreateTransformer().WithParameter(new XdmQName(string.Empty, "p"), new XdmValue(XdmAtomicValue.FromInt64(only)))
            .TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static int CountNodes() =>
        int.Parse(
            XsltExecutable.Compile(Stylesheet("<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select='count(" + Nodes + ")'/></xsl:template>"))
                .CreateTransformer().TransformToString(XdmDocument.Parse(Source)));

    /// <summary>Numbers every node (of <paramref name="order"/>), then one node per run, and compares.</summary>
    private static void AssertSameAsOneAtATime(string number, string order)
    {
        XsltExecutable executable = XsltExecutable.Compile(Stylesheet(
            "<xsl:template match='/'><o><xsl:for-each select='" + order + "'><xsl:if test='$p = 0 or $p = position()'>" +
            "<n><xsl:number " + number + "/></n></xsl:if></xsl:for-each></o></xsl:template>"));
        int count = CountNodes();

        string together = Run(executable, 0, Source);
        string apart = string.Concat(Enumerable.Range(1, count).Select(i => Inner(Run(executable, i, Source))));

        Assert.That(Inner(together), Is.EqualTo(apart));
    }

    private static string Inner(string result) => result.Substring("<o>".Length, result.Length - "<o></o>".Length);

    [TestCase("")]
    [TestCase("count='i'")]
    [TestCase("count='i|c'")]
    [TestCase("count='i' from='c'")]
    [TestCase("count='*' from='s'")]
    [TestCase("count='c' from='c'")]
    [TestCase("from='c'")]
    [TestCase("from='@k'")]
    [TestCase("count='@k|i'")]
    [TestCase("count='i[@k = \"a\"]'")]
    [TestCase("count='i[2]'")]
    [TestCase("count='i[string-length(@k) = 1]' from='c[@n]'")]
    [TestCase("count='text()|comment()'")]
    public void EveryLevelAndOrder_MatchesNumberingOneNodeAtATime(string patterns)
    {
        foreach (string level in new[] { "single", "multiple", "any" })
        {
            foreach (string order in new[] { Nodes, "reverse(" + Nodes + ")" })
            {
                AssertSameAsOneAtATime("level='" + level + "' " + patterns, order);
            }

            // A shuffled order: by name, which jumps back and forth over the document.
            AssertSameAsOneAtATime("level='" + level + "' " + patterns, "for $m in (\"i\", \"c\", \"t\", \"\", \"j\", \"s\", \"k\", \"n\", \"h\", \"doc\") return " + Nodes + "[name() = $m]");
        }
    }

    [Test]
    public void KnownNumbers_AreRight() =>
        Assert.That(
            Run(
                XsltExecutable.Compile(Stylesheet(
                    "<xsl:template match='/'><o><xsl:for-each select='//i'><n><xsl:number level='any'/>,<xsl:number/>,<xsl:number level='any' from='c'/></n></xsl:for-each></o></xsl:template>")),
                0,
                "<d><c><i/><i/></c><c><i/><x/><i/></c>" + Padding + "</d>"),
            Is.EqualTo("<o><n>1,1,1</n><n>2,2,2</n><n>3,1,1</n><n>4,2,2</n></o>"));

    [Test]
    public void TwoDocumentsAndTemporaryTrees_AreCountedSeparately() =>
        Assert.That(
            Run(
                XsltExecutable.Compile(Stylesheet(
                    "<xsl:variable name='other'><i/><i/><i/><xsl:for-each select='1 to 40'><p/></xsl:for-each></xsl:variable><xsl:template match='/'><o><xsl:for-each select='//i'>" +
                    "<xsl:variable name='at' select='position()'/><n><xsl:number level='any'/></n>" +
                    "<xsl:for-each select='$other/i[$at]'><m><xsl:number level='any'/><xsl:number/></m></xsl:for-each>" +
                    "<xsl:variable name='t'><i/><i/></xsl:variable><xsl:for-each select='$t/i'><t><xsl:number/></t></xsl:for-each>" +
                    "</xsl:for-each></o></xsl:template>")),
                0,
                "<d><i/><i/>" + Padding + "</d>"),
            Is.EqualTo("<o><n>1</n><m>11</m><t>1</t><t>2</t><n>2</n><m>22</m><t>1</t><t>2</t></o>"));

    [Test]
    public void PatternWithALocalVariable_FollowsItsValue() =>
        Assert.That(
            Run(
                XsltExecutable.Compile(Stylesheet(
                    "<xsl:template match='/'><o><xsl:for-each select='//i'><xsl:variable name='k' select='string(@k)'/>" +
                    "<n><xsl:number level='any' count='i[@k = $k]'/></n></xsl:for-each></o></xsl:template>")),
                0,
                "<d><i k='a'/><i k='b'/><i k='a'/><i k='b'/>" + Padding + "</d>"),
            Is.EqualTo("<o><n>1</n><n>1</n><n>2</n><n>2</n></o>"));

    /// <summary>An extension object that counts how often it is asked.</summary>
    public sealed class Asking
    {
        public int Times { get; private set; }

        public bool Ask()
        {
            Times++;
            return true;
        }
    }

    [Test]
    public void PatternWithAnExtensionFunction_IsTriedAgainEachTime()
    {
        var asking = new Asking();
        XsltExecutable executable = XsltExecutable.Compile(
            "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:e='urn:e' exclude-result-prefixes='e'>" +
            "<xsl:template match='/'><o><xsl:for-each select='//i'><n><xsl:number count='i[e:Ask()]'/></n></xsl:for-each></o></xsl:template></xsl:stylesheet>",
            new XsltOptions { ExtensionObjects = new Dictionary<string, object> { ["urn:e"] = asking } });

        string result = executable.CreateTransformer().TransformToString(XdmDocument.Parse("<d><i/><i/><i/><i/>" + Padding + "</d>"), NoDeclaration);

        Assert.That(result, Is.EqualTo("<o><n>1</n><n>2</n><n>3</n><n>4</n></o>"));

        // Each call tries its own node and every preceding sibling, 1 + 2 + 3 + 4 nodes, and a try asks twice. Kept counts would try
        // each sibling once.
        Assert.That(asking.Times, Is.EqualTo(20));
    }

    [Test]
    public void OneExecutable_NumbersDifferentDocumentsOnSeveralThreads()
    {
        XsltExecutable executable = XsltExecutable.Compile(Stylesheet(
            "<xsl:template match='/'><o><xsl:for-each select='//i'><xsl:number level='any'/>.<xsl:number/>/</xsl:for-each></o></xsl:template>"));

        Parallel.For(1, 40, size =>
        {
            string source = "<d>" + string.Concat(Enumerable.Repeat("<i/>", size)) + Padding + "</d>";
            string expected = "<o>" + string.Concat(Enumerable.Range(1, size).Select(i => i + "." + i + "/")) + "</o>";
            Assert.That(Run(executable, 0, source), Is.EqualTo(expected));
        });
    }
}
