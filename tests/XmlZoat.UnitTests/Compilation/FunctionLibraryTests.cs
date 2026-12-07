using System.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class FunctionLibraryTests
{
    private const string Doc = "<r><a id=\"1\"><b>x</b></a><a id=\"2\"><b>y</b><c/></a></r>";

    private static string Run(string expression, string? xml = null)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        DynamicContext ctx = compiled.CreateDynamicContext();
        if (xml is not null)
        {
            ctx.SetFocus(NodeItem.Root(XmlReaderParser.Load(xml)), 1, 1);
        }

        return string.Join(" ", compiled.Evaluate(ctx).Select(i => i.GetStringValue()));
    }

    [TestCase("true()", "true")]
    [TestCase("false()", "false")]
    [TestCase("not(())", "true")]
    [TestCase("not('a')", "false")]
    [TestCase("not(0.0e0)", "true")]
    [TestCase("boolean(0)", "false")]
    [TestCase("boolean('false')", "true")]
    [TestCase("boolean(())", "false")]
    [TestCase("string(12)", "12")]
    [TestCase("string(())", "")]
    [TestCase("string(1.5)", "1.5")]
    [TestCase("string(true())", "true")]
    [TestCase("data((1, 'a'))", "1 a")]
    [TestCase("number('12')", "12")]
    [TestCase("number('x')", "NaN")]
    [TestCase("number(())", "NaN")]
    [TestCase("number(xs:untypedAtomic(' 7 '))", "7")]
    public void ContextAndBoolean(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("count((1, 2, 3))", "3")]
    [TestCase("count(())", "0")]
    [TestCase("count(1 to 100)", "100")]
    [TestCase("count(//b)", "2")]
    [TestCase("empty(())", "true")]
    [TestCase("empty(//c)", "false")]
    [TestCase("exists(//c)", "true")]
    [TestCase("exists(//zzz)", "false")]
    [TestCase("reverse((1, 2, 3))", "3 2 1")]
    [TestCase("reverse(())", "")]
    [TestCase("unordered((3, 1, 2))", "3 1 2")]
    [TestCase("subsequence((1, 2, 3, 4, 5), 2, 3)", "2 3 4")]
    [TestCase("subsequence(1 to 5, 4)", "4 5")]
    [TestCase("subsequence(1 to 5, 0)", "1 2 3 4 5")]
    [TestCase("subsequence(1 to 5, -1, 3)", "1")]
    [TestCase("subsequence(1 to 5, 1.5, 2)", "2 3")]
    [TestCase("subsequence(1 to 5, xs:double('NaN'))", "")]
    [TestCase("subsequence(1 to 5, 2, xs:double('INF'))", "2 3 4 5")]
    [TestCase("subsequence(1 to 5, 6)", "")]
    [TestCase("subsequence(1 to 1000000000, 3, 2)", "3 4")]
    [TestCase("remove((1, 2, 3), 2)", "1 3")]
    [TestCase("remove((1, 2, 3), 5)", "1 2 3")]
    [TestCase("remove((1, 2, 3), 0)", "1 2 3")]
    [TestCase("insert-before((1, 2, 3), 2, ('a', 'b'))", "1 a b 2 3")]
    [TestCase("insert-before((1, 2, 3), 0, 'a')", "a 1 2 3")]
    [TestCase("insert-before((1, 2, 3), 10, 'a')", "1 2 3 a")]
    [TestCase("insert-before((), 1, 'a')", "a")]
    [TestCase("index-of((1, 2, 1, 3), 1)", "1 3")]
    [TestCase("index-of(('a', 'b'), 'b')", "2")]
    [TestCase("index-of((1, 'a'), 'a')", "2")]
    [TestCase("index-of((), 1)", "")]
    [TestCase("index-of((1, 2.0, 3), 2)", "2")]
    [TestCase("zero-or-one(1)", "1")]
    [TestCase("zero-or-one(())", "")]
    [TestCase("one-or-more((1, 2))", "1 2")]
    [TestCase("exactly-one(5)", "5")]
    public void Sequences(string expression, string expected)
    {
        Assert.That(Run(expression, Doc), Is.EqualTo(expected));
    }

    [TestCase("sum((1, 2, 3))", "6")]
    [TestCase("sum(())", "0")]
    [TestCase("sum((), ())", "")]
    [TestCase("sum((), 'none')", "none")]
    [TestCase("sum((1.5, 2))", "3.5")]
    [TestCase("sum((1e0, 2))", "3")]
    [TestCase("sum(/r/a/@id)", "3")]
    [TestCase("sum((xs:dayTimeDuration('PT1H'), xs:dayTimeDuration('PT30M')))", "PT1H30M")]
    [TestCase("avg((1, 2, 3, 4))", "2.5")]
    [TestCase("avg((1, 2))", "1.5")]
    [TestCase("avg(())", "")]
    [TestCase("avg((xs:yearMonthDuration('P1Y'), xs:yearMonthDuration('P3Y')))", "P2Y")]
    [TestCase("max((1, 3, 2))", "3")]
    [TestCase("min((3, 1, 2))", "1")]
    [TestCase("max(('a', 'c', 'b'))", "c")]
    [TestCase("min(('b', 'a'))", "a")]
    [TestCase("max((1, 2.5))", "2.5")]
    [TestCase("(max((1, 2.5e0))) instance of xs:double", "true")]
    [TestCase("(min((1, 2.5))) instance of xs:decimal", "true")]
    [TestCase("max(())", "")]
    [TestCase("max((1, xs:double('NaN')))", "NaN")]
    [TestCase("max((xs:date('2000-01-01'), xs:date('2001-01-01')))", "2001-01-01")]
    [TestCase("max(/r/a/@id)", "2")]
    public void Aggregates(string expression, string expected)
    {
        Assert.That(Run(expression, Doc), Is.EqualTo(expected));
    }

    [TestCase("abs(-3)", "3")]
    [TestCase("abs(-1.5)", "1.5")]
    [TestCase("abs(())", "")]
    [TestCase("abs(xs:double('-0'))", "0")]
    [TestCase("abs(xs:untypedAtomic('-2'))", "2")]
    [TestCase("abs(-9223372036854775808)", "9223372036854775808")]
    [TestCase("ceiling(1.2)", "2")]
    [TestCase("ceiling(-1.5)", "-1")]
    [TestCase("ceiling(-0.5e0)", "-0")]
    [TestCase("floor(-1.5)", "-2")]
    [TestCase("floor(5)", "5")]
    [TestCase("floor(1.9e0)", "1")]
    [TestCase("round(2.5)", "3")]
    [TestCase("round(-2.5)", "-2")]
    [TestCase("round(2.4999)", "2")]
    [TestCase("round(2.5e0)", "3")]
    [TestCase("round(-0.4e0)", "-0")]
    [TestCase("round(0.49999999999999994e0)", "0")]
    [TestCase("round(xs:double('INF'))", "INF")]
    [TestCase("round(xs:double('NaN'))", "NaN")]
    [TestCase("round-half-to-even(2.5)", "2")]
    [TestCase("round-half-to-even(3.5)", "4")]
    [TestCase("round-half-to-even(0.125, 2)", "0.12")]
    [TestCase("round-half-to-even(35, -1)", "40")]
    [TestCase("round-half-to-even(25, -1)", "20")]
    [TestCase("round-half-to-even(-25, -1)", "-20")]
    [TestCase("round-half-to-even(1234.5678, -2)", "1200")]
    [TestCase("round-half-to-even(xs:double('NaN'), 1)", "NaN")]
    [TestCase("(abs(xs:float('-1.5'))) instance of xs:float", "true")]
    [TestCase("(abs(xs:int(-4))) instance of xs:integer", "true")]
    public void Numeric(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("concat('a', 'b')", "ab")]
    [TestCase("concat('a', (), 1)", "a1")]
    [TestCase("concat(1, 2, 3, 4)", "1234")]
    [TestCase("string-join(('a', 'b', 'c'), '-')", "a-b-c")]
    [TestCase("string-join((), '-')", "")]
    [TestCase("string-join(('a'), 'x')", "a")]
    [TestCase("string-length('abc')", "3")]
    [TestCase("string-length('')", "0")]
    [TestCase("string-length(())", "0")]
    [TestCase("string-length('a\U0001F600b')", "3")]
    [TestCase("substring('motor car', 6)", " car")]
    [TestCase("substring('metadata', 4, 3)", "ada")]
    [TestCase("substring('12345', 1.5, 2.6)", "234")]
    [TestCase("substring('12345', 0, 3)", "12")]
    [TestCase("substring('12345', 5, -3)", "")]
    [TestCase("substring('12345', -3, 5)", "1")]
    [TestCase("substring('12345', xs:double('NaN'), 3)", "")]
    [TestCase("substring('12345', 2, xs:double('INF'))", "2345")]
    [TestCase("substring('12345', 2)", "2345")]
    [TestCase("substring((), 1)", "")]
    [TestCase("substring('a\U0001F600b', 2, 1)", "\U0001F600")]
    [TestCase("contains('abc', 'b')", "true")]
    [TestCase("contains('abc', '')", "true")]
    [TestCase("contains((), 'a')", "false")]
    [TestCase("contains('abc', ())", "true")]
    [TestCase("starts-with('abc', 'ab')", "true")]
    [TestCase("starts-with('abc', 'bc')", "false")]
    [TestCase("ends-with('abc', 'bc')", "true")]
    [TestCase("substring-before('tattoo', 'attoo')", "t")]
    [TestCase("substring-before('abc', 'z')", "")]
    [TestCase("substring-before('abc', '')", "")]
    [TestCase("substring-after('tattoo', 'tat')", "too")]
    [TestCase("substring-after('abc', '')", "abc")]
    [TestCase("substring-after('abc', 'z')", "")]
    [TestCase("upper-case('abC')", "ABC")]
    [TestCase("lower-case('AbC')", "abc")]
    [TestCase("normalize-space('  a   b  c ')", "a b c")]
    [TestCase("normalize-space(())", "")]
    [TestCase("normalize-space('   ')", "")]
    [TestCase("translate('bar', 'abc', 'ABC')", "BAr")]
    [TestCase("translate('--aaa--', 'abc-', 'ABC')", "AAA")]
    [TestCase("compare('a', 'b')", "-1")]
    [TestCase("compare('b', 'a')", "1")]
    [TestCase("compare('a', 'a')", "0")]
    [TestCase("compare((), 'a')", "")]
    [TestCase("codepoint-equal('a', 'a')", "true")]
    [TestCase("codepoint-equal('a', 'b')", "false")]
    [TestCase("codepoint-equal((), 'b')", "")]
    [TestCase("string-to-codepoints('Aé')", "65 233")]
    [TestCase("string-to-codepoints('')", "")]
    [TestCase("string-to-codepoints('\U0001F600')", "128512")]
    [TestCase("codepoints-to-string((72, 105))", "Hi")]
    [TestCase("codepoints-to-string(())", "")]
    [TestCase("codepoints-to-string(128512)", "\U0001F600")]
    [TestCase("substring(/r/a[1], 1)", "x")]
    [TestCase("contains(/r, 'xy')", "true")]
    public void Strings(string expression, string expected)
    {
        Assert.That(Run(expression, Doc), Is.EqualTo(expected));
    }

    [TestCase("/r/a/string()", "x y")]
    [TestCase("string(/r)", "xy")]
    [TestCase("data(/r/a/@id)", "1 2")]
    [TestCase("count(//b)", "2")]
    [TestCase("/r/a/string-length()", "1 1")]
    [TestCase("/r/a/normalize-space()", "x y")]
    [TestCase("name(/r)", "r")]
    [TestCase("local-name(/r)", "r")]
    [TestCase("namespace-uri(/r)", "")]
    [TestCase("name(())", "")]
    [TestCase("name(/)", "")]
    [TestCase("/r/a/name()", "a a")]
    [TestCase("/r/a/@id/local-name()", "id id")]
    [TestCase("node-name(/r/a[1]/@id)", "id")]
    [TestCase("empty(node-name(/))", "true")]
    [TestCase("root(/r/a[1]) is /", "true")]
    [TestCase("/r/a/b/root() is /", "true")]
    [TestCase("/r/a/b/number() = (1, 2)", "false")]
    [TestCase("/r/a[position() = last()]/@id", "2")]
    [TestCase("/r/a/position()", "1 2")]
    [TestCase("/r/a/last()", "2 2")]
    public void ContextItemForms_AndNodeFunctions(string expression, string expected)
    {
        Assert.That(Run(expression, Doc), Is.EqualTo(expected));
    }

    [Test]
    public void NodeFunctions_UsePrefixesAndNamespaces()
    {
        const string ns = "<p:r xmlns:p=\"urn:p\" p:x=\"1\"/>";

        Assert.Multiple(() =>
        {
            Assert.That(Run("name(/*)", ns), Is.EqualTo("p:r"));
            Assert.That(Run("local-name(/*)", ns), Is.EqualTo("r"));
            Assert.That(Run("namespace-uri(/*)", ns), Is.EqualTo("urn:p"));
            Assert.That(Run("name(/*/@*)", ns), Is.EqualTo("p:x"));
            Assert.That(Run("string(node-name(/*))", ns), Is.EqualTo("p:r"));
        });
    }

    [TestCase("count()", "XPST0017")]
    [TestCase("count(1, 2)", "XPST0017")]
    [TestCase("concat('a')", "XPST0017")]
    [TestCase("no-such-function(1)", "XPST0017")]
    [TestCase("string-length(5)", "XPTY0004")]
    [TestCase("substring('abc', '1')", "XPTY0004")]
    [TestCase("string((1, 2))", "XPTY0004")]
    [TestCase("concat((1, 2), 'a')", "XPTY0004")]
    [TestCase("abs('x')", "XPTY0004")]
    [TestCase("name(1)", "XPTY0004")]
    [TestCase("boolean((1, 2))", "FORG0006")]
    [TestCase("zero-or-one((1, 2))", "FORG0003")]
    [TestCase("one-or-more(())", "FORG0004")]
    [TestCase("exactly-one((1, 2))", "FORG0005")]
    [TestCase("exactly-one(())", "FORG0005")]
    [TestCase("sum('a')", "FORG0006")]
    [TestCase("sum((1, xs:dayTimeDuration('PT1H')))", "FORG0006")]
    [TestCase("min((1, 'a'))", "FORG0006")]
    [TestCase("max((xs:date('2000-01-01'), 1))", "FORG0006")]
    [TestCase("codepoints-to-string(0)", "FOCH0001")]
    [TestCase("codepoints-to-string(55296)", "FOCH0001")]
    [TestCase("sum((xs:untypedAtomic('x')))", "FORG0001")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression, Doc));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Position_WithoutAFocus_RaisesXPDY0002()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("position()"));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPDY0002"));
    }

    [Test]
    public void FunctionsCanBeAddedToAContextWithoutAffectingTheSharedLibrary()
    {
        var sc = new StaticContext();
        sc.Functions.Register(new FunctionDefinition(
            new XdmQName("urn:x", "five"),
            0,
            0,
            XmlZoat.Expressions.Parsing.LanguageLevel.XPath20,
            (_, _) => new XmlZoat.Expressions.Runtime.ConstantExpression(IntegerValue.Of(5))));
        sc.DeclareNamespace("x", "urn:x");

        CompiledExpression compiled = XPathCompiler.Compile("x:five() + count((1, 2))", sc);
        var other = Assert.Throws<XmlZoatStaticException>(() => XPathCompiler.Compile("x:five()", new StaticContext { }));

        Assert.Multiple(() =>
        {
            Assert.That(compiled.Evaluate(compiled.CreateDynamicContext())[0].GetStringValue(), Is.EqualTo("7"));
            Assert.That(other!.ErrorCode.LocalName, Is.EqualTo("XPST0081"), "the prefix x is not declared in the other context");
        });
    }

    [Test]
    public void Subsequence_OverAHugeRange_StopsEarly()
    {
        // Reads three items of a billion, so it must not materialise the range.
        Assert.That(Run("subsequence(1 to 1000000000, 1, 3)"), Is.EqualTo("1 2 3"));
    }

    [Test]
    public void FunctionArguments_AreConvertedPerTheFunctionConversionRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Run("substring('12345', xs:untypedAtomic('2'), 2)"), Is.EqualTo("23"), "untypedAtomic is cast to the expected type");
            Assert.That(Run("substring('12345', xs:float('2'), 2)"), Is.EqualTo("23"), "float promotes to double");
            Assert.That(Run("upper-case(xs:anyURI('abc'))"), Is.EqualTo("ABC"), "anyURI promotes to string");
        });
    }
}
