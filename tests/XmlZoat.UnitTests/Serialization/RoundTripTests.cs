using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Serialization;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Serialization;

[TestFixture]
public class RoundTripTests
{
    private static NodeItem Parse(string xml) => NodeItem.Root(XmlReaderParser.Load(xml));

    private static string Serialize(NodeItem node, bool omitDeclaration = true) =>
        Serializer.ToString(node, new SerializationOptions { OmitXmlDeclaration = omitDeclaration });

    /// <summary>A canonical description of a subtree: kinds, expanded names, attributes (sorted), text and children.</summary>
    private static string Describe(NodeItem node, bool includeNamespaces)
    {
        var sb = new StringBuilder();
        DescribeInto(node, includeNamespaces, sb);
        return sb.ToString();
    }

    private static void DescribeInto(NodeItem n, bool includeNamespaces, StringBuilder sb)
    {
        switch (n.NodeKind)
        {
            case NodeKind.Document:
                sb.Append("doc(");
                break;
            case NodeKind.Element:
                sb.Append("el{").Append(n.NamespaceUri).Append('}').Append(n.LocalName).Append('[');
                foreach (NodeItem a in NodeAxes.Select(n, Axis.Attribute).OrderBy(a => a.NamespaceUri + "|" + a.LocalName, StringComparer.Ordinal))
                {
                    sb.Append('@').Append(a.NamespaceUri).Append('|').Append(a.LocalName).Append('=').Append(a.GetStringValue()).Append(';');
                }

                if (includeNamespaces)
                {
                    foreach (NodeItem ns in NodeAxes.Select(n, Axis.Namespace).OrderBy(x => x.LocalName, StringComparer.Ordinal))
                    {
                        sb.Append('#').Append(ns.LocalName).Append('=').Append(ns.GetStringValue()).Append(';');
                    }
                }

                sb.Append("](");
                break;
            case NodeKind.Text:
                sb.Append("text:").Append(n.GetStringValue().Replace("\n", "\\n"));
                return;
            case NodeKind.Comment:
                sb.Append("comment:").Append(n.GetStringValue());
                return;
            case NodeKind.ProcessingInstruction:
                sb.Append("pi:").Append(n.LocalName).Append(' ').Append(n.GetStringValue());
                return;
        }

        foreach (NodeItem child in NodeAxes.Select(n, Axis.Child))
        {
            DescribeInto(child, includeNamespaces, sb);
            sb.Append(',');
        }

        sb.Append(')');
    }

    [TestCase("<a/>", "<a/>")]
    [TestCase("<a x=\"1\" y=\"2\"><b/>text</a>", "<a x=\"1\" y=\"2\"><b/>text</a>")]
    [TestCase("<a>&amp;&lt;&gt;&#65;</a>", "<a>&amp;&lt;&gt;A</a>")]
    [TestCase("<a x='say &quot;hi&quot;&#10;&#9;'/>", "<a x=\"say &quot;hi&quot;&#xA;&#x9;\"/>")]
    [TestCase("<a><![CDATA[<raw & text>]]></a>", "<a>&lt;raw &amp; text&gt;</a>")]
    [TestCase("<a><!--c--><?pi some data?><?empty?></a>", "<a><!--c--><?pi some data?><?empty?></a>")]
    [TestCase("<p:a xmlns:p=\"urn:p\" p:x=\"1\"><p:b/></p:a>", "<p:a xmlns:p=\"urn:p\" p:x=\"1\"><p:b/></p:a>")]
    [TestCase("<a xmlns=\"urn:d\"><b xmlns=\"\"/></a>", "<a xmlns=\"urn:d\"><b xmlns=\"\"/></a>")]
    [TestCase("<!--top--><a/><?pi x?>", "<!--top--><a/><?pi x?>")]
    public void Serialize_IsFaithfulForParsedDocuments(string input, string expected)
    {
        Assert.That(Serialize(Parse(input)), Is.EqualTo(expected));
    }

    [Test]
    public void Serialize_CarriageReturnInText_SurvivesReparsing()
    {
        var b = new TreeBuilder();
        b.StartElement(NamePool.Shared.Allocate(string.Empty, "a"), "", TypeCodes.Untyped);
        b.Text("x\ry".AsSpan());
        b.EndElement();
        NodeItem original = NodeItem.Root(b.Build());

        string xml = Serialize(original);

        Assert.Multiple(() =>
        {
            Assert.That(xml, Is.EqualTo("<a>x&#xD;y</a>"));
            Assert.That(Parse(xml).GetStringValue(), Is.EqualTo("x\ry"));
        });
    }

    [Test]
    public void Serialize_WritesTheXmlDeclarationUnlessOmitted()
    {
        NodeItem doc = Parse("<a/>");

        Assert.Multiple(() =>
        {
            Assert.That(Serialize(doc, omitDeclaration: false), Is.EqualTo("<?xml version=\"1.0\" encoding=\"UTF-8\"?><a/>"));
            Assert.That(Serialize(doc, omitDeclaration: true), Is.EqualTo("<a/>"));
        });
    }

    [Test]
    public void Serialize_SubtreeOfAnElement()
    {
        NodeItem doc = Parse("<r><a x='1'><b/></a><c/></r>");
        NodeItem a = NodeAxes.Select(NodeAxes.Select(doc, Axis.Child).First(), Axis.Child).First();

        Assert.That(Serialize(a), Is.EqualTo("<a x=\"1\"><b/></a>"));
    }

