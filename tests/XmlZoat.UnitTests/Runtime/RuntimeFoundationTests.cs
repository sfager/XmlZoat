using System;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Runtime;

[TestFixture]
public class RuntimeFoundationTests
{
    private static Item Str(string s) => StringValue.Of(s);

    private static NodeItem Doc(string xml) => NodeItem.Root(XmlReaderParser.Load(xml));

    [Test]
    public void Iterators_EmptySingletonArrayAndConcat()
    {
        var concat = new ConcatIterator(new[]
        {
            SequenceIterator.Empty,
            SequenceIterator.Of(Str("a")),
            SequenceIterator.Of(new[] { Str("b"), Str("c") }),
        });

        Assert.Multiple(() =>
        {
            Assert.That(SequenceIterator.Empty.MoveNext(), Is.False);
            Assert.That(SequenceIterator.Of(new[] { Str("x"), Str("y") }).KnownLength, Is.EqualTo(2));
            Assert.That(concat.ToArray().Select(i => i.GetStringValue()), Is.EqualTo(new[] { "a", "b", "c" }));
        });
    }

    [Test]
    public void Atomize_NodesAndAtomics()
    {
        NodeItem doc = Doc("<a x='1'>t<!--c--></a>");
        NodeItem a = NodeAxes.Select(doc, Axis.Child).First();
        NodeItem x = NodeAxes.Select(a, Axis.Attribute).First();
        NodeItem comment = NodeAxes.Select(a, Axis.Child).Last();

        Assert.Multiple(() =>
        {
            Assert.That(Sequences.Atomize(a).Type, Is.SameAs(BuiltInTypes.UntypedAtomic));
            Assert.That(Sequences.Atomize(a).GetStringValue(), Is.EqualTo("t"));
            Assert.That(Sequences.Atomize(x).Type, Is.SameAs(BuiltInTypes.UntypedAtomic));
            Assert.That(Sequences.Atomize(comment).Type, Is.SameAs(BuiltInTypes.String));
            Assert.That(Sequences.Atomize(Str("s")), Is.InstanceOf<StringValue>());
        });
    }

    [Test]
    public void Atomize_IdAttribute_GivesTypedString()
    {
        NodeItem doc = Doc("<a xml:id='k'/>");
        NodeItem id = NodeAxes.Select(NodeAxes.Select(doc, Axis.Child).First(), Axis.Attribute).First();

        Assert.That(Sequences.Atomize(id).Type, Is.SameAs(BuiltInTypes.ID));
    }

    [TestCase("", false)]
    [TestCase("x", true)]
    public void Ebv_Strings(string value, bool expected) =>
        Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(Str(value))), Is.EqualTo(expected));

    [Test]
    public void Ebv_EmptyNodesNumbersAndBooleans()
    {
        NodeItem doc = Doc("<a/>");
        Assert.Multiple(() =>
        {
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Empty), Is.False);
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(new Item[] { doc, doc })), Is.True, "a sequence starting with a node is true");
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(IntegerValue.Of(0))), Is.False);
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(IntegerValue.Of(7))), Is.True);
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(DoubleValue.Of(double.NaN))), Is.False);
            Assert.That(Sequences.EffectiveBooleanValue(SequenceIterator.Of(BooleanValue.False)), Is.False);
        });
    }

    [Test]
    public void Ebv_TwoAtomics_RaisesFORG0006()
    {
        var ex = Assert.Throws<XmlZoatDynamicException>(() =>
            Sequences.EffectiveBooleanValue(SequenceIterator.Of(new Item[] { IntegerValue.Of(1), IntegerValue.Of(2) })));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FORG0006"));
    }

    [Test]
    public void Ebv_DateValue_RaisesFORG0006()
    {
        AtomicValue date = AtomicCaster.CastString("2020-01-01", BuiltInTypes.Date, CastContext.Default);

        Assert.That(() => Sequences.EffectiveBooleanValue(SequenceIterator.Of(date)), Throws.InstanceOf<XmlZoat.XmlZoatException>());
    }

    [Test]
    public void DynamicContext_FocusIsAbsentUntilSet_AndSizeIsLazy()
    {
        var ctx = new DynamicContext();
        int calls = 0;

        Assert.That(() => ctx.ContextItem, Throws.InstanceOf<XmlZoat.XmlZoatException>());
        ctx.SetFocus(Str("x"), 2, -1, () => { calls++; return 5; });

        Assert.Multiple(() =>
        {
            Assert.That(ctx.Position, Is.EqualTo(2));
            Assert.That(calls, Is.EqualTo(0), "last() is not computed until used");
            Assert.That(ctx.Size, Is.EqualTo(5));
            Assert.That(ctx.Size, Is.EqualTo(5));
            Assert.That(calls, Is.EqualTo(1), "and is computed once");
        });
    }

    [Test]
    public void DynamicContext_SaveAndRestoreFocus()
    {
        var ctx = new DynamicContext();
        ctx.SetFocus(Str("outer"), 1, 1);
        DynamicContext.SavedFocus saved = ctx.SaveFocus();

        ctx.SetFocus(Str("inner"), 3, 9);
        ctx.RestoreFocus(saved);

        Assert.That(ctx.ContextItem.GetStringValue(), Is.EqualTo("outer"));
    }

    [Test]
    public void DynamicContext_DepthGuard_RaisesCatchableError()
    {
        var ctx = new DynamicContext { MaxDepth = 5 };
        void Recurse(int n)
        {
            using (ctx.EnterDepth())
            {
                Recurse(n + 1);
            }
        }

        var ex = Assert.Throws<XmlZoatDynamicException>(() => Recurse(0));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FOER0000"));
    }

    [Test]
    public void Expression_DefaultsDeriveFromIterate()
    {
        var one = new ConstantExpression(IntegerValue.Of(3));
        var ctx = new DynamicContext();

        Assert.Multiple(() =>
        {
            Assert.That(one.EvaluateItem(ctx)!.GetStringValue(), Is.EqualTo("3"));
            Assert.That(one.EffectiveBooleanValue(ctx), Is.True);
            Assert.That(ConstantExpression.Empty.EvaluateItem(ctx), Is.Null);
        });
    }

    [Test]
    public void Expression_Process_PushesNodesAndSpaceSeparatedAtomics()
    {
        var b = new TreeBuilder();
        var expr = new ConstantExpression(new Item[] { Str("a"), Str("b"), Doc("<e/>") });

        expr.Process(new DynamicContext(), b);
        TinyTree t = b.Build();

        Assert.That(NodeItem.Root(t).GetStringValue(), Is.EqualTo("a b"));
    }
}
