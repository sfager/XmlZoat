using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>
/// The XPath 1.0 evaluation rules (XPath 1.0 §3.4 comparisons, §3.5 numbers, §4.4 conversions) at
/// <see cref="LanguageLevel.XPath10"/>, which differ from XPath 2.0. These use no function calls; the
/// differential suite compares the same rules with System.Xml.
/// </summary>
[TestFixture]
public class XPath10EvaluationTests
{
    private const string Document = "<r><a>1</a><a>2</a><b>2</b><c>x</c><d> 3 </d></r>";

    private static Item[] Evaluate(string expression)
    {
        var context = new StaticContext { Level = LanguageLevel.XPath10 };
        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        var dynamic = compiled.CreateDynamicContext();
        dynamic.SetFocus(NodeItem.Root(XmlReaderParser.Load(Document, null)), 1, 1);
        return compiled.Evaluate(dynamic);
    }

    private static string Run(string expression) => string.Join("|", Evaluate(expression).Select(i => i.GetStringValue()));

    [TestCase("1 + 2", "3")]
    [TestCase("10 div 4", "2.5")]
    [TestCase("-7 mod 3", "-1")]
    [TestCase("7 mod -3", "1")]
    [TestCase("5 mod 0", "NaN")]
    [TestCase("5 div 0", "INF")]
    [TestCase("--1", "1")]
    [TestCase("1.", "1")]
    [TestCase("'4' * 2", "8")]
    [TestCase("'x' + 1", "NaN")]
    [TestCase("' 3 ' + 1", "4")]
    [TestCase("'1e2' + 1", "NaN")]
    [TestCase("'+1' + 1", "NaN")]
    [TestCase("/r/a + 1", "2")]
    [TestCase("/r/d + 1", "4")]
    [TestCase("/r/c + 1", "NaN")]
    [TestCase("/r/missing + 1", "NaN")]
    [TestCase("-/r/a", "-1")]
    public void Arithmetic_ConvertsOperandsToNumbers(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [Test]
    public void NumericLiterals_AreDoubles() =>
        Assert.That(Evaluate("1"), Has.Exactly(1).InstanceOf<DoubleValue>());

    [TestCase("1 = 1", "true")]
    [TestCase("'1' = 1", "true")]
    [TestCase("'a' = 'a'", "true")]
    [TestCase("'a' != 'b'", "true")]
    [TestCase("'a' < 'b'", "false")]
    [TestCase("'10' < '9'", "false")]
    [TestCase("'9' < '10'", "true")]
    [TestCase("'abc' < 1", "false")]
    [TestCase("'abc' >= 1", "false")]
    [TestCase("'abc' != 1", "true")]
    [TestCase("1 = 1 = 1", "true")]
    [TestCase("2 > 1 > 0", "true")]
    [TestCase("1 < 2 < 3", "true")]
    [TestCase("3 > 2 > 1", "false")]
    [TestCase("1 < 2 = 1", "true")]
    public void Comparison_NonNodeSets(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("/r/a = 2", "true")]
    [TestCase("/r/a != 2", "true")]
    [TestCase("/r/a = 3", "false")]
    [TestCase("/r/a < 2", "true")]
    [TestCase("/r/a > 2", "false")]
    [TestCase("/r/a = '1'", "true")]
    [TestCase("/r/a = /r/b", "true")]
    [TestCase("/r/a != /r/b", "true")]
    [TestCase("/r/a < /r/b", "true")]
    [TestCase("/r/missing = 1", "false")]
    [TestCase("/r/missing != 1", "false")]
    [TestCase("/r/missing = /r/a", "false")]
    [TestCase("/r/c = 'x'", "true")]
    [TestCase("/r/c = 1", "false")]
    [TestCase("/r/c != 1", "true")]
    [TestCase("1 = /r/a", "true")]
    [TestCase("2 > /r/a", "true")]
    [TestCase("0 > /r/a", "false")]
    [TestCase("/r/d = 3", "true")]
    [TestCase("/r/d = ' 3 '", "true")]
    public void Comparison_WithNodeSets_IsExistential(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("1 and 0", "false")]
    [TestCase("1 or 0", "true")]
    [TestCase("/r/a and /r/b", "true")]
    [TestCase("/r/missing or 0", "false")]
    [TestCase("'' or 0", "false")]
    [TestCase("'x' and 1", "true")]
    public void LogicalOperators_UseTheBooleanConversion(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    // Syntax that XPath 2.0 added is not XPath 1.0 (XPath 1.0 §3, §2.5, §3.7).
    [TestCase("(: comment :) 1")]
    [TestCase("1 (: c :) + 1")]
    [TestCase("'a''b'")]
    [TestCase("\"a\"\"b\"")]
    [TestCase("+1")]
    [TestCase("1 + + 1")]
    [TestCase("1e3")]
    [TestCase("1 eq 1")]
    [TestCase("1 to 3")]
    [TestCase("for $i in 1 return $i")]
    [TestCase("if (1) then 2 else 3")]
    [TestCase("/r/(a)")]
    [TestCase("/r/a/'x'")]
    [TestCase("/r/a/$x")]
    [TestCase("//a intersect //a")]
    [TestCase("()")]
    public void SyntaxAddedInXPath20_IsRejected(string expression) =>
        Assert.Throws<XmlZoat.XmlZoatStaticException>(() => XPathCompiler.Compile(expression, new StaticContext { Level = LanguageLevel.XPath10 }));

    [TestCase("/r/a/.", "1|2")]
    [TestCase("/r/./a", "1|2")]
    [TestCase("/r/a/..", "122x 3 ")]
    public void AbbreviatedSteps_AreAxisSteps(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [Test]
    public void Parsing_AtXPath20_StillAcceptsTheNewSyntax()
    {
        var context = new StaticContext { Level = LanguageLevel.XPath20 };
        Assert.DoesNotThrow(() => XPathCompiler.Compile("(: c :) 'a''b' eq \"a'b\" or 1 to 3 = 2", context));
    }
}
