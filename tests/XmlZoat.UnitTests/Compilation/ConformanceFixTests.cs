using System.Linq;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>Behaviours the QT3 XPath 2.0 run found missing or wrong, each pinned with a unit test.</summary>
[TestFixture]
public class ConformanceFixTests
{
    private static string Run(string expression, string? baseUri = null)
    {
        var context = new StaticContext { BaseUri = baseUri };
        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string expression)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression, "http://example.com/base/"));
        return ex!.ErrorCode.LocalName;
    }

    // F&O 1.0 §7.4.6: fn:normalize-unicode.
    [TestCase("string-to-codepoints(normalize-unicode('Å'))", "197")]
    [TestCase("string-to-codepoints(normalize-unicode('Å', 'NFD'))", "65|778")]
    [TestCase("string-to-codepoints(normalize-unicode('Å', ' nfd '))", "65|778")]
    [TestCase("string-to-codepoints(normalize-unicode('ﬁ', 'NFKC'))", "102|105")]
    [TestCase("normalize-unicode((), 'NFC')", "")]
    [TestCase("string-to-codepoints(normalize-unicode('Å', ''))", "65|778")]
    public void NormalizeUnicode(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("normalize-unicode('a', 'FULLY-NORMALIZED')")]
    [TestCase("normalize-unicode('a', 'NFX')")]
    public void NormalizeUnicode_WithAnUnsupportedForm_RaisesFOCH0003(string expression) =>
        Assert.That(ErrorOf(expression), Is.EqualTo("FOCH0003"));

    // F&O 1.0 §14.2: fn:nilled.
    [TestCase("count(nilled(()))", "0")]
    public void Nilled(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    // XPath 2.0 §3.3: ranges are xs:integer, which is unbounded.
    [TestCase("1000000000000000000000 to 1000000000000000000002", "1000000000000000000000|1000000000000000000001|1000000000000000000002")]
    [TestCase("-1000000000000000000001 to -1000000000000000000000", "-1000000000000000000001|-1000000000000000000000")]
    [TestCase("9223372036854775806 to 9223372036854775809", "9223372036854775806|9223372036854775807|9223372036854775808|9223372036854775809")]
    [TestCase("1000000000000000000000 = 1000000000000000000000 to 1000000000000010000003", "true")]
    [TestCase("1000000000000000020001 = 1000000000000000000000 to 1000000000000010000003", "true")]
    [TestCase("1000000000000000000000 < 1000000000000000000000 to 1000000000000500000003", "true")]
    public void Ranges_BeyondLong(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    // F&O 1.0 §10.6.4–§10.6.7: scaling a day-time duration.
    [TestCase("xs:dayTimeDuration('P3D') div xs:double('INF')", "PT0S")]
    [TestCase("xs:dayTimeDuration('P3D') div xs:double('-INF')", "PT0S")]
    [TestCase("xs:dayTimeDuration('PT0S') div xs:double('1.7976931348623157E308')", "PT0S")]
    [TestCase("xs:dayTimeDuration('PT0S') * xs:double('-1.7976931348623157E308')", "PT0S")]
    public void DayTimeDuration_Scaling(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("xs:dayTimeDuration('P3D') * xs:double('INF')", "FODT0002")]
    [TestCase("xs:dayTimeDuration('P9223372036854775807D') div xs:dayTimeDuration('PT0.000000001S')", "FOAR0002")]
    public void DayTimeDuration_Overflow(string expression, string code) =>
        Assert.That(ErrorOf(expression), Is.EqualTo(code));

    // F&O 1.0 §8.1: fn:resolve-uri.
    [TestCase("resolve-uri('http://www.example.com/a', '')", "http://www.example.com/a")]
    [TestCase("resolve-uri('http://www.example.com/a.html', 'b.html')", "http://www.example.com/a.html")]
    [TestCase("resolve-uri('c', 'http://example.com/a/b')", "http://example.com/a/c")]
    public void ResolveUri(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("resolve-uri(':', 'http://www.example.com/')")]
    [TestCase("resolve-uri('x', 'http:%%')")]
    [TestCase("resolve-uri('b.html', 'http://www.example.com/a.html#fragment')")]
    [TestCase("resolve-uri('b.html', 'a/relative/base')")]
    public void ResolveUri_WithInvalidArguments_RaisesFORG0002(string expression) =>
        Assert.That(ErrorOf(expression), Is.EqualTo("FORG0002"));

    // XPath 2.0 §3.1.5: there is no constructor function for a name that is not a concrete atomic type.
    [TestCase("xs:NOTATION('a:b')")]
    [TestCase("xs:anyAtomic('1')")]
    [TestCase("xs:anyAtomicType('1')")]
    [TestCase("xs:unsignedInteger(1)")]
    public void ConstructorFunction_ForANonType_RaisesXPST0017(string expression) =>
        Assert.That(ErrorOf(expression), Is.EqualTo("XPST0017"));
}

/// <summary>More behaviours the QT3 run found wrong: sequence functions, casts and the parser.</summary>
[TestFixture]
public class ConformanceFixTests2
{
    private static string Run(string expression)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string expression)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));
        return ex!.ErrorCode.LocalName;
    }

    [TestCase("count(subsequence(1 to 10, xs:double('-INF')))", "10")]
    [TestCase("count(subsequence(1 to 10, xs:double('-INF'), xs:double('INF')))", "0")]
    [TestCase("count(subsequence(1 to 10, 8))", "3")]
    [TestCase("max((xs:anyURI('http://a.com'), xs:anyURI('http://b.com'))) instance of xs:anyURI", "true")]
    [TestCase("min((xs:anyURI('http://b.com'), xs:anyURI('http://a.com')))", "http://a.com")]
    [TestCase("for $v in 'ABC' return $v castable as xs:QName", "false")]
    [TestCase("'ABC' castable as xs:QName", "true")]
    [TestCase("string(xs:float(-12345678.56789e0))", "-1.2345679E7")]
    [TestCase("adjust-date-to-timezone(xs:date('2002-03-07-07:00'), xs:dayTimeDuration('-PT10H'))", "2002-03-06-10:00")]
    [TestCase("adjust-date-to-timezone(xs:date('2002-03-07-07:00'), xs:dayTimeDuration('-PT5H'))", "2002-03-07-05:00")]
    [TestCase("string-to-codepoints(upper-case(codepoints-to-string((223, 181))))", "83|83|924")]
    [TestCase("string-to-codepoints(lower-case(codepoints-to-string(304)))", "105|775")]
    [TestCase("string-to-codepoints(lower-case(codepoints-to-string((453, 456, 459, 498))))", "454|457|460|499")]
    [TestCase("string-to-codepoints(upper-case(codepoints-to-string((453, 456, 459, 498))))", "452|455|458|497")]
    [TestCase("string-to-codepoints(normalize-unicode(codepoints-to-string((101, 64976, 770))))", "101|64976|770")]
    [TestCase("string-to-codepoints(normalize-unicode(codepoints-to-string((101, 770, 64976, 101, 770))))", "234|64976|234")]
    public void Evaluates(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("max(QName('example.com/', 'ncname'))", "FORG0006")]
    [TestCase("max(xs:duration('P1Y1M1D'))", "FORG0006")]
    [TestCase("for $v in 'ABC' return $v cast as xs:QName", "XPTY0004")]
    [TestCase("document-node(1)", "XPST0003")]
    [TestCase("document-node(*)", "XPST0003")]
    [TestCase("document-uri()", "XPST0017")]
    [TestCase("schema-element(notBound:ncname)", "XPST0081")]
    [TestCase("document-node(schema-element(notBound:ncname))", "XPST0081")]
    [TestCase("doc(':/')", "FODC0005")]
    [TestCase("999999999999999999999999999999999999999999999999.1", "FOAR0002")]
    public void RaisesErrors(string expression, string code) =>
        Assert.That(ErrorOf(expression), Is.EqualTo(code));
}
