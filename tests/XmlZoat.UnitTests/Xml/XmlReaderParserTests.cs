using System;
using System.IO;
using System.Linq;
using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Xml;

[TestFixture]
public class XmlReaderParserTests
{
    private static NodeItem Root(string xml, XmlParseOptions? options = null) =>
        NodeItem.Root(XmlReaderParser.Load(xml, "urn:test:doc", options));

    private static NodeItem DocumentElement(NodeItem doc) =>
        NodeAxes.Select(doc, Axis.Child).First(n => n.NodeKind == NodeKind.Element);

    [Test]
    public void Load_BuildsElementsAttributesAndText()
    {
        NodeItem doc = Root("<a x='1' y='2'>hi<b/>there</a>");

        NodeItem a = DocumentElement(doc);
        Assert.Multiple(() =>
        {
            Assert.That(a.LocalName, Is.EqualTo("a"));
            Assert.That(NodeAxes.Select(a, Axis.Attribute).Select(n => n.LocalName + "=" + n.GetStringValue()), Is.EqualTo(new[] { "x=1", "y=2" }));
            Assert.That(NodeAxes.Select(a, Axis.Child).Select(n => n.NodeKind), Is.EqualTo(new[] { NodeKind.Text, NodeKind.Element, NodeKind.Text }));
            Assert.That(a.GetStringValue(), Is.EqualTo("hithere"));
            Assert.That(doc.Tree.DocumentUri, Is.EqualTo("urn:test:doc"));
        });
    }

    [Test]
    public void Load_SeparatesNamespaceDeclarationsFromAttributes()
    {
        NodeItem a = DocumentElement(Root("<p:a xmlns:p='urn:p' xmlns='urn:d' p:x='1' y='2'/>"));

        Assert.Multiple(() =>
        {
            Assert.That(a.NamespaceUri, Is.EqualTo("urn:p"));
            Assert.That(a.Prefix, Is.EqualTo("p"));
            Assert.That(NodeAxes.Select(a, Axis.Attribute).Select(n => n.NamespaceUri + "|" + n.LocalName), Is.EqualTo(new[] { "urn:p|x", "|y" }));
            Assert.That(NodeAxes.Select(a, Axis.Namespace).Where(n => n.LocalName != "xml").Select(n => n.LocalName + "=" + n.GetStringValue()), Is.EquivalentTo(new[] { "p=urn:p", "=urn:d" }));
        });
    }

