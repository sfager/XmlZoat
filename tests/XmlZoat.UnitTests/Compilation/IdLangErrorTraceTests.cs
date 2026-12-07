using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class IdLangErrorTraceTests
{
    private const string Doc = "<r><a xml:id=\"x1\" n=\"one\"/><b xml:id=\"x2\" n=\"two\"/><c xml:lang=\"en-US\"><d/></c><e xml:lang=\"fr\"/></r>";

    private const string DtdDoc =
        "<!DOCTYPE r [<!ATTLIST a k ID #IMPLIED> <!ATTLIST b ref IDREF #IMPLIED> <!ATTLIST c refs IDREFS #IMPLIED>]>" +
        "<r><a k=\"p\"/><a k=\"q\"/><b ref=\"p\"/><c refs=\"q p\"/></r>";

    private static string Run(string expression, string? xml = null, List<string>? trace = null)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        var ctx = compiled.CreateDynamicContext();
        if (xml is not null)
        {
            ctx.SetFocus(NodeItem.Root(XmlReaderParser.Load(xml)), 1, 1);
        }

        if (trace is not null)
        {
            ctx.TraceHandler = (label, items) => trace.Add(label + "=" + string.Join(",", items.Select(i => i.GetStringValue())));
        }

        return string.Join("|", compiled.Evaluate(ctx).Select(i => i is NodeItem n && n.IsAttribute ? "@" + n.LocalName : i.GetStringValue() is var s && i is NodeItem e && !e.IsAttribute ? e.LocalName : i.GetStringValue()));
    }

    [TestCase("id('x1')/@n/string()", "one")]
    [TestCase("id('x2 x1')/@n/string()", "one|two")]
    [TestCase("count(id('nope'))", "0")]
    [TestCase("count(id(('x1', 'x1')))", "1")]
    [TestCase("id('x1', /)/local-name()", "a")]
    [TestCase("/r/c/d/lang('en')", "true")]
    [TestCase("/r/c/d/lang('EN-us')", "true")]
    [TestCase("/r/c/d/lang('en-US')", "true")]
    [TestCase("/r/c/d/lang('fr')", "false")]
    [TestCase("/r/e/lang('fr')", "true")]
    [TestCase("/r/a/lang('en')", "false")]
    [TestCase("lang('e', /r/c)", "false")]
    [TestCase("lang((), /r/c)", "false")]
    public void IdAndLang(string expression, string expected) => Assert.That(Run(expression, Doc), Is.EqualTo(expected));

    [Test]
    public void IdAndIdref_UseDtdDeclaredTypes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Run("id('q')/@k/string()", DtdDoc), Is.EqualTo("q"));
            Assert.That(Run("idref('p')/name()", DtdDoc), Is.EqualTo("ref|refs"));
            Assert.That(Run("count(idref('q'))", DtdDoc), Is.EqualTo("1"));
            Assert.That(Run("count(idref('zzz'))", DtdDoc), Is.EqualTo("0"));
        });
    }

    [TestCase("error()", "FOER0000")]
    [TestCase("error(xs:QName('err:FOAR0001'))", "FOAR0001")]
    [TestCase("error(QName('urn:mine', 'm:oops'), 'bad thing')", "oops")]
    [TestCase("error((), 'no code')", "FOER0000")]
    [TestCase("1 + error(QName('urn:mine', 'x'), 'm', (1, 2))", "x")]
    [TestCase("if (true()) then 1 else error()", "")]
    public void Error(string expression, string code)
    {
        if (code.Length == 0)
        {
            Assert.That(Run(expression), Is.EqualTo("1"));
            return;
        }

        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Error_CarriesTheDescription()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("error(QName('urn:mine', 'x'), 'the description')"));

        Assert.That(ex!.Message, Does.Contain("the description"));
    }

    [Test]
    public void Trace_ReturnsItsValueAndReportsIt()
    {
        var seen = new List<string>();

        string result = Run("trace((1, 2, 3), 'nums')", trace: seen);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo("1|2|3"));
            Assert.That(seen, Is.EqualTo(new[] { "nums=1,2,3" }));
        });
    }

    [Test]
    public void Trace_WithoutAHandler_JustReturnsTheValue()
    {
        Assert.That(Run("trace('v', 'l')"), Is.EqualTo("v"));
    }
}
