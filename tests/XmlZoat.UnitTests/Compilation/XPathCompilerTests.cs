using System;
using System.Linq;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class XPathCompilerTests
{
    private const string Doc = "<r><a id=\"1\"><b>x</b></a><a id=\"2\"><b>y</b><c/></a></r>";

    /// <summary>position() and last() stand in for the F&amp;O context functions until the function library lands.</summary>
    private sealed class PositionFunction : Expression
    {
        public override SequenceType StaticType => SequenceType.Integer;

        protected override Dependencies LocalDependencies => Dependencies.Position;

        public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(IntegerValue.Of(context.Position));
    }

    private sealed class LastFunction : Expression
    {
        public override SequenceType StaticType => SequenceType.Integer;

        protected override Dependencies LocalDependencies => Dependencies.Last;

        public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(IntegerValue.Of(context.Size));
    }

    private static StaticContext NewContext(LanguageLevel level = LanguageLevel.XPath20)
    {
        var sc = new StaticContext { Level = level };
        sc.Functions.Register(new FunctionDefinition(new XdmQName(NamespaceUris.Fn, "position"), 0, 0, LanguageLevel.XPath10, (_, _) => new PositionFunction()));
        sc.Functions.Register(new FunctionDefinition(new XdmQName(NamespaceUris.Fn, "last"), 0, 0, LanguageLevel.XPath10, (_, _) => new LastFunction()));
        return sc;
    }

    private static string Render(Item item) => item switch
    {
        NodeItem { NodeKind: NodeKind.Element } n => n.LocalName + "=" + n.GetStringValue(),
        NodeItem { NodeKind: NodeKind.Attribute } n => "@" + n.LocalName + "=" + n.GetStringValue(),
        NodeItem { NodeKind: NodeKind.Document } => "#doc",
        NodeItem { NodeKind: NodeKind.Text } n => "text:" + n.GetStringValue(),
        NodeItem => "node",
        _ => item.GetStringValue(),
    };

    private static string Run(string expression, string? xml = Doc, bool focusOnRoot = false, StaticContext? sc = null)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, sc ?? NewContext());
        DynamicContext ctx = compiled.CreateDynamicContext();
        if (xml is not null)
        {
            NodeItem doc = NodeItem.Root(XmlReaderParser.Load(xml));
            NodeItem focus = focusOnRoot ? NodeAxes.Select(doc, Axis.Child).First() : doc;
            ctx.SetFocus(focus, 1, 1);
        }

        return string.Join(" ", compiled.Evaluate(ctx).Select(Render));
    }

    [TestCase("1 to 5", "1 2 3 4 5")]
    [TestCase("5 to 1", "")]
    [TestCase("()", "")]
    [TestCase("(1, 2, (3, 4), ())", "1 2 3 4")]
    [TestCase("if (1 = 1) then 'y' else 'n'", "y")]
    [TestCase("if (()) then 'y' else 'n'", "n")]
    [TestCase("1 = 1 and 2 = 3", "false")]
    [TestCase("1 = 2 or 'a' = 'a'", "true")]
    [TestCase("some $x in (1, 2, 3) satisfies $x = 2", "true")]
    [TestCase("every $x in (1, 2, 3) satisfies $x = 2", "false")]
    [TestCase("some $x in () satisfies $x = 2", "false")]
    [TestCase("every $x in () satisfies $x = 2", "true")]
    [TestCase("for $x in (1, 2), $y in (10, 20) return ($x, $y)", "1 10 1 20 2 10 2 20")]
    [TestCase("for $x in 1 to 3 return for $y in ($x to 3) return $y", "1 2 3 2 3 3")]
    [TestCase("(for $a in (1, 2) return $a) = (for $b in (2, 3) return $b)", "true")]
    [TestCase("(1, 2, 3)[2]", "2")]
    [TestCase("(1 to 10)[. = 3 or . = 5]", "3 5")]
    [TestCase("(1 to 5)[position() = last()]", "5")]
    [TestCase("(10, 20, 30)[position() = 2]", "20")]
    public void Evaluate_CoreExpressions(string expression, string expected)
    {
        Assert.That(Run(expression, xml: null), Is.EqualTo(expected));
    }

    [TestCase("(1, 2) = (2, 3)", "true")]
    [TestCase("(1, 2) = (3, 4)", "false")]
    [TestCase("() = (1, 2)", "false")]
    [TestCase("(1, 2) != (1, 2)", "true")]
    [TestCase("'a' lt 'b'", "true")]
    [TestCase("1 eq 1.0", "true")]
    [TestCase("() eq 1", "")]
    [TestCase("1 lt 2 and 'b' gt 'a'", "true")]
    [TestCase("xs:integer('7') = 7", "true")]
    [TestCase("xs:double('NaN') = xs:double('NaN')", "false")]
    [TestCase("xs:double('NaN') != xs:double('NaN')", "true")]
    public void Evaluate_Comparisons(string expression, string expected)
    {
        Assert.That(Run(expression, xml: null), Is.EqualTo(expected));
    }

    [TestCase("/r/a/b", "b=x b=y")]
    [TestCase("//b", "b=x b=y")]
    [TestCase("/r//c", "c=")]
    [TestCase("/r/a[2]/b", "b=y")]
    [TestCase("/r/a[@id = '2']/*", "b=y c=")]
    [TestCase("//a[@id = 2]/b", "b=y")]
    [TestCase("//a[@id > 1]/b", "b=y")]
    [TestCase("//b[. = 'y']", "b=y")]
    [TestCase("//b/..", "a=x a=y")]
    [TestCase("//b/ancestor::*", "r=xy a=x a=y")]
    [TestCase("//b/ancestor::*[1]", "a=x a=y")]
    [TestCase("/r/a/@id", "@id=1 @id=2")]
    [TestCase("/r/a/b/text()", "text:x text:y")]
    [TestCase("//a/b[position() = 1]", "b=x b=y")]
    [TestCase("/r/a[last()]/@id", "@id=2")]
    [TestCase("(//b)[last()]", "b=y")]
    [TestCase("(//b)[1]", "b=x")]
    [TestCase("/r/a[2]/preceding-sibling::a[1]/@id", "@id=1")]
    [TestCase("/r/a[1]/following-sibling::*/@id", "@id=2")]
    [TestCase("/r/a[2]/b/following::*", "c=")]
    [TestCase("//c/preceding::*", "a=x b=x b=y")]
    [TestCase("/", "#doc")]
    [TestCase("/r/a/b/self::b", "b=x b=y")]
    [TestCase("/r/descendant-or-self::*[self::c]", "c=")]
    [TestCase("//a/@*", "@id=1 @id=2")]
    [TestCase("/r/*:a/b", "b=x b=y")]
    [TestCase("/r/a/b | /r/a/c", "b=x b=y c=")]
    [TestCase("/r/a[2]/b | /r/a[1]/b", "b=x b=y")]
    [TestCase("//a except //a[@id = '1']", "a=y")]
    [TestCase("//a intersect //a[@id = '1']", "a=x")]
    [TestCase("/r/a[1] is /r/a[1]", "true")]
    [TestCase("/r/a[1] is /r/a[2]", "false")]
    [TestCase("/r/a[1] << /r/a[2]", "true")]
    [TestCase("/r/a[2] << /r/a[1]", "false")]
    [TestCase("/r/a[1] >> /r/a[2]", "false")]
    [TestCase("/r/zzz is /r/a", "")]
    public void Evaluate_PathsAndNodeOperators(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("a/b", "b=x b=y")]
    [TestCase(".//b", "b=x b=y")]
    [TestCase("a[2]/b", "b=y")]
    [TestCase("a/b/../@id", "@id=1 @id=2")]
    [TestCase("/r/a/../a[1]/@id", "@id=1")]
    [TestCase("a/(b, c)", "b=x b=y c=")]
    public void Evaluate_RelativePathsFromAnElement(string expression, string expected)
    {
        Assert.That(Run(expression, focusOnRoot: true), Is.EqualTo(expected));
    }

    [TestCase("5 instance of xs:integer", "true")]
    [TestCase("5 instance of xs:decimal", "true")]
    [TestCase("5 instance of xs:string", "false")]
    [TestCase("() instance of xs:integer?", "true")]
    [TestCase("() instance of empty-sequence()", "true")]
    [TestCase("(1, 2) instance of xs:integer", "false")]
    [TestCase("(1, 2) instance of xs:integer+", "true")]
    [TestCase("(1, 'a') instance of xs:integer*", "false")]
    [TestCase("1 instance of item()", "true")]
    [TestCase("'a' castable as xs:integer", "false")]
    [TestCase("'12' castable as xs:integer", "true")]
    [TestCase("() castable as xs:integer?", "true")]
    [TestCase("() castable as xs:integer", "false")]
    [TestCase("(1, 2) castable as xs:integer", "false")]
    [TestCase("'12' cast as xs:integer", "12")]
    [TestCase("() cast as xs:integer?", "")]
    [TestCase("xs:integer('7')", "7")]
    [TestCase("xs:boolean('true')", "true")]
    [TestCase("(1, 2) treat as xs:integer+", "1 2")]
    public void Evaluate_TypeOperators(string expression, string expected)
    {
        Assert.That(Run(expression, xml: null), Is.EqualTo(expected));
    }

    [TestCase("/r/a instance of element()+", "true")]
    [TestCase("/r/a instance of element(a)+", "true")]
    [TestCase("/r/a instance of element(b)+", "false")]
    [TestCase("/r/a/@id instance of attribute()+", "true")]
    [TestCase("/r/a/@id instance of attribute(id)+", "true")]
    [TestCase("(/) instance of document-node()", "true")]
    [TestCase("(/) instance of document-node(element(r))", "true")]
    [TestCase("(/) instance of document-node(element(a))", "false")]
    [TestCase("/r/a/b/text() instance of text()+", "true")]
    [TestCase("/r/a instance of node()+", "true")]
    [TestCase("/r/a instance of xs:string*", "false")]
    public void Evaluate_NodeTypeTests(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("1 cast as xs:anyAtomicType", "XPST0080")]
    [TestCase("xs:foo('1')", "XPST0051")]
    [TestCase("1 cast as xs:nope", "XPST0051")]
    [TestCase("$undeclared", "XPST0008")]
    [TestCase("nosuch()", "XPST0017")]
    [TestCase("position(1)", "XPST0017")]
    [TestCase("nope:name", "XPST0081")]
    [TestCase("//nope:name", "XPST0081")]
    [TestCase("1 instance of schema-element(foo)", "XPST0008")]
    [TestCase("for $x in (1, 2) return $y", "XPST0008")]
    [TestCase("(for $x in (1, 2) return $x), $x", "XPST0008")]
    public void Compile_StaticErrors(string expression, string code)
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathCompiler.Compile(expression, NewContext()));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Compile_StaticError_CarriesTheLocation()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathCompiler.Compile("(1,\n  $missing)", NewContext()));

        Assert.That(ex!.Location!.LineNumber, Is.EqualTo(2));
    }

    [TestCase("1 eq (1, 2)", "XPTY0004")]
    [TestCase("(1, 2) to 3", "XPTY0004")]
    [TestCase("'a' to 3", "XPTY0004")]
    [TestCase("() cast as xs:integer", "XPTY0004")]
    [TestCase("1 treat as xs:string", "XPDY0050")]
    [TestCase("(1, 2) treat as xs:integer", "XPDY0050")]
    [TestCase("1 lt 'a'", "XPTY0004")]
    [TestCase("xs:integer('x')", "FORG0001")]
    [TestCase("(1, 2)/.", "XPTY0019")]
    [TestCase("/r/a/(b, 1)", "XPTY0018")]
    [TestCase("1 is 2", "XPTY0004")]
    [TestCase("(1, 2) | (3)", "XPTY0004")]
    [TestCase("(1, 2)[(3, 4)]", "FORG0006")]
    public void Evaluate_DynamicErrors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Evaluate_WithoutAContextItem_RaisesXPDY0002()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("/r", xml: null));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPDY0002"));
    }

    [Test]
    public void Evaluate_StepFromAnAtomicContextItem_RaisesXPTY0020()
    {
        CompiledExpression compiled = XPathCompiler.Compile("a", NewContext());
        DynamicContext ctx = compiled.CreateDynamicContext();
        ctx.SetFocus(IntegerValue.Of(1), 1, 1);

        var ex = Assert.Catch<XmlZoatException>(() => compiled.Evaluate(ctx));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPTY0020"));
    }

    [Test]
    public void Evaluate_ExternalVariables_AreBoundBySlot()
    {
        var sc = NewContext();
        int slot = sc.DeclareVariable(new XdmQName(string.Empty, "v"));
        CompiledExpression compiled = XPathCompiler.Compile("($v, $v = 2)", sc);
        DynamicContext ctx = compiled.CreateDynamicContext();
        ctx.Variables[slot] = new SequenceValue(new Item[] { IntegerValue.Of(2) });

        string result = string.Join(" ", compiled.Evaluate(ctx).Select(Render));

        Assert.That(result, Is.EqualTo("2 true"));
    }

    [Test]
    public void Compile_ReusesNothing_SoLazyForExpressionsDoNotCollide()
    {
        var sc = NewContext();

        CompiledExpression compiled = XPathCompiler.Compile("(for $a in (1, 2) return $a, for $b in (3, 4) return $b)", sc);

        Assert.That(compiled.SlotCount, Is.EqualTo(2));
    }

    [Test]
    public void Compile_FoldsContextFreeExpressionsToConstants()
    {
        Assert.Multiple(() =>
        {
            Assert.That(XPathCompiler.Compile("1 = 1", NewContext()).Root, Is.InstanceOf<ConstantExpression>());
            Assert.That(XPathCompiler.Compile("(1, 2, 3)[2]", NewContext()).Root, Is.InstanceOf<ConstantExpression>());
            Assert.That(XPathCompiler.Compile("xs:integer('5') instance of xs:integer", NewContext()).Root, Is.InstanceOf<ConstantExpression>());
        });
    }

    [Test]
    public void Compile_DoesNotFoldWhatDependsOnTheContext()
    {
        Assert.Multiple(() =>
        {
            Assert.That(XPathCompiler.Compile(".", NewContext()).Root, Is.Not.InstanceOf<ConstantExpression>());
            Assert.That(XPathCompiler.Compile("/r", NewContext()).Root, Is.Not.InstanceOf<ConstantExpression>());
            Assert.That(XPathCompiler.Compile("position()", NewContext()).Root, Is.Not.InstanceOf<ConstantExpression>());
        });
    }

    [Test]
    public void Compile_DoesNotFoldAHugeRange()
    {
        CompiledExpression compiled = XPathCompiler.Compile("1 to 100000000", NewContext());

        Assert.That(compiled.Root, Is.InstanceOf<RangeExpression>());
    }

    [Test]
    public void Compile_LeavesAnErrorForRuntime_SoABranchThatNeverRunsDoesNotRaiseIt()
    {
        CompiledExpression compiled = XPathCompiler.Compile("if (1 = 2) then xs:integer('x') else 'fine'", NewContext());

        Assert.That(string.Join(" ", compiled.Evaluate(compiled.CreateDynamicContext()).Select(Render)), Is.EqualTo("fine"));
    }

    [Test]
    public void Compile_DescendantShortcut_BecomesADescendantStep()
    {
        var path = (PathExpression)XPathCompiler.Compile("//b", NewContext()).Root;

        Assert.That(path.Right, Is.InstanceOf<AxisStepExpression>().With.Property("Axis").EqualTo(Axis.Descendant));
    }

    [Test]
    public void Compile_DescendantShortcut_IsKeptWhenAPredicateIsPositional()
    {
        // //b[1] is every b that is the first b child of its parent, not the first b in the document.
        Assert.Multiple(() =>
        {
            Assert.That(Run("//b[1]"), Is.EqualTo("b=x b=y"));
            Assert.That(Run("//a[last()]/@id"), Is.EqualTo("@id=2"));
            Assert.That(Run("(//b)[1]"), Is.EqualTo("b=x"));
        });
    }

    [Test]
    public void Order_ChildStepsFromASingleNodeNeedNoSort()
    {
        Assert.Multiple(() =>
        {
            Assert.That(XPathCompiler.Compile("/r/a/b", NewContext()).Root.Order, Is.EqualTo(OrderProperties.All));
            Assert.That(XPathCompiler.Compile("/r//b", NewContext()).Root.Order & OrderProperties.Ordered, Is.EqualTo(OrderProperties.Ordered));
            Assert.That(XPathCompiler.Compile("//b/..", NewContext()).Root.Order & OrderProperties.Ordered, Is.EqualTo(OrderProperties.None));
        });
    }

    [Test]
    public void Dependencies_PredicatesBindTheirOwnFocus()
    {
        Assert.Multiple(() =>
        {
            Dependencies step = XPathCompiler.Compile("a[position() = 1]", NewContext()).Root.Dependencies;
            Assert.That(step & Dependencies.Position, Is.EqualTo(Dependencies.None), "position() inside a predicate does not escape");
            Assert.That(step & Dependencies.ContextItem, Is.EqualTo(Dependencies.ContextItem));
            Assert.That(XPathCompiler.Compile("position()", NewContext()).Root.Dependencies & Dependencies.Position, Is.EqualTo(Dependencies.Position));
            Assert.That(XPathCompiler.Compile("a/last()", NewContext()).Root.Dependencies & Dependencies.Last, Is.EqualTo(Dependencies.None));
        });
    }

    [Test]
    public void Evaluate_LastInAPathStep_SeesTheSizeOfTheLeftOperand()
    {
        Assert.That(Run("/r/a/last()"), Is.EqualTo("2 2"));
    }

    [Test]
    public void Compile_AtXPath10Level_HasNoConstructorFunctions()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathCompiler.Compile("xs:integer('1')", NewContext(LanguageLevel.XPath10)));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPST0017"));
    }

    [Test]
    public void Compile_DefaultElementNamespace_AppliesToUnprefixedElementNames()
    {
        var sc = NewContext();
        sc.DefaultElementNamespace = "urn:d";
        NodeItem doc = NodeItem.Root(XmlReaderParser.Load("<r xmlns=\"urn:d\"><a/></r>"));
        CompiledExpression compiled = XPathCompiler.Compile("/r/a", sc);
        DynamicContext ctx = compiled.CreateDynamicContext();
        ctx.SetFocus(doc, 1, 1);

        Assert.That(compiled.Evaluate(ctx), Has.Length.EqualTo(1));
    }

    [Test]
    public void Compile_PrefixedNames_UseTheDeclaredNamespace()
    {
        var sc = NewContext();
        sc.DeclareNamespace("p", "urn:p");
        NodeItem doc = NodeItem.Root(XmlReaderParser.Load("<p:r xmlns:p=\"urn:p\" xmlns:q=\"urn:q\" p:x=\"1\"><q:a/><p:a/></p:r>"));
        CompiledExpression compiled = XPathCompiler.Compile("(/p:r/p:a, /p:r/@p:x, /p:r/*:a, /p:r/p:*)", sc);
        DynamicContext ctx = compiled.CreateDynamicContext();
        ctx.SetFocus(doc, 1, 1);

        Assert.That(compiled.Evaluate(ctx).Length, Is.EqualTo(1 + 1 + 2 + 1));
    }

    [Test]
    public void Compile_DeeplyNestedExpression_RaisesAStaticErrorInsteadOfOverflowing()
    {
        string source = string.Join(" or ", Enumerable.Repeat("1 = 1", 5000));

        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathCompiler.Compile(source, NewContext()));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPST0003"));
    }

    [Test]
    public void Evaluate_ALongButBoundedChain_Works()
    {
        string source = string.Join(" or ", Enumerable.Repeat("1 = 2", 500)) + " or 1 = 1";

        Assert.That(Run(source, xml: null), Is.EqualTo("true"));
    }

    [Test]
    public void Evaluate_RandomPaths_AgreeWithABruteForceDocumentOrderSort()
    {
        var rnd = new Random(7);
        var sb = new StringBuilder("<r>");
        for (int i = 0; i < 40; i++)
        {
            sb.Append("<n i=\"").Append(i).Append("\">");
            for (int j = 0; j < rnd.Next(4); j++)
            {
                sb.Append("<m j=\"").Append(j).Append("\"><n i=\"").Append(100 + i * 10 + j).Append("\"/></m>");
            }

            sb.Append("</n>");
        }

        string xml = sb.Append("</r>").ToString();
        string[] paths = { "//n", "//n/m", "//m/n", "//n/ancestor::*", "//n/descendant::n", "//n/following-sibling::*", "//m/preceding::n", "//n/descendant-or-self::*/@i", "/r//m//n" };
        foreach (string path in paths)
        {
            string result = Run(path, xml);

            // Compare against the union of the same path with itself, which always goes through the sorting operator.
            string viaUnion = Run("(" + path + ") | (" + path + ")", xml);
            Assert.That(result, Is.EqualTo(viaUnion), path);
        }
    }
}