    [Test]
    public void Load_KeepsCommentsAndProcessingInstructions_AndDropsTheXmlDeclaration()
    {
        NodeItem doc = Root("<?xml version='1.0'?><!--before--><?target some data?><a><!--in--></a>");

        var kinds = NodeAxes.Select(doc, Axis.Child).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(kinds.Select(n => n.NodeKind), Is.EqualTo(new[] { NodeKind.Comment, NodeKind.ProcessingInstruction, NodeKind.Element }));
            Assert.That(kinds[0].GetStringValue(), Is.EqualTo("before"));
            Assert.That(kinds[1].LocalName, Is.EqualTo("target"));
            Assert.That(kinds[1].GetStringValue(), Is.EqualTo("some data"));
        });
    }

    [Test]
    public void Load_MergesCdataAndExpandsReferences()
    {
        NodeItem a = DocumentElement(Root("<a>x&amp;y<![CDATA[<z>]]>&#65;&lt;</a>"));

        var children = NodeAxes.Select(a, Axis.Child).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(children, Has.Count.EqualTo(1), "adjacent text merges into one node");
            Assert.That(a.GetStringValue(), Is.EqualTo("x&y<z>A<"));
        });
    }

    [Test]
    public void Load_PreservesWhitespaceNodes()
    {
        NodeItem a = DocumentElement(Root("<a>\n  <b/>\n</a>"));

        var children = NodeAxes.Select(a, Axis.Child).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(children, Has.Count.EqualTo(3));
            Assert.That(a.Tree.IsWhitespaceText(children[0].Index), Is.True);
        });
    }

    [Test]
    public void Load_InternalEntities_AreExpanded()
    {
        NodeItem a = DocumentElement(Root("<!DOCTYPE a [<!ENTITY e 'value'>]><a>&e;</a>"));

        Assert.That(a.GetStringValue(), Is.EqualTo("value"));
    }

    [Test]
    public void Load_DtdAttributeTypes_AreAnnotated()
    {
        const string xml = "<!DOCTYPE a [<!ELEMENT a ANY><!ATTLIST a id ID #IMPLIED ref IDREF #IMPLIED refs IDREFS #IMPLIED n CDATA #IMPLIED>]>" +
                           "<a id='i1' ref='i1' refs='i1 i1' n='x'/>";

        NodeItem a = DocumentElement(Root(xml));

        var types = NodeAxes.Select(a, Axis.Attribute).ToDictionary(n => n.LocalName, n => n.TypeCode);
        Assert.Multiple(() =>
        {
            Assert.That(types["id"], Is.EqualTo(TypeCodes.ID));
            Assert.That(types["ref"], Is.EqualTo(TypeCodes.IDREF));
            Assert.That(types["refs"], Is.EqualTo(TypeCodes.IDREFS));
            Assert.That(types["n"], Is.EqualTo(TypeCodes.UntypedAtomic));
        });
    }

    [Test]
    public void Load_XmlId_IsTypedAsID()
    {
        NodeItem a = DocumentElement(Root("<a xml:id='k'/>"));

        NodeItem id = NodeAxes.Select(a, Axis.Attribute).Single();

        Assert.Multiple(() =>
        {
            Assert.That(id.NamespaceUri, Is.EqualTo(NamespaceUris.Xml));
            Assert.That(id.TypeCode, Is.EqualTo(TypeCodes.ID));
        });
    }

    [Test]
    public void Load_ElementsAndAttributesWithoutDtd_AreUntyped()
    {
        NodeItem a = DocumentElement(Root("<a b='1'/>"));

        Assert.Multiple(() =>
        {
            Assert.That(a.TypeCode, Is.EqualTo(TypeCodes.Untyped));
            Assert.That(NodeAxes.Select(a, Axis.Attribute).Single().TypeCode, Is.EqualTo(TypeCodes.UntypedAtomic));
        });
    }

    [Test]
    public void Load_ExternalEntity_IsNotResolved()
    {
        string secret = Path.Combine(Path.GetTempPath(), "xmlzoat-secret-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(secret, "SECRET");
        try
        {
            string xml = "<!DOCTYPE a [<!ENTITY e SYSTEM '" + new Uri(secret).AbsoluteUri + "'>]><a>&e;</a>";

            NodeItem doc = Root(xml, null);

            Assert.That(doc.GetStringValue(), Does.Not.Contain("SECRET"));
        }
        catch (XmlZoatDynamicException)
        {
            // Raising an error instead of silently dropping the entity is equally safe.
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Test]
    public void Load_EntityExpansionBomb_IsStopped()
    {
        string xml = "<!DOCTYPE a [<!ENTITY e0 'xxxxxxxxxxxxxxxxxxxx'>" +
                     string.Concat(Enumerable.Range(1, 8).Select(i => "<!ENTITY e" + i + " '&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";&e" + (i - 1) + ";'>")) +
                     "]><a>&e8;</a>";

        var ex = Assert.Throws<XmlZoatDynamicException>(() => Root(xml, new XmlParseOptions { MaxCharactersFromEntities = 10_000 }));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
    }

    [Test]
    public void Load_DtdProhibited_IsAnError()
    {
        var ex = Assert.Throws<XmlZoatDynamicException>(() => Root("<!DOCTYPE a><a/>", new XmlParseOptions { ProcessDtd = false }));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
    }

    [TestCase("<a>")]
    [TestCase("<a></b>")]
    [TestCase("<a x='1' x='2'/>")]
    [TestCase("<a/><b/>")]
    [TestCase("<a>&undefined;</a>")]
    [TestCase("<p:a/>")]
    public void Load_NotWellFormed_RaisesFODC0002WithLocation(string xml)
    {
        var ex = Assert.Throws<XmlZoatDynamicException>(() => Root(xml));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
            Assert.That(ex.Location, Is.Not.Null);
        });
    }

    [Test]
    public void Load_Stream_DetectsEncoding()
    {
        byte[] bytes = Encoding.GetEncoding("iso-8859-1").GetBytes("<?xml version='1.0' encoding='iso-8859-1'?><a>café</a>");

        TinyTree tree = XmlReaderParser.Load(new MemoryStream(bytes), "urn:s");

        Assert.That(NodeItem.Root(tree).GetStringValue(), Is.EqualTo("café"));
    }

    [Test]
    public void Load_Stream_HandlesUtf8Bom()
    {
        byte[] bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("<a>€</a>")).ToArray();

        TinyTree tree = XmlReaderParser.Load(new MemoryStream(bytes));

        Assert.That(NodeItem.Root(tree).GetStringValue(), Is.EqualTo("€"));
    }
}
