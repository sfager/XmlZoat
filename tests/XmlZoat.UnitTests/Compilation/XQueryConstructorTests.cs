using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>Node constructors (XQuery 1.0 §3.7): computed constructors, content rules and namespace fixup.</summary>
[TestFixture]
public class XQueryConstructorTests
{
    private static string Run(string query)
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        CompiledExpression compiled = XPathCompiler.CompileModule(query, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string query)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(query), query);
        return ex!.ErrorCode.LocalName;
    }

    [TestCase("name(element a {})", "a")]
    [TestCase("string(element a { 'x', 'y' })", "x y")]
    [TestCase("string(element a { 1, 2 })", "1 2")]
    [TestCase("string(element a { 1 } )", "1")]
    [TestCase("string(element a { (1, 2), 'z' })", "1 2 z")]
    [TestCase("string(element a { 1, element b { 2 }, 3 })", "123")]
    [TestCase("name(element { 'p' } {})", "p")]
    [TestCase("name(element { xs:QName('xs:foo') } {})", "xs:foo")]
    [TestCase("namespace-uri(element { xs:QName('xs:foo') } {})", "http://www.w3.org/2001/XMLSchema")]
    [TestCase("count(element a { attribute b { 'v' }, attribute c { 'w' } }/@*)", "2")]
    [TestCase("string(element a { attribute b { 'v' } }/@b)", "v")]
    [TestCase("string(attribute b { 1, 2, 3 })", "1 2 3")]
    [TestCase("name(attribute { 'q' } { })", "q")]
    [TestCase("string(text { 'a', 'b' })", "a b")]
    [TestCase("count(text { () })", "0")]
    [TestCase("string(comment { 'hi' })", "hi")]
    [TestCase("string(processing-instruction t { '  data' })", "data")]
    [TestCase("name(processing-instruction { 'tgt' } { 'd' })", "tgt")]
    [TestCase("string(document { element a { 'x' }, 'y' })", "xy")]
    [TestCase("count(document { element a {}, element b {} }/*)", "2")]
    [TestCase("count(element a { document { element b {}, element c {} } }/*)", "2")]
    [TestCase("count(element a { 'x', text { 'y' } }/text())", "1")]
    [TestCase("string(element a { 'x', text { 'y' } })", "xy")]
    [TestCase("empty(element a {}/..)", "true")]
    [TestCase("empty(text { 'x' }/..)", "true")]
    [TestCase("empty(attribute a { 'x' }/..)", "true")]
    [TestCase("local-name(root(element a { element b {} }/b))", "a")]
    [TestCase("element a {} is element a {}", "false")]
    [TestCase("count(for $i in 1 to 3 return element a {})", "3")]
    [TestCase("count((for $i in 1 to 3 return element a {}) | ())", "3")]
    [TestCase("let $e := element a {} return $e is $e", "true")]
    [TestCase("string(element a { element b { 'x' } }/b)", "x")]
    [TestCase("count(element a { (element b {})/self::b }/b)", "1")]
    public void Constructor_Evaluates(string query, string expected) => Assert.That(Run(query), Is.EqualTo(expected));

    [TestCase("element a { 1, attribute b { 'v' } }", "XQTY0024")]
    [TestCase("element a { 'x', attribute b { 'v' } }", "XQTY0024")]
    [TestCase("element a { attribute b { 'v' }, attribute b { 'w' } }", "XQDY0025")]
    [TestCase("document { attribute b { 'v' } }", "XPTY0004")]
    [TestCase("comment { 'a--b' }", "XQDY0072")]
    [TestCase("comment { 'a-' }", "XQDY0072")]
    [TestCase("processing-instruction t { 'a?>b' }", "XQDY0026")]
    [TestCase("processing-instruction { 'a b' } { 'x' }", "XQDY0041")]
    [TestCase("processing-instruction { 'XML' } { 'x' }", "XQDY0064")]
    [TestCase("element { 'a b' } {}", "XQDY0074")]
    [TestCase("element { 'zz:a' } {}", "XQDY0074")]
    [TestCase("element { 1 } {}", "XPTY0004")]
    [TestCase("element { ('a', 'b') } {}", "XPTY0004")]
    [TestCase("element { () } {}", "XPTY0004")]
    [TestCase("attribute { 'xmlns' } { 'u' }", "XQDY0044")]
    [TestCase("attribute { xs:QName('xs:x') } { }, attribute xmlns { 'u' }", "XQDY0044")]
    public void Constructor_Errors(string query, string code) => Assert.That(ErrorOf(query), Is.EqualTo(code));

    [TestCase("count(document { element a { element element {} } }/a/element)", "1")]
    [TestCase("count(document { element a { element text {} } }/a/text)", "1")]
    [TestCase("count(document { element a { text { 'x' } } }/a/text())", "1")]
    public void Names_ThatAreNotConstructors_StillParse(string query, string expected) => Assert.That(Run(query), Is.EqualTo(expected));
}

