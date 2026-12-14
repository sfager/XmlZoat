using System.Linq;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>Small XQuery 1.0 conformance fixes of the Phase 4 close-out: lone slash, character references, IDs, generate-id.</summary>
[TestFixture]
public class XQueryCloseoutTests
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

    [TestCase("count(document { <a>1</a> }[/ < 5])")]
    [TestCase("count(document { <a>1</a> }[/<a])")]
    [TestCase("count(document { <a>1</a> }[/<a div 3])")]
    public void LeadingLoneSlash_FollowedByLessThan_IsASyntaxError(string query) =>
        Assert.That(ErrorOf(query), Is.EqualTo("XPST0003"));

    [Test]
    public void LeadingLoneSlash_FollowedByAConstructor_IsAStep() =>
        Assert.That(Run("let $d := document { <a>1</a> } return count($d[/<a/>])"), Is.EqualTo("1"));

    [TestCase("'&#4294967542;'")]
    [TestCase("'&#xFF000000F6;'")]
    [TestCase("'&#18446744073709551862;'")]
    [TestCase("'&#0;'")]
    public void CharacterReference_BeyondUnicode_IsXQST0090(string query) =>
        Assert.That(ErrorOf(query), Is.EqualTo("XQST0090"));

    [TestCase("'&#xzz;'")]
    [TestCase("'&#;'")]
    public void CharacterReference_Malformed_IsASyntaxError(string query) =>
        Assert.That(ErrorOf(query), Is.EqualTo("XPST0003"));

    [Test]
    public void Id_FindsAConstructedXmlId() =>
        Assert.That(Run("let $d := document { <e><b xml:id=\"foo\"/><c/></e> } return id('foo', $d)/name()"), Is.EqualTo("b"));

    [Test]
    public void Id_NormalizesTheXmlIdValue() =>
        Assert.That(Run("let $d := document { <e><b xml:id=\" a1 \">x</b></e> } return id('a1', $d)/string()"), Is.EqualTo("x"));

    [TestCase("generate-id(<a/>)")]
    [TestCase("element-with-id('a', document { <a/> })")]
    public void XQuery30Functions_AreNotInXQuery10(string query) =>
        Assert.That(ErrorOf(query), Is.EqualTo("XPST0017"));

    [TestCase("prefix-from-QName(node-name(attribute {QName('http://www.w3.org/XML/1998/namespace', 'attr')} {()}))", "xml")]
    [TestCase("count(text {()})", "0")]
    public void Constructors_Closeout(string query, string expected) =>
        Assert.That(Run(query), Is.EqualTo(expected));

    [TestCase("declare copy-namespaces preserve, no-inherit; let $c := <c xmlns:q='urn:q'/> return in-scope-prefixes(<p xmlns:a='urn:a'>{$c}</p>/c)", "q|xml")]
    [TestCase("declare copy-namespaces preserve, inherit; let $c := <c xmlns:q='urn:q'/> return in-scope-prefixes(<p xmlns:a='urn:a'>{$c}</p>/c)", "a|q|xml")]
    [TestCase("declare copy-namespaces no-preserve, no-inherit; let $c := <c xmlns:q='urn:q'/> return in-scope-prefixes(<p xmlns:a='urn:a'>{$c}</p>/c)", "xml")]
    [TestCase("declare copy-namespaces preserve, no-inherit; declare namespace a = 'urn:a'; in-scope-prefixes(<a:p>{<a:c/>}</a:p>/*)", "a|xml")]
    [TestCase("declare copy-namespaces preserve, no-inherit; in-scope-prefixes(<p xmlns='urn:d'>{<c xmlns='urn:e'/>}</p>/*)", "|xml")]
    public void CopyNamespaces_NoInherit(string query, string expected) =>
        Assert.That(string.Join("|", Run(query).Split('|').OrderBy(s => s, System.StringComparer.Ordinal)), Is.EqualTo(expected));

    [Test]
    public void ComputedAttribute_XmlPrefixOnAnotherNamespace_IsXQDY0044() =>
        Assert.That(ErrorOf("attribute {QName('urn:x', 'xml:a')} {1}"), Is.EqualTo("XQDY0044"));
}
