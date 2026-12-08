using System.Linq;
using XmlZoat.Core;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.RegexTranslation;

[TestFixture]
public class RegexFunctionTests
{
    private static string Run(string expression)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    [TestCase("matches('abracadabra', 'bra')", "true")]
    [TestCase("matches('abracadabra', '^a.*a$')", "true")]
    [TestCase("matches('abracadabra', '^bra')", "false")]
    [TestCase("matches('abc', 'B', 'i')", "true")]
    [TestCase("matches('a\nb', 'a.b')", "false")]
    [TestCase("matches('a\nb', 'a.b', 's')", "true")]
    [TestCase("matches('a\nb', '^b$')", "false")]
    [TestCase("matches('a\nb', '^b$', 'm')", "true")]
    [TestCase("matches('abc', 'a b c', 'x')", "true")]
    [TestCase("matches((), 'a')", "false")]
    [TestCase("matches('x', '')", "true")]
    [TestCase("matches('aa', '(a)\\1')", "true")]
    [TestCase("matches('ab', '(a)\\1')", "false")]
    [TestCase("matches('abc', '[a-c-[b]]+')", "true")]
    [TestCase("matches('b', '^[a-c-[b]]$')", "false")]
    [TestCase("matches('b', '^[^a-c]$')", "false")]
    [TestCase("matches('5', '^\\d$')", "true")]
    [TestCase("matches(' ', '^\\s$')", "true")]
    [TestCase("matches('a', '^\\p{L}$')", "true")]
    [TestCase("matches('1', '^\\P{L}$')", "true")]
    [TestCase("matches('é', '^\\p{IsLatin-1Supplement}$')", "true")]
    [TestCase("matches('a:b', '^\\i\\c*$')", "true")]
    [TestCase("matches('x', '^x{1}$')", "true")]
    [TestCase("matches('xxx', '^x{2,}$')", "true")]
    [TestCase("matches('x', '^x{2,3}$')", "false")]
    [TestCase("matches(codepoints-to-string(128512), '^.$')", "true")]
    [TestCase("matches(codepoints-to-string(128512), '^\\p{So}$')", "true")]
    [TestCase("matches(codepoints-to-string(128512), '^[^a]$')", "true")]
    public void Matches(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("replace('abracadabra', 'bra', '*')", "a*cada*")]
    [TestCase("replace('abracadabra', 'a.*?a', '*')", "*c*bra")]
    [TestCase("replace('abracadabra', 'a(.)', 'a$1$1')", "abbraccaddabbra")]
    [TestCase("replace('AAAA', 'A+', 'b')", "b")]
    [TestCase("replace('AAAA', 'A+?', 'b')", "bbbb")]
    [TestCase("replace('darted', '^(.*?)d(.*)$', '$1c$2')", "carted")]
    [TestCase("replace('abc', 'b', '\\$')", "a$c")]
    [TestCase("replace('abc', 'b', '\\\\')", "a\\c")]
    [TestCase("replace('abc', '(b)', '$2')", "ac")]
    [TestCase("replace('abc', '(b)', '$10')", "ab0c")]
    [TestCase("replace('abc', 'B', 'x', 'i')", "axc")]
    [TestCase("replace((), 'a', 'b')", "")]
    public void Replace(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("tokenize('a, b,c', ',\\s*')", "a|b|c")]
    [TestCase("tokenize('abc', 'x')", "abc")]
    [TestCase("tokenize('', ',')", "")]
    [TestCase("tokenize(',a,', ',')", "|a|")]
    [TestCase("tokenize('aXbxc', 'x', 'i')", "a|b|c")]
    [TestCase("count(tokenize('', ','))", "0")]
    public void Tokenize(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("matches('a', 'a', 'q')", "FORX0001")]
    [TestCase("matches('a', '(')", "FORX0002")]
    [TestCase("matches('a', '(?:a)')", "FORX0002")]
    [TestCase("matches('a', '[b-a]')", "FORX0002")]
    [TestCase("matches('a', '\\q')", "FORX0002")]
    [TestCase("matches('a', '\\1')", "FORX0002")]
    [TestCase("matches('a', 'a)')", "FORX0002")]
    [TestCase("matches('a', '*')", "FORX0002")]
    [TestCase("matches('a', '\\p{Foo}')", "FORX0002")]
    [TestCase("replace('a', 'x*', 'y')", "FORX0003")]
    [TestCase("tokenize('a', 'x*')", "FORX0003")]
    [TestCase("replace('a', 'a', '$')", "FORX0004")]
    [TestCase("replace('a', 'a', '\\x')", "FORX0004")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }
}

/// <summary>Regular-expression behaviours the QT3 run found wrong (F&amp;O 1.0 §7.6.1).</summary>
[TestFixture]
public class RegexConformanceFixTests
{
    private static string Run(string expression)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    [TestCase("matches('hello world', 'hello\\ sworld', 'x')", "true")]
    [TestCase("matches('input', '[0-9-.]*/')", "false")]
    [TestCase("matches('a-b', '^[a-c-x]+$')", "true")]
    [TestCase("matches('aaa', 'a{2147483647}')", "false")]
    // An empty line does not exist after the final newline, so ^$ finds no match (flag 'm').
    [TestCase("matches(concat('abcd', codepoints-to-string(10), 'defg', codepoints-to-string(10)), '^$', 'm')", "false")]
    [TestCase("matches('', '^$', 'm')", "true")]
    [TestCase("matches('a\nb', '^b', 'm')", "true")]
    // Case-insensitive matching includes characters that fold together, such as the Kelvin sign.
    [TestCase("matches(codepoints-to-string(8490), '[A-Z]', 'i')", "true")]
    [TestCase("matches(codepoints-to-string(8490), 'k', 'i')", "true")]
    [TestCase("matches('m', '\\p{Lu}', 'i')", "false")]
    [TestCase("matches('M', '\\p{Lu}', 'i')", "true")]
    public void Matches(string expression, string expected) =>
        Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("matches('foo', '[^]')")]
    [TestCase("matches('foo', '[]')")]
    [TestCase("matches('abcdefghijk', '(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)(k\\11)')")]
    [TestCase("matches('abcdefghijj', '(a)(b)(c)(d)(e)(f)(g)(h)(i)(j\\10)')")]
    public void Matches_WithAnInvalidPattern_RaisesFORX0002(string expression)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FORX0002"));
    }
}
