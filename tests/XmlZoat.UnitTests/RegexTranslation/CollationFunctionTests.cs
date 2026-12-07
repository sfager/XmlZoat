using System.Linq;
using XmlZoat.Core;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.RegexTranslation;

[TestFixture]
public class CollationFunctionTests
{
    private const string Html = "http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive";

    private static string Run(string expression)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    [TestCase("compare('a', 'A', '" + Html + "')", "0")]
    [TestCase("compare('a', 'b')", "-1")]
    [TestCase("contains('Hello', 'ELL', '" + Html + "')", "true")]
    [TestCase("contains('Hello', 'ELL')", "false")]
    [TestCase("starts-with('Hello', 'he', '" + Html + "')", "true")]
    [TestCase("ends-with('Hello', 'LO', '" + Html + "')", "true")]
    [TestCase("substring-before('Hello', 'L', '" + Html + "')", "He")]
    [TestCase("substring-after('Hello', 'L', '" + Html + "')", "lo")]
    [TestCase("index-of(('a','B','b'), 'b', '" + Html + "')", "2|3")]
    [TestCase("min(('b','A'), '" + Html + "')", "A")]
    [TestCase("max(('b','A'), '" + Html + "')", "b")]
    [TestCase("default-collation()", "http://www.w3.org/2005/xpath-functions/collation/codepoint")]
    [TestCase("distinct-values((1, 2, 1, 3, 2))", "1|2|3")]
    [TestCase("distinct-values(('a', 'A', 'a'))", "a|A")]
    [TestCase("distinct-values(('a', 'A', 'a'), '" + Html + "')", "a")]
    [TestCase("distinct-values((1, 1.0, 1e0, 'x'))", "1|x")]
    [TestCase("count(distinct-values((xs:double('NaN'), xs:double('NaN'))))", "1")]
    [TestCase("deep-equal((1, 2), (1, 2))", "true")]
    [TestCase("deep-equal((1, 2), (1, 3))", "false")]
    [TestCase("deep-equal(1, (1, 1))", "false")]
    [TestCase("deep-equal('a', 'A', '" + Html + "')", "true")]
    [TestCase("deep-equal((), ())", "true")]
    public void Evaluates(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [Test]
    public void UnknownCollation_RaisesFOCH0002()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("compare('a', 'b', 'urn:nope')"));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FOCH0002"));
    }
}
