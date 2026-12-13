using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>The XQuery 1.0 prolog and main module (XQuery 1.0 §4): declarations, user functions and prolog variables.</summary>
[TestFixture]
public class XQueryPrologTests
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

    [TestCase("1 + 2", "3")]
    [TestCase("xquery version \"1.0\"; 1 + 2", "3")]
    [TestCase("xquery version '1.0' encoding 'utf-8'; 7", "7")]
    [TestCase("declare namespace p = 'urn:p'; declare variable $p:x := 4; $p:x * 2", "8")]
    [TestCase("declare default function namespace 'urn:f'; declare function double($a) { $a * 2 }; double(4)", "8")]
    [TestCase("declare function local:fact($n as xs:integer) as xs:integer { if ($n le 1) then 1 else $n * local:fact($n - 1) }; local:fact(10)", "3628800")]
    [TestCase("declare function local:even($n) { if ($n = 0) then true() else local:odd($n - 1) }; declare function local:odd($n) { if ($n = 0) then false() else local:even($n - 1) }; local:even(10)", "true")]
    [TestCase("declare function local:later() { $x }; declare variable $x := 5; local:later()", "5")]
    [TestCase("declare variable $a := 1; declare variable $b := $a + 1; $b", "2")]
    [TestCase("declare function local:f($x as xs:double) { $x }; local:f(3)", "3")]
    [TestCase("declare function local:f($x as xs:string?) { string-length($x) }; local:f(())", "0")]
    [TestCase("declare function local:f() as item()* { (1, 2, 3) }; count(local:f())", "3")]
    [TestCase("declare boundary-space preserve; declare ordering unordered; declare construction strip; declare default order empty greatest; declare copy-namespaces no-preserve, inherit; 1", "1")]
    [TestCase("declare base-uri 'http://example.com/a/'; static-base-uri()", "http://example.com/a/")]
    [TestCase("declare option local:x 'y'; 1", "1")]
    [TestCase("'a&amp;b&#x41;&lt;'", "a&bA<")]
    public void Module_Evaluates(string query, string expected) => Assert.That(Run(query), Is.EqualTo(expected));

    [TestCase("xquery version '3.0'; 1", "XQST0031")]
    [TestCase("xquery version '1.0' encoding '1x'; 1", "XQST0087")]
    [TestCase("declare namespace p = 'a'; declare namespace p = 'b'; 1", "XQST0033")]
    [TestCase("declare namespace xml = 'urn:x'; 1", "XQST0070")]
    [TestCase("declare base-uri 'a'; declare base-uri 'b'; 1", "XQST0032")]
    [TestCase("declare boundary-space preserve; declare boundary-space strip; 1", "XQST0068")]
    [TestCase("declare ordering ordered; declare ordering unordered; 1", "XQST0065")]
    [TestCase("declare construction preserve; declare construction strip; 1", "XQST0067")]
    [TestCase("declare default order empty least; declare default order empty greatest; 1", "XQST0069")]
    [TestCase("declare copy-namespaces preserve, inherit; declare copy-namespaces preserve, inherit; 1", "XQST0055")]
    [TestCase("declare default element namespace 'a'; declare default element namespace 'b'; 1", "XQST0066")]
    [TestCase("declare default collation 'urn:no-such'; 1", "XQST0038")]
    [TestCase("declare variable $x := 1; declare variable $x := 2; $x", "XQST0049")]
    [TestCase("declare function local:f() { 1 }; declare function local:f() { 2 }; 1", "XQST0034")]
    [TestCase("declare function local:f($a, $a) { 1 }; 1", "XQST0039")]
    [TestCase("declare default function namespace ''; declare function f() { 1 }; 1", "XQST0060")]
    [TestCase("declare function f() { 1 }; 1", "XQST0045")]
    [TestCase("declare function fn:f() { 1 }; 1", "XQST0045")]
    [TestCase("declare variable $x := $x + 1; $x", "XPST0008")]
    [TestCase("declare variable $v := local:f(); declare function local:f() { $v }; 1", "XQST0054")]
    [TestCase("declare variable $v := local:f(); declare function local:f() { local:g() }; declare function local:g() { $v }; 1", "XQST0054")]
    [TestCase("declare default function namespace 'http://www.w3.org/XML/1998/namespace'; 1", "XQST0070")]
    [TestCase("declare variable $x external; $x", "XPDY0002")]
    [TestCase("declare variable $x as xs:integer := 'a'; $x", "XPTY0004")]
    [TestCase("declare function local:f($a as xs:integer) { $a }; local:f('a')", "XPTY0004")]
    [TestCase("declare function local:f() as xs:integer { 'a' }; local:f()", "XPTY0004")]
    [TestCase("declare function local:f() { .  }; local:f()", "XPDY0002")]
    [TestCase("declare namespace p = 'u'; declare variable $v := 1; declare namespace q = 'v'; 1", "XPST0003")]
    [TestCase("declare variable $v := 1; 1 2", "XPST0003")]
    [TestCase("declare variable $v := 1;", "XPST0003")]
    [TestCase("'&bogus;'", "XPST0003")]
    [TestCase("'&#0;'", "XQST0090")]
    [TestCase("1/namespace::x", "XPST0003")]
    public void Module_Errors(string query, string code) => Assert.That(ErrorOf(query), Is.EqualTo(code));

    [Test]
    public void VariableInitializers_SeeTheContextItemOfTheQuery()
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        CompiledExpression compiled = XPathCompiler.CompileModule("declare variable $v := string(.); concat($v, '!')", context);
        var dynamic = compiled.CreateDynamicContext();
        dynamic.SetFocus(XmlZoat.Core.Items.StringValue.Of("ctx"), 1, 1);

        Assert.That(compiled.Evaluate(dynamic).Single().GetStringValue(), Is.EqualTo("ctx!"));
    }

    [Test]
    public void HostVariables_AreVisibleInFunctions()
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        int slot = context.DeclareVariable(new XdmQName(string.Empty, "h"));
        CompiledExpression compiled = XPathCompiler.CompileModule("declare function local:f() { $h + 1 }; local:f()", context);
        var dynamic = compiled.CreateDynamicContext();
        dynamic.EnsureSlots(compiled.SlotCount);
        dynamic.Variables[slot] = new XmlZoat.Expressions.Runtime.SequenceValue(new Item[] { IntegerValue.Of(41) });

        Assert.That(compiled.Evaluate(dynamic).Single().GetStringValue(), Is.EqualTo("42"));
    }

    [Test]
    public void TheCallersStaticContext_IsNotChangedByTheProlog()
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        XPathCompiler.CompileModule("declare namespace zz = 'urn:zz'; declare default element namespace 'urn:e'; 1", context);

        Assert.That(context.LookupNamespace("zz"), Is.Null);
        Assert.That(context.DefaultElementNamespace, Is.EqualTo(string.Empty));
    }

    [Test]
    public void UnboundedRecursion_RaisesACatchableError()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("declare function local:f($n) { local:f($n + 1) + 1 }; local:f(1)"));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FOER0000"));
    }

    [Test]
    public void DeepButFiniteRecursion_Completes() =>
        Assert.That(Run("declare function local:sum($n) { if ($n = 0) then 0 else $n + local:sum($n - 1) }; local:sum(300)"), Is.EqualTo("45150"));
}