/// <summary>Direct constructors (XQuery 1.0 §3.7.1): element content, attributes, namespace declarations and boundary whitespace.</summary>
[TestFixture]
public class XQueryDirectConstructorTests
{
    private static string Run(string query)
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        CompiledExpression compiled = XPathCompiler.CompileModule(query, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string query)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(query), query);
        return ex!.ErrorCode.LocalName;
    }

    [TestCase("name(<a/>)", "a")]
    [TestCase("string(<a>x</a>)", "x")]
    [TestCase("string(<a>x{1+1}y</a>)", "x2y")]
    [TestCase("string(<a>{1}{2}</a>)", "12")]
    [TestCase("string(<a>{1, 2}</a>)", "1 2")]
    [TestCase("string(<a><b>x</b><c>y</c></a>)", "xy")]
    [TestCase("string(<a>{{x}}</a>)", "{x}")]
    [TestCase("string(<a>&lt;&amp;&gt;&#65;&#x42;</a>)", "<&>AB")]
    [TestCase("string(<a><![CDATA[<x>&]]></a>)", "<x>&")]
    [TestCase("string(<a> </a>)", "")]
    [TestCase("string(<a> {1} </a>)", "1")]
    [TestCase("string(<a>&#32;</a>)", " ")]
    [TestCase("string(<a><![CDATA[ ]]></a>)", " ")]
    [TestCase("declare boundary-space preserve; string(<a> </a>)", " ")]
    [TestCase("string(<a>  x  </a>)", "  x  ")]
    [TestCase("string(<a b='1'/>/@b)", "1")]
    [TestCase("string(<a b=\"x{1+1}y\"/>/@b)", "x2y")]
    [TestCase("string(<a b='it''s'/>/@b)", "it's")]
    [TestCase("string(<a b='{{x}}'/>/@b)", "{x}")]
    [TestCase("string(<a b='&lt;&#65;'/>/@b)", "<A")]
    [TestCase("string(<a b='x   y'/>/@b)", "x   y")]
    [TestCase("string(<a b='{1,2}'/>/@b)", "1 2")]
    [TestCase("string(<a b='{1}{2}'/>/@b)", "12")]
    [TestCase("count(<a b='1' c='2'/>/@*)", "2")]
    [TestCase("string(<!-- hi -->)", " hi ")]
    [TestCase("string(<?t data ?>)", "data ")]
    [TestCase("name(<?t data?>)", "t")]
    [TestCase("count(<a><!--c--><?p d?>x</a>/node())", "3")]
    [TestCase("namespace-uri(<a xmlns='urn:x'/>)", "urn:x")]
    [TestCase("namespace-uri(<p:a xmlns:p='urn:x'/>)", "urn:x")]
    [TestCase("namespace-uri(<a xmlns='urn:x'><b/></a>/*)", "urn:x")]
    [TestCase("namespace-uri(<a xmlns='urn:x'><b xmlns=''/></a>/*)", "")]
    [TestCase("declare namespace p = 'urn:p'; namespace-uri(<p:a/>)", "urn:p")]
    [TestCase("declare default element namespace 'urn:d'; namespace-uri(<a/>)", "urn:d")]
    [TestCase("declare namespace p = 'urn:p'; namespace-uri(<a p:x='1'/>/@*)", "urn:p")]
    [TestCase("string(<a xmlns:p='urn:p'>{ element { xs:QName('p:b') } {} }</a>/*/namespace-uri())", "urn:p")]
    [TestCase("count(in-scope-prefixes(<a xmlns:p='urn:p'/>)[. = 'p'])", "1")]
    [TestCase("string(<a>{ <b>x</b> }</a>)", "x")]
    [TestCase("count(<a>{ for $i in 1 to 3 return <b/> }</a>/b)", "3")]
    [TestCase("string(<a>{ (<b>1</b>, <b>2</b>)[2] }</a>)", "2")]
    [TestCase("string(<a b='1'>{ <c d='2'/>/@d }</a>/@d)", "2")]
    [TestCase("empty(<a/>/..)", "true")]
    [TestCase("count(<a/>/(.|..))", "1")]
    [TestCase("string(<a><b/>text<c/></a>/text())", "text")]
    [TestCase("string(<a>{ 'x' }{ 'y' }</a>)", "xy")]
    [TestCase("string(<a>x{ () }y</a>)", "xy")]
    [TestCase("string(<a>{ document { <b>q</b> } }</a>)", "q")]
    [TestCase("<a/> is <a/>", "false")]
    [TestCase("count(<a><b/></a>/b/..)", "1")]
    [TestCase("string(<a>\r\nx</a>)", "\nx")]
    [TestCase("string(<a b='x\ty'/>/@b)", "x y")]
    [TestCase("1 < 2", "true")]
    [TestCase("for $x in (1,2) return <a>{$x}</a>/string()", "1|2")]
    public void Direct_Evaluates(string query, string expected) => Assert.That(Run(query), Is.EqualTo(expected));

    [TestCase("<a>", "XPST0003")]
    [TestCase("<a></b>", "XPST0003")]
    [TestCase("<a b='1' b='2'/>", "XQST0040")]
    [TestCase("<a b='1' c='1' b='2'/>", "XQST0040")]
    [TestCase("declare namespace p = 'u'; declare namespace q = 'u'; <a p:b='1' q:b='2'/>", "XQST0040")]
    [TestCase("<a b='{1}' xmlns:c='{2}'/>", "XQST0022")]
    [TestCase("<a xmlns:p='x' xmlns:p='y'/>", "XQST0071")]
    [TestCase("<a xmlns:p=''/>", "XQST0085")]
    [TestCase("<a xmlns:xmlns='x'/>", "XQST0070")]
    [TestCase("<a xmlns:xml='x'/>", "XQST0070")]
    [TestCase("<a>}</a>", "XPST0003")]
    [TestCase("<a>{</a>", "XPST0003")]
    [TestCase("<a b='<'/>", "XPST0003")]
    [TestCase("<a b='}'/>", "XPST0003")]
    [TestCase("<a>&foo;</a>", "XPST0003")]
    [TestCase("<a>&#0;</a>", "XQST0090")]
    [TestCase("<a:b/>", "XPST0081")]
    [TestCase("<a b/>", "XPST0003")]
    [TestCase("<a b=1/>", "XPST0003")]
    [TestCase("<a><!-- x -- y --></a>", "XPST0003")]
    [TestCase("<?xml x?>", "XPST0003")]
    [TestCase("<a>{ 1 }<b/>{ attribute c {} }</a>", "XQTY0024")]
    [TestCase("<a>x{ attribute c { 1 } }</a>", "XQTY0024")]
    public void Direct_Errors(string query, string code) => Assert.That(ErrorOf(query), Is.EqualTo(code));
}
