using System;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.UnitTests.Trees;

[TestFixture]
public class TreeBuilderTests
{
    private static int Name(string local) => NamePool.Shared.Allocate(string.Empty, local);

    /// <summary>&lt;a x="1" y="2"&gt;t1&lt;b&gt;t2&lt;/b&gt;&lt;!--c--&gt;&lt;?pi d?&gt;t3&lt;/a&gt;</summary>
    private static TinyTree Sample()
    {
        var b = new TreeBuilder();
        b.StartDocument("urn:doc");
        b.StartElement(Name("a"), "", TypeCodes.Untyped);
        b.Namespace("p", "urn:p");
        b.Attribute(Name("x"), "", "1", TypeCodes.UntypedAtomic);
        b.Attribute(Name("y"), "", "2", TypeCodes.UntypedAtomic);
        b.Text("t1".AsSpan());
        b.StartElement(Name("b"), "", TypeCodes.Untyped);
        b.Text("t2".AsSpan());
        b.EndElement();
        b.Comment("c");
        b.ProcessingInstruction("pi", "d");
        b.Text("t3".AsSpan());
        b.EndElement();
        b.EndDocument();
        return b.Build();
    }

    [Test]
    public void Build_AssignsDocumentOrderAndDepth()
    {
        TinyTree t = Sample();

        // 0 doc, 1 a, 2 "t1", 3 b, 4 "t2", 5 comment, 6 pi, 7 "t3"
        Assert.Multiple(() =>
        {
            Assert.That(t.Count, Is.EqualTo(8));
            Assert.That(Enumerable.Range(0, 8).Select(i => t.Kind(i)), Is.EqualTo(new[]
            {
                NodeKind.Document, NodeKind.Element, NodeKind.Text, NodeKind.Element, NodeKind.Text,
                NodeKind.Comment, NodeKind.ProcessingInstruction, NodeKind.Text,
            }));
            Assert.That(Enumerable.Range(0, 8).Select(i => t.Depth(i)), Is.EqualTo(new[] { 0, 1, 2, 2, 3, 2, 2, 2 }));
        });
    }

    [Test]
    public void Links_GiveParentsSiblingsAndSubtrees()
    {
        TinyTree t = Sample();

        Assert.Multiple(() =>
        {
            Assert.That(Enumerable.Range(0, 8).Select(t.Parent), Is.EqualTo(new[] { -1, 0, 1, 1, 3, 1, 1, 1 }));
            Assert.That(t.NextSibling(2), Is.EqualTo(3));
            Assert.That(t.NextSibling(3), Is.EqualTo(5));
            Assert.That(t.NextSibling(7), Is.EqualTo(-1));
            Assert.That(t.FirstChild(1), Is.EqualTo(2));
            Assert.That(t.FirstChild(2), Is.EqualTo(-1));
            Assert.That(t.SubtreeEnd(3), Is.EqualTo(5));
            Assert.That(t.SubtreeEnd(1), Is.EqualTo(8));
        });
    }

    [Test]
    public void AttributesNamespacesAndContent_AreStored()
    {
        TinyTree t = Sample();

        IndexRange attrs = t.Attributes(1);
        int first = attrs.First, count = attrs.Count;
        IndexRange nsr = t.NamespaceBindings(1);
        int nsFirst = nsr.First, nsCount = nsr.Count;
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(2));
            Assert.That(t.AttValue[first + 1], Is.EqualTo("2"));
            Assert.That(t.Attributes(3).Count, Is.EqualTo(0));
            Assert.That(nsCount, Is.EqualTo(1));
            Assert.That(t.NsUri[nsFirst], Is.EqualTo("urn:p"));
            Assert.That(t.Content(5).ToString(), Is.EqualTo("c"));
            Assert.That(NamePool.Shared.GetLocalName(t.NameCode(6)), Is.EqualTo("pi"));
            Assert.That(t.DocumentUri, Is.EqualTo("urn:doc"));
        });
    }

    [Test]
    public void StringValue_ConcatenatesDescendantText()
    {
        TinyTree t = Sample();

        Assert.Multiple(() =>
        {
            Assert.That(t.StringValue(1), Is.EqualTo("t1t2t3"));
            Assert.That(t.StringValue(0), Is.EqualTo("t1t2t3"));
            Assert.That(t.StringValue(3), Is.EqualTo("t2"));
            Assert.That(t.StringValue(5), Is.EqualTo("c"));
        });
    }

    [Test]
    public void Text_AdjacentEventsMergeAndEmptyIsDropped()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("e"), "", TypeCodes.Untyped);
        b.Text("ab".AsSpan());
        b.Text(default);
        b.Text("cd".AsSpan());
        b.EndElement();

        TinyTree t = b.Build();

        Assert.Multiple(() =>
        {
            Assert.That(t.Count, Is.EqualTo(3));
            Assert.That(t.StringValue(2), Is.EqualTo("abcd"));
        });
    }

    [Test]
    public void Text_FlagsWhitespaceOnlyNodes()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("e"), "", TypeCodes.Untyped);
        b.Text(" \n".AsSpan());
        b.StartElement(Name("f"), "", TypeCodes.Untyped);
        b.EndElement();
        b.Text(" x ".AsSpan());
        b.EndElement();

        TinyTree t = b.Build();

        Assert.Multiple(() =>
        {
            Assert.That(t.IsWhitespaceText(2), Is.True);
            Assert.That(t.IsWhitespaceText(4), Is.False);
        });
    }

    [Test]
    public void Attribute_Duplicate_RaisesXQDY0025()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("e"), "", TypeCodes.Untyped);
        b.Attribute(Name("x"), "", "1", TypeCodes.UntypedAtomic);

        var ex = Assert.Throws<XmlZoatDynamicException>(() => b.Attribute(Name("x"), "", "2", TypeCodes.UntypedAtomic));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XQDY0025"));
    }

    [Test]
    public void Attribute_AfterContent_IsRejected()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("e"), "", TypeCodes.Untyped);
        b.Text("x".AsSpan());

        Assert.That(() => b.Attribute(Name("x"), "", "1", TypeCodes.UntypedAtomic), Throws.InvalidOperationException);
    }

    [Test]
    public void ImplicitDocument_AllowsSeveralTopLevelNodes()
    {
        var b = new TreeBuilder();
        b.Comment("one");
        b.StartElement(Name("e"), "", TypeCodes.Untyped);
        b.EndElement();
        b.Comment("two");

        TinyTree t = b.Build();

        Assert.That(Enumerable.Range(1, 3).Select(t.Parent), Is.All.EqualTo(0));
    }

    [Test]
    public void NodeItem_IdentityAndAccessors()
    {
        TinyTree t = Sample();
        NodeItem a = NodeItem.ForTreeNode(t, 1);
        NodeItem attr = NodeItem.ForAttribute(t, 1);

        Assert.Multiple(() =>
        {
            Assert.That(a, Is.EqualTo(NodeItem.ForTreeNode(t, 1)));
            Assert.That(a, Is.Not.EqualTo(NodeItem.ForTreeNode(Sample(), 1)));
            Assert.That(a.LocalName, Is.EqualTo("a"));
            Assert.That(attr.NodeKind, Is.EqualTo(NodeKind.Attribute));
            Assert.That(attr.GetStringValue(), Is.EqualTo("2"));
            Assert.That(attr.Parent, Is.EqualTo(a));
            Assert.That(NodeItem.Root(t).Parent, Is.Null);
            Assert.That(a.GetStringValue(), Is.EqualTo("t1t2t3"));
        });
    }
}