    [Test]
    public void Serialize_NamespaceFixup_DeclaresUndeclaredPrefixes()
    {
        var b = new TreeBuilder();
        int a = NamePool.Shared.Allocate("urn:x", "a");
        int attr = NamePool.Shared.Allocate("urn:y", "att");
        b.StartElement(a, "", TypeCodes.Untyped);
        b.Attribute(attr, "", "v", TypeCodes.UntypedAtomic);
        b.StartElement(NamePool.Shared.Allocate(string.Empty, "plain"), "", TypeCodes.Untyped);
        b.EndElement();
        b.EndElement();
        NodeItem doc = NodeItem.Root(b.Build());

        string xml = Serialize(doc);

        Assert.Multiple(() =>
        {
            Assert.That(xml, Is.EqualTo("<a xmlns=\"urn:x\" xmlns:ns1=\"urn:y\" ns1:att=\"v\"><plain xmlns=\"\"/></a>"));
            Assert.That(Describe(Parse(xml), false), Is.EqualTo(Describe(doc, false)));
        });
    }

    [Test]
    public void TextMethod_WritesOnlyTextContent()
    {
        NodeItem doc = Parse("<a>one<b>two</b><!--no--><?no?>three</a>");

        string text = Serializer.ToString(doc, new SerializationOptions { Method = "text" });

        Assert.That(text, Is.EqualTo("onetwothree"));
    }

    [Test]
    public void UnknownMethod_RaisesSEPM0016()
    {
        var ex = Assert.Throws<XmlZoatSerializationException>(() => Serializer.ToString(Parse("<a/>"), new SerializationOptions { Method = "json" }));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("SEPM0016"));
    }

    [TestCase("<a/>")]
    [TestCase("<a x='1' y='&lt;&amp;&quot;'>mixed <b>content</b> &amp; more<!-- c --><?p d?></a>")]
    [TestCase("<?xml version='1.0'?><!DOCTYPE a [<!ENTITY e 'ent'>]><a>&e;</a>")]
    [TestCase("<a xmlns='urn:d' xmlns:p='urn:p'><p:b p:x='1' y='2'><c xmlns=''/></p:b></a>")]
    [TestCase("<a xml:lang='en' xml:space='preserve'>  <b/>  </a>")]
    [TestCase("<a>é€\U0001F600</a>")]
    [TestCase("<a>\n  <b>\n    <c/>\n  </b>\n</a>")]
    public void RoundTrip_ParsedDocumentsAreUnchanged(string xml)
    {
        NodeItem first = Parse(xml);

        NodeItem second = Parse(Serialize(first));

        Assert.That(Describe(second, includeNamespaces: true), Is.EqualTo(Describe(first, includeNamespaces: true)));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(9)]
    [TestCase(10)]
    public void RoundTrip_RandomTrees(int seed)
    {
        NodeItem original = NodeItem.Root(RandomTree(seed, 150));

        string xml = Serialize(original);
        NodeItem reparsed = Parse(xml);

        Assert.Multiple(() =>
        {
            Assert.That(Describe(reparsed, includeNamespaces: false), Is.EqualTo(Describe(original, includeNamespaces: false)));

            // Serializing is idempotent: the second pass reproduces the first exactly.
            Assert.That(Serialize(reparsed), Is.EqualTo(xml));
        });
    }

    private static TinyTree RandomTree(int seed, int maxNodes)
    {
        var rnd = new Random(seed);
        string[] uris = { string.Empty, "urn:a", "urn:b" };
        string[] prefixes = { "p", "q" };
        string[] texts = { "plain", "a & b", "<tag>", "line\nbreak", " spaced ", "quote\"s", "é中" };
        var b = new TreeBuilder();
        var open = new Stack<bool>();
        b.StartDocument(null);
        bool lastWasText = false;
        int created = 0;
        void Start()
        {
            string uri = uris[rnd.Next(uris.Length)];
            string prefix = uri.Length == 0 ? string.Empty : rnd.Next(3) == 0 ? string.Empty : prefixes[rnd.Next(prefixes.Length)];
            b.StartElement(NamePool.Shared.Allocate(uri, "e" + rnd.Next(4)), prefix, TypeCodes.Untyped);
            int attributes = rnd.Next(3);
            for (int i = 0; i < attributes; i++)
            {
                string au = rnd.Next(3) == 0 ? "urn:a" : string.Empty;
                try
                {
                    b.Attribute(NamePool.Shared.Allocate(au, "x" + i), au.Length == 0 ? string.Empty : "p", texts[rnd.Next(texts.Length)], TypeCodes.UntypedAtomic);
                }
                catch (XmlZoatDynamicException)
                {
                }
            }

            open.Push(true);
            lastWasText = false;
            created++;
        }

        Start();
        while (created < maxNodes)
        {
            int roll = rnd.Next(10);
            if (roll < 4)
            {
                Start();
            }
            else if (roll < 6 && open.Count > 1)
            {
                b.EndElement();
                open.Pop();
                lastWasText = false;
            }
            else if (roll < 9)
            {
                if (!lastWasText)
                {
                    b.Text(texts[rnd.Next(texts.Length)].AsSpan());
                    lastWasText = true;
                    created++;
                }
            }
            else
            {
                b.Comment("note");
                lastWasText = false;
                created++;
            }
        }

        while (open.Count > 0)
        {
            b.EndElement();
            open.Pop();
        }

        b.EndDocument();
        return b.Build();
    }
}
