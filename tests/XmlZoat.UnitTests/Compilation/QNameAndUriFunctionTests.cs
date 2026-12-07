using System.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class QNameAndUriFunctionTests
{
    private const string Doc = "<e xmlns:p=\"urn:p\" xmlns=\"urn:d\" xml:base=\"http://x/y/\"><c/><d xml:base=\"z/\"><f/></d></e>";

    private static string Run(string expression, string? xml = null, string? baseUri = null)
    {
        var context = new StaticContext { BaseUri = baseUri };
        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        var ctx = compiled.CreateDynamicContext();
        if (xml is not null)
        {
            ctx.SetFocus(NodeItem.Root(XmlReaderParser.Load(xml)), 1, 1);
        }

        return string.Join("|", compiled.Evaluate(ctx).Select(i => i.GetStringValue()));
    }

    [TestCase("local-name-from-QName(QName('urn:x', 'p:loc'))", "loc")]
    [TestCase("prefix-from-QName(QName('urn:x', 'p:loc'))", "p")]
    [TestCase("count(prefix-from-QName(QName('urn:x', 'loc')))", "0")]
    [TestCase("namespace-uri-from-QName(QName('urn:x', 'p:loc'))", "urn:x")]
    [TestCase("namespace-uri-from-QName(QName('', 'loc'))", "")]
    [TestCase("QName('urn:x', 'p:loc')", "p:loc")]
    [TestCase("QName('urn:x', 'p:loc') eq QName('urn:x', 'q:loc')", "true")]
    [TestCase("count(local-name-from-QName(()))", "0")]
    public void QNameFunctions(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("resolve-QName('p:a', /*:e)", "p:a")]
    [TestCase("namespace-uri-from-QName(resolve-QName('p:a', /*:e))", "urn:p")]
    [TestCase("namespace-uri-from-QName(resolve-QName('a', /*:e))", "urn:d")]
    [TestCase("count(resolve-QName((), /*:e))", "0")]
    [TestCase("namespace-uri-for-prefix('p', /*:e)", "urn:p")]
    [TestCase("namespace-uri-for-prefix('', /*:e)", "urn:d")]
    [TestCase("namespace-uri-for-prefix('xml', /*:e)", "http://www.w3.org/XML/1998/namespace")]
    [TestCase("count(namespace-uri-for-prefix('nope', /*:e))", "0")]
    [TestCase("count(in-scope-prefixes(/*:e))", "3")]
    [TestCase("'p' = in-scope-prefixes(/*:e)", "true")]
    public void NamespaceFunctions(string expression, string expected) => Assert.That(Run(expression, Doc), Is.EqualTo(expected));

    [TestCase("g", "http://a/b/c/g")]
    [TestCase("./g", "http://a/b/c/g")]
    [TestCase("g/", "http://a/b/c/g/")]
    [TestCase("/g", "http://a/g")]
    [TestCase("//g", "http://g")]
    [TestCase("?y", "http://a/b/c/d;p?y")]
    [TestCase("g?y", "http://a/b/c/g?y")]
    [TestCase("#s", "http://a/b/c/d;p?q#s")]
    [TestCase("g#s", "http://a/b/c/g#s")]
    [TestCase("", "http://a/b/c/d;p?q")]
    [TestCase(".", "http://a/b/c/")]
    [TestCase("./", "http://a/b/c/")]
    [TestCase("..", "http://a/b/")]
    [TestCase("../", "http://a/b/")]
    [TestCase("../g", "http://a/b/g")]
    [TestCase("../..", "http://a/")]
    [TestCase("../../g", "http://a/g")]
    [TestCase("../../../g", "http://a/g")]
    [TestCase("g;x?y#s", "http://a/b/c/g;x?y#s")]
    [TestCase("http://other/x", "http://other/x")]
    public void ResolveUri_Rfc3986Examples(string relative, string expected) =>
        Assert.That(Run("resolve-uri('" + relative + "', 'http://a/b/c/d;p?q')"), Is.EqualTo(expected));

    [Test]
    public void ResolveUri_UsesTheStaticBaseUri()
    {
        Assert.That(Run("resolve-uri('x.xml')", baseUri: "http://h/dir/f.xml"), Is.EqualTo("http://h/dir/x.xml"));
    }

    [TestCase("encode-for-uri('http://www.example.com/00/Weather/CA/Los%20Angeles#ocean')", "http%3A%2F%2Fwww.example.com%2F00%2FWeather%2FCA%2FLos%2520Angeles%23ocean")]
    [TestCase("encode-for-uri('100% organic')", "100%25%20organic")]
    [TestCase("encode-for-uri('a-b_c.d~e')", "a-b_c.d~e")]
    [TestCase("iri-to-uri('http://www.example.com/00/Weather/CA/Los%20Angeles#ocean')", "http://www.example.com/00/Weather/CA/Los%20Angeles#ocean")]
    [TestCase("iri-to-uri('http://www.example.com/~bébé')", "http://www.example.com/~b%C3%A9b%C3%A9")]
    [TestCase("escape-html-uri('http://www.example.com/00/Weather/CA/Los Angeles#ocean')", "http://www.example.com/00/Weather/CA/Los Angeles#ocean")]
    [TestCase("escape-html-uri('http://www.example.com/~bébé')", "http://www.example.com/~b%C3%A9b%C3%A9")]
    [TestCase("encode-for-uri(codepoints-to-string(128512))", "%F0%9F%98%80")]
    [TestCase("encode-for-uri(())", "")]
    public void Encoding(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("base-uri(/*:e)", "http://x/y/")]
    [TestCase("base-uri(/*:e/*:c)", "http://x/y/")]
    [TestCase("base-uri(/*:e/*:d/*:f)", "http://x/y/z/")]
    [TestCase("count(document-uri(/))", "0")]
    [TestCase("count(base-uri(/))", "0")]
    public void BaseUri(string expression, string expected) => Assert.That(Run(expression, Doc), Is.EqualTo(expected));

    [Test]
    public void StaticBaseUri_ReportsTheStaticContext()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Run("static-base-uri()", baseUri: "http://h/f.xml"), Is.EqualTo("http://h/f.xml"));
            Assert.That(Run("count(static-base-uri())"), Is.EqualTo("0"));
        });
    }

    [TestCase("QName('', 'p:loc')", "FOCA0002")]
    [TestCase("QName('urn:x', '1bad')", "FOCA0002")]
    [TestCase("resolve-QName('nope:a', /*:e)", "FONS0004")]
    [TestCase("resolve-QName('1bad', /*:e)", "FOCA0002")]
    [TestCase("resolve-uri('a', 'relative/base')", "FORG0002")]
    [TestCase("resolve-uri('a')", "FONS0005")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression, Doc));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }
}
