using System.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>
/// The core function library at <see cref="LanguageLevel.XPath10"/> (XPath 1.0 §4). The examples are those of the
/// specification; the differential suite compares the same functions with System.Xml.
/// </summary>
[TestFixture]
public class XPath10FunctionTests
{
    private const string Document = "<r xml:lang=\"en-US\"><a id=\"x\">1</a><a>2</a><b>  p   q </b><c lang=\"fr\"/></r>";

    private static string Run(string expression, LanguageLevel level = LanguageLevel.XPath10)
    {
        var context = new StaticContext { Level = level };
        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        var dynamic = compiled.CreateDynamicContext();
        dynamic.SetFocus(NodeItem.Root(XmlReaderParser.Load(Document, null)), 1, 1);
        return string.Join("|", compiled.Evaluate(dynamic).Select(i => i is NumericValue n ? NumericFormat.FormatDoubleXPath10(n.ToDouble()) : i.GetStringValue()));
    }

    // §4.2 string: numbers have no exponent, and both zeros are "0".
    [TestCase("string(1 div 0)", "Infinity")]
    [TestCase("string(-1 div 0)", "-Infinity")]
    [TestCase("string(0 div 0)", "NaN")]
    [TestCase("string(-0)", "0")]
    [TestCase("string(1.50)", "1.5")]
    [TestCase("string(0.000001)", "0.000001")]
    [TestCase("string(100000000000000000000)", "100000000000000000000")]
    [TestCase("string(true())", "true")]
    [TestCase("string(/r/b)", "  p   q ")]
    [TestCase("string(/r/missing)", "")]
    // §4.2 string functions, with the examples of the specification.
    [TestCase("concat('a', 1, true())", "a1true")]
    [TestCase("starts-with('abc', 'ab')", "true")]
    [TestCase("contains('abc', 'd')", "false")]
    [TestCase("substring-before('1999/04/01', '/')", "1999")]
    [TestCase("substring-after('1999/04/01', '/')", "04/01")]
    [TestCase("substring-after('1999/04/01', '19')", "99/04/01")]
    [TestCase("substring('12345', 1.5, 2.6)", "234")]
    [TestCase("substring('12345', 0, 3)", "12")]
    [TestCase("substring('12345', 0 div 0, 3)", "")]
    [TestCase("substring('12345', 1, 0 div 0)", "")]
    [TestCase("substring('12345', -42, 1 div 0)", "12345")]
    [TestCase("substring('12345', -1 div 0, 1 div 0)", "")]
    [TestCase("string-length('abc')", "3")]
    [TestCase("string-length(/r/b)", "8")]
    [TestCase("normalize-space(/r/b)", "p q")]
    [TestCase("translate('bar', 'abc', 'ABC')", "BAr")]
    [TestCase("translate('--aaa--', 'abc-', 'ABC')", "AAA")]
    // §4.1 node-set functions.
    [TestCase("count(/r/a)", "2")]
    [TestCase("count(/r/nothing)", "0")]
    [TestCase("name(/r/a)", "a")]
    [TestCase("local-name(/r/nothing)", "")]
    [TestCase("namespace-uri(/r)", "")]
    [TestCase("id('x')", "")] // no DTD declares x as an ID
    [TestCase("count(/r/a[last()])", "1")]
    [TestCase("/r/a[position() = 2]", "2")]
    // §4.3 boolean functions.
    [TestCase("boolean(0 div 0)", "false")]
    [TestCase("boolean('0')", "true")]
    [TestCase("boolean(/r/a)", "true")]
    [TestCase("not(/r/nothing)", "true")]
    [TestCase("lang('en')", "false")] // the context node is the document node, which has no xml:lang
    [TestCase("count(/r[lang('en')])", "1")]
    [TestCase("count(/r[lang('EN-us')])", "1")]
    [TestCase("count(/r[lang('en-US-x')])", "0")]
    [TestCase("count(/r[lang('e')])", "0")]
    // §4.4 number functions.
    [TestCase("number(' 12 ')", "12")]
    [TestCase("number('1e3')", "NaN")]
    [TestCase("number(true())", "1")]
    [TestCase("sum(/r/a)", "3")]
    [TestCase("sum(/r/b)", "NaN")]
    [TestCase("sum(/r/nothing)", "0")]
    [TestCase("floor(-1.5)", "-2")]
    [TestCase("ceiling(1.2)", "2")]
    [TestCase("round(2.5)", "3")]
    [TestCase("round(-2.5)", "-2")]
    [TestCase("round(0.49999999999999994)", "0")]
    [TestCase("string(round(-0.4))", "0")]
    [TestCase("round(0 div 0)", "NaN")]
    public void CoreFunction_FollowsXPath10(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("1[1]")]
    [TestCase("'a'[. = 'a']")]
    [TestCase("(1 div 0)[last()]")]
    [TestCase("true()[1]")]
    public void Predicate_OnANonNodeSet_IsRejected(string expression) =>
        Assert.That(() => Run(expression), Throws.InstanceOf<XmlZoatException>());

