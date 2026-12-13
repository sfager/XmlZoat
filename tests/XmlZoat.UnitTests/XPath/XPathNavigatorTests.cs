using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using XmlZoat.XPath;
using BclNavigator = System.Xml.XPath.XPathNavigator;
using BclNodeType = System.Xml.XPath.XPathNodeType;

namespace XmlZoat.UnitTests.XPath;

/// <summary>The XPath 1.0 public API (<c>XmlZoat.XPath</c>), checked against <c>System.Xml.XPath</c> where they should agree.</summary>
[TestFixture]
public class XPathNavigatorTests
{
    private const string Source =
        "<!-- top --><?target data?>" +
        "<lib xmlns:p=\"urn:p\" xml:lang=\"en\">" +
        "<book id=\"b1\" year=\"1999\" p:flag=\"y\"><title>Alpha</title><price>10.50</price></book>" +
        "<book id=\"b2\" year=\"2005\"><title>Beta</title><price>7</price></book>" +
        "<p:note>mixed <b>bold</b> text<!-- c --><?pi body?></p:note><empty/>" +
        "</lib>";

    private static XPathNavigator Open() => XPathDocument.Parse(Source).CreateNavigator();

    private static BclNavigator OpenBcl()
    {
        using var reader = XmlReader.Create(new StringReader(Source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return new System.Xml.XPath.XPathDocument(reader).CreateNavigator();
    }

    private static string KindOf(BclNodeType t) => t switch
    {
        BclNodeType.Whitespace or BclNodeType.SignificantWhitespace => "Text",
        _ => t.ToString(),
    };

    private static void Describe(StringBuilder sb, XPathNavigator n, int depth)
    {
        sb.Append(depth).Append(' ').Append(n.NodeType).Append(" '").Append(n.Name).Append("' {").Append(n.NamespaceURI).Append("} ")
            .Append(n.Prefix).Append(" =").Append(n.Value).Append(" c").Append(n.HasChildren).Append(" a").Append(n.HasAttributes).AppendLine();
        var namespaces = new List<string>();
        XPathNavigator ns = n.Clone();
        if (ns.MoveToFirstNamespace())
        {
            do
            {
                namespaces.Add(ns.Name + "=" + ns.Value);
            }
            while (ns.MoveToNextNamespace());
        }

        namespaces.Sort(string.CompareOrdinal);
        foreach (string s in namespaces)
        {
            sb.Append(depth + 1).Append(" ns ").AppendLine(s);
        }

        XPathNavigator a = n.Clone();
        if (a.MoveToFirstAttribute())
        {
            do
            {
                Describe(sb, a, depth + 1);
            }
            while (a.MoveToNextAttribute());
        }

        XPathNavigator c = n.Clone();
        if (c.MoveToFirstChild())
        {
            do
            {
                Describe(sb, c, depth + 1);
            }
            while (c.MoveToNext());
        }
    }

    private static void DescribeBcl(StringBuilder sb, BclNavigator n, int depth)
    {
        sb.Append(depth).Append(' ').Append(KindOf(n.NodeType)).Append(" '").Append(n.Name).Append("' {").Append(n.NamespaceURI).Append("} ")
            .Append(n.Prefix).Append(" =").Append(n.Value).Append(" c").Append(n.HasChildren).Append(" a").Append(n.HasAttributes).AppendLine();
        var namespaces = new List<string>();
        BclNavigator ns = n.Clone();
        if (ns.MoveToFirstNamespace())
        {
            do
            {
                namespaces.Add(ns.Name + "=" + ns.Value);
            }
            while (ns.MoveToNextNamespace());
        }

        namespaces.Sort(string.CompareOrdinal);
        foreach (string s in namespaces)
        {
            sb.Append(depth + 1).Append(" ns ").AppendLine(s);
        }

        BclNavigator a = n.Clone();
        if (a.MoveToFirstAttribute())
        {
            do
            {
                DescribeBcl(sb, a, depth + 1);
            }
            while (a.MoveToNextAttribute());
        }

        BclNavigator c = n.Clone();
        if (c.MoveToFirstChild())
        {
            do
            {
                DescribeBcl(sb, c, depth + 1);
            }
            while (c.MoveToNext());
        }
    }

    [Test]
    public void WalkingTheWholeTree_MatchesSystemXml()
    {
        var mine = new StringBuilder();
        var theirs = new StringBuilder();
        Describe(mine, Open(), 0);
        DescribeBcl(theirs, OpenBcl(), 0);
        Assert.That(mine.ToString(), Is.EqualTo(theirs.ToString()));
    }

    [TestCase("/lib/book")]
    [TestCase("//title")]
    [TestCase("//@id")]
    [TestCase("/lib/book[2]/preceding-sibling::*")]
    [TestCase("//book[price > 8]/title")]
    [TestCase("/lib/*/namespace::*")]
    [TestCase("//comment() | //processing-instruction()")]
    [TestCase("//nothing")]
    public void Select_ReturnsTheSameNodesAsSystemXml(string xpath)
    {
        XPathNodeIterator mine = Open().Select(xpath);
        System.Xml.XPath.XPathNodeIterator theirs = OpenBcl().Select(xpath);
        Assert.That(mine.Count, Is.EqualTo(theirs.Count));
        var a = new List<string>();
        foreach (XPathNavigator n in mine)
        {
            a.Add(n.NodeType + ":" + n.Name + "=" + n.Value);
        }

        var b = new List<string>();
        foreach (System.Xml.XPath.XPathNavigator n in theirs)
        {
            b.Add(KindOf(n.NodeType) + ":" + n.Name + "=" + n.Value);
        }

        Assert.That(a, Is.EqualTo(b));
    }

    [TestCase("count(//book)", 2d)]
    [TestCase("sum(//price)", 17.5d)]
    [TestCase("string(/lib/book[1]/title)", "Alpha")]
    [TestCase("boolean(//empty)", true)]
    [TestCase("not(//empty)", false)]
    public void Evaluate_ReturnsTheClrTypeOfTheResult(string xpath, object expected) =>
        Assert.That(Open().Evaluate(xpath), Is.EqualTo(expected));

    [Test]
    public void Evaluate_OfANodeSet_ReturnsAnIterator() =>
        Assert.That(Open().Evaluate("//book"), Is.InstanceOf<XPathNodeIterator>().With.Property("Count").EqualTo(2));

    [Test]
    public void Select_ResolvesPrefixesWithTheGivenNamespaces()
    {
        var manager = new XmlNamespaceManager(new NameTable());
        manager.AddNamespace("q", "urn:p");
        XPathNavigator note = Open().SelectSingleNode("/lib/q:note", manager)!;
        Assert.That(note.LocalName, Is.EqualTo("note"));
        Assert.That(note.Prefix, Is.EqualTo("p"));
        Assert.That(note.NamespaceURI, Is.EqualTo("urn:p"));
    }

    [Test]
    public void Select_WithAnUnboundPrefix_Throws() =>
        Assert.That(() => Open().Select("/lib/zz:note"), Throws.InstanceOf<XmlZoatException>());

    [Test]
    public void Select_OfANonNodeSet_Throws() =>
        Assert.That(() => Open().Select("1 + 1"), Throws.InstanceOf<XmlZoatException>());

    [Test]
    public void Select_RejectsXPath20Syntax() =>
        Assert.That(() => Open().Select("for $i in //book return $i"), Throws.InstanceOf<XmlZoatException>());

    [Test]
    public void Select_IsRelativeToTheCurrentNode()
    {
        XPathNavigator book = Open().SelectSingleNode("/lib/book[2]")!;
        Assert.That(book.SelectSingleNode("title")!.Value, Is.EqualTo("Beta"));
        Assert.That(book.Evaluate("string(@id)"), Is.EqualTo("b2"));
        Assert.That(book.SelectSingleNode("/lib/book[1]/title")!.Value, Is.EqualTo("Alpha"));
    }

    [Test]
    public void Navigation_MovesInAllDirections()
    {
        XPathNavigator n = Open();
        Assert.That(n.NodeType, Is.EqualTo(XPathNodeType.Root));
        Assert.That(n.MoveToParent(), Is.False);
        Assert.That(n.MoveToFirstChild(), Is.True);
        Assert.That(n.NodeType, Is.EqualTo(XPathNodeType.Comment));
        Assert.That(n.MoveToNext(), Is.True);
        Assert.That(n.NodeType, Is.EqualTo(XPathNodeType.ProcessingInstruction));
        Assert.That(n.Name, Is.EqualTo("target"));
        Assert.That(n.MoveToNext(), Is.True);
        Assert.That(n.Name, Is.EqualTo("lib"));
        Assert.That(n.MoveToNext(), Is.False);
        Assert.That(n.MoveToPrevious(), Is.True);
        Assert.That(n.MoveToFirst(), Is.True);
        Assert.That(n.NodeType, Is.EqualTo(XPathNodeType.Comment));
        n.MoveToRoot();
        Assert.That(n.MoveToFirstAttribute(), Is.False);
    }

    [Test]
    public void Attributes_CanBeFoundByNameAndWalked()
    {
        XPathNavigator book = Open().SelectSingleNode("/lib/book")!;
        Assert.That(book.GetAttribute("year", string.Empty), Is.EqualTo("1999"));
        Assert.That(book.GetAttribute("flag", "urn:p"), Is.EqualTo("y"));
        Assert.That(book.GetAttribute("missing", string.Empty), Is.Empty);
        Assert.That(book.MoveToAttribute("year", string.Empty), Is.True);
        Assert.That(book.MoveToParent(), Is.True);
        Assert.That(book.LocalName, Is.EqualTo("book"));
        Assert.That(book.IsEmptyElement, Is.False);
        Assert.That(Open().SelectSingleNode("//empty")!.IsEmptyElement, Is.True);
    }

    [Test]
    public void ComparePosition_FollowsDocumentOrder()
    {
        XPathNavigator doc = Open();
        XPathNavigator first = doc.SelectSingleNode("/lib/book[1]")!;
        XPathNavigator attribute = doc.SelectSingleNode("/lib/book[1]/@id")!;
        XPathNavigator second = doc.SelectSingleNode("/lib/book[2]")!;
        Assert.That(first.ComparePosition(second), Is.EqualTo(XmlNodeOrder.Before));
        Assert.That(second.ComparePosition(first), Is.EqualTo(XmlNodeOrder.After));
        Assert.That(first.ComparePosition(first.Clone()), Is.EqualTo(XmlNodeOrder.Same));
        Assert.That(first.ComparePosition(attribute), Is.EqualTo(XmlNodeOrder.Before));
        Assert.That(attribute.ComparePosition(second), Is.EqualTo(XmlNodeOrder.Before));
        Assert.That(first.ComparePosition(XPathDocument.Parse("<x/>").CreateNavigator()), Is.EqualTo(XmlNodeOrder.Unknown));
        Assert.That(first.IsSamePosition(first.Clone()), Is.True);
        Assert.That(first.IsSamePosition(second), Is.False);
    }

    [Test]
    public void Clone_IsIndependent()
    {
        XPathNavigator a = Open();
        XPathNavigator b = a.Clone();
        b.MoveToFirstChild();
        Assert.That(a.NodeType, Is.EqualTo(XPathNodeType.Root));
        Assert.That(a.MoveTo(b), Is.True);
        Assert.That(a.IsSamePosition(b), Is.True);
    }

    [Test]
    public void Expression_IsCompiledOnceAndReused()
    {
        XPathExpression expression = XPathExpression.Compile("count(//book)");
        Assert.That(expression.ReturnType, Is.EqualTo(XPathResultType.Number));
        Assert.That(XPathExpression.Compile("//book").ReturnType, Is.EqualTo(XPathResultType.NodeSet));
        Assert.That(XPathExpression.Compile("string(1)").ReturnType, Is.EqualTo(XPathResultType.String));
        Assert.That(XPathExpression.Compile("1 = 1").ReturnType, Is.EqualTo(XPathResultType.Boolean));
        Assert.That(Open().Evaluate(expression), Is.EqualTo(2d));
        Assert.That(XPathDocument.Parse("<a><book/></a>").CreateNavigator().Evaluate(expression), Is.EqualTo(1d));
        Assert.That(expression.ToString(), Is.EqualTo("count(//book)"));
    }

    [Test]
    public void Iterator_TracksPositionAndClones()
    {
        XPathNodeIterator it = Open().Select("//book");
        Assert.That(it.CurrentPosition, Is.EqualTo(0));
        Assert.That(() => it.Current, Throws.InvalidOperationException);
        Assert.That(it.MoveNext(), Is.True);
        Assert.That(it.CurrentPosition, Is.EqualTo(1));
        XPathNodeIterator copy = it.Clone();
        Assert.That(it.MoveNext(), Is.True);
        Assert.That(it.MoveNext(), Is.False);
        Assert.That(copy.CurrentPosition, Is.EqualTo(1));
        Assert.That(copy.Current.GetAttribute("id", string.Empty), Is.EqualTo("b1"));
    }

    [Test]
    public void Documents_CanBeLoadedFromReadersAndStreams()
    {
        using var reader = XmlReader.Create(new StringReader("<a><b/></a>"));
        Assert.That(new XPathDocument(reader).CreateNavigator().Evaluate("count(//b)"), Is.EqualTo(1d));
        Assert.That(new XPathDocument(new StringReader("<a/>")).CreateNavigator().Evaluate("count(/a)"), Is.EqualTo(1d));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<a><b/><b/></a>"));
        Assert.That(new XPathDocument(stream).CreateNavigator().Evaluate("count(//b)"), Is.EqualTo(2d));
    }

    [Test]
    public void Documents_RejectNullAndMalformedInput()
    {
        Assert.That(() => XPathDocument.Parse(null!), Throws.ArgumentNullException);
        Assert.That(() => XPathDocument.Parse("<a>"), Throws.InstanceOf<System.Exception>());
    }

    [Test]
    public void Documents_DoNotReadExternalEntities()
    {
        string xml = "<!DOCTYPE a [<!ENTITY e SYSTEM \"file:///does-not-exist.txt\">]><a>&e;</a>";
        Assert.That(XPathDocument.Parse(xml).CreateNavigator().Evaluate("string(/a)"), Is.Empty);
    }

    [Test]
    public void ConcurrentQueries_OnOneDocument_AreSafe()
    {
        XPathDocument document = XPathDocument.Parse(Source);
        XPathExpression expression = XPathExpression.Compile("count(//book)");
        var results = new double[8];
        System.Threading.Tasks.Parallel.For(0, results.Length, i =>
        {
            for (int k = 0; k < 200; k++)
            {
                results[i] = (double)document.CreateNavigator().Evaluate(expression);
            }
        });
        Assert.That(results, Is.All.EqualTo(2d));
    }
}
