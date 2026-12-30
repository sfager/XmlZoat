using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>typeswitch, ordered and unordered, extension expressions and validate (XQuery 1.0 §3.12 to §3.14).</summary>
[TestFixture]
public class XQueryTypeswitchTests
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

    [TestCase("typeswitch (1) case xs:string return 's' case xs:integer return 'i' default return 'd'", "i")]
    [TestCase("typeswitch ('a') case xs:string return 's' case xs:integer return 'i' default return 'd'", "s")]
    [TestCase("typeswitch (1.5) case xs:string return 's' case xs:integer return 'i' default return 'd'", "d")]
    [TestCase("typeswitch (()) case empty-sequence() return 'e' default return 'd'", "e")]
    [TestCase("typeswitch ((1, 2)) case xs:integer return 'one' case xs:integer+ return 'many' default return 'd'", "many")]
    [TestCase("typeswitch (5) case $x as xs:integer return $x + 1 default return 0", "6")]
    [TestCase("typeswitch ((1, 2)) case $x as xs:integer+ return sum($x) default $y return count($y)", "3")]
    [TestCase("typeswitch ('a') case xs:integer return 1 default $y return concat($y, '!')", "a!")]
    [TestCase("typeswitch (<a/>) case element() return 'el' default return 'd'", "el")]
    [TestCase("typeswitch (<a/>) case $n as node() return name($n) default return 'd'", "a")]
    [TestCase("for $v in (1, 'a', <b/>) return typeswitch ($v) case xs:integer return 'i' case xs:string return 's' default return 'n'", "i|s|n")]
    [TestCase("let $x := 'outer' return (typeswitch (1) case $x as xs:integer return $x default return 0, $x)", "1|outer")]
    [TestCase("ordered { (3, 1, 2) }", "3|1|2")]
    [TestCase("unordered { count((3, 1, 2)) }", "3")]
    [TestCase("count(unordered { (1, 2) }[. > 1])", "1")]
    [TestCase("(# ex:pragma some content #) { 1 + 1 }", "2")]
    [TestCase("(# ex:a #) (# ex:b text #) { 'x' }", "x")]
    [TestCase("declare namespace ex = 'urn:ex'; (# ex:p #) { 'y' }", "y")]
    [TestCase("string(validate lax { <a>x</a> })", "x")]
    [TestCase("name(validate lax { <a/> })", "a")]
    [TestCase("count((validate lax { document { <a/> } })/a)", "1")]
    [TestCase("validate lax { <a/> } is validate lax { <a/> }", "false")]
    public void Evaluates(string query, string expected)
    {
        // The pragma tests use a prefix that has to be declared.
        string full = query.Contains("ex:") && !query.Contains("declare namespace") ? "declare namespace ex = 'urn:ex'; " + query : query;
        Assert.That(Run(full), Is.EqualTo(expected));
    }

    [TestCase("typeswitch (1) default return 0", "XPST0003")]
    [TestCase("typeswitch (1) case xs:integer return 1", "XPST0003")]
    [TestCase("typeswitch (1) case xs:integer return 1 default return", "XPST0003")]
    [TestCase("typeswitch (1) case $x xs:integer return 1 default return 0", "XPST0003")]
    [TestCase("typeswitch (1) case xs:integer return $x default return 0", "XPST0008")]
    [TestCase("typeswitch (1) case $x as xs:integer return 1 default return $x", "XPST0008")]
    [TestCase("typeswitch (1) case xs:nosuch return 1 default return 0", "XPST0051")]
    [TestCase("ordered { }", "XPST0003")]
    [TestCase("(# nsx:p #) { 1 }", "XPST0081")]
    [TestCase("(# name content #) { 1 }", "XPST0081")]
    [TestCase("declare namespace ex = 'urn:ex'; (# ex:p #) { }", "XQST0079")]
    [TestCase("declare namespace ex = 'urn:ex'; (# ex:p content", "XPST0003")]
    [TestCase("validate { 1 }", "XQTY0030")]
    [TestCase("validate lax { (<a/>, <b/>) }", "XQTY0030")]
    [TestCase("validate lax { <a b='1'/>/@b }", "XQTY0030")]
    [TestCase("validate strict { <a/> }", "XQDY0084")]
    public void Fails(string query, string code) => Assert.That(ErrorOf(query), Is.EqualTo(code));
}