    [Test]
    public void Predicate_OnANodeSet_Works() =>
        Assert.That(Run("(/r/a)[last()]"), Is.EqualTo("2"));

    [TestCase(false)]
    [TestCase(true)]
    public void Substring_WithTwoArguments_RunsToTheEndEvenFromMinusInfinity(bool xpath20) =>
        Assert.That(xpath20 ? Run("substring('12345', xs:double('-INF'))", LanguageLevel.XPath20) : Run("substring('12345', -1 div 0)"), Is.EqualTo("12345"));

    [Test]
    public void XPath20_AllowsAPredicateOnAnAtomicValue() =>
        Assert.That(Run("(1, 2, 3)[2]", LanguageLevel.XPath20), Is.EqualTo("2"));

    [Test]
    public void StringLength_CountsCodePoints() =>
        Assert.That(Run("string-length('a\U0001D11Eb')"), Is.EqualTo("3"));

    [TestCase("count(1)")]
    [TestCase("count('a')")]
    [TestCase("sum(1)")]
    [TestCase("name(1)")]
    [TestCase("local-name('a')")]
    public void NodeSetArgument_RejectsOtherTypes(string expression) =>
        Assert.That(() => Run(expression), Throws.InstanceOf<XmlZoatException>());

    [TestCase("concat('a')")]
    [TestCase("not()")]
    [TestCase("boolean()")]
    [TestCase("contains('a')")]
    [TestCase("string(1, 2)")]
    [TestCase("count()")]
    [TestCase("id()")]
    [TestCase("lang()")]
    [TestCase("substring('a')")]
    [TestCase("true(1)")]
    public void WrongArity_IsRejected(string expression) =>
        Assert.That(() => Run(expression), Throws.InstanceOf<XmlZoatException>());

    [TestCase("upper-case('a')")]
    [TestCase("string-join('a', '')")]
    [TestCase("abs(1)")]
    [TestCase("exists(/r)")]
    [TestCase("current()")]
    [TestCase("format-number(1, '0')")]
    public void FunctionsAddedInXPath20_AreNotAvailable(string expression) =>
        Assert.That(() => Run(expression), Throws.InstanceOf<XmlZoatException>());

    [Test]
    public void XPath20_KeepsItsOwnRules()
    {
        Assert.That(Run("string(1e20)", LanguageLevel.XPath20), Is.EqualTo("1.0E20"));
        Assert.That(Run("concat('a', 'b', 'c')", LanguageLevel.XPath20), Is.EqualTo("abc"));
        Assert.That(Run("round(2.5)", LanguageLevel.XPath20), Is.EqualTo("3"));
        Assert.That(Run("upper-case('a')", LanguageLevel.XPath20), Is.EqualTo("A"));
    }
}
