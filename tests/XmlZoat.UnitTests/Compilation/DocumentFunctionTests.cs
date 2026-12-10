using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class DocumentFunctionTests
{
    private sealed class MemoryResolver : IResourceResolver, ICollectionResolver
    {
        public Dictionary<string, string> Files { get; } = new();

        public Dictionary<string, string[]> Collections { get; } = new();

        public List<string> Requests { get; } = new();

        public Stream? Open(ResourceRequest request)
        {
            Requests.Add(request.AbsoluteUri);
            return Files.TryGetValue(request.AbsoluteUri, out string? text) ? new MemoryStream(Encoding.UTF8.GetBytes(text)) : null;
        }

        public IReadOnlyList<string>? ResolveCollection(string? collectionUri) =>
            Collections.TryGetValue(collectionUri ?? string.Empty, out string[]? list) ? list : null;
    }

    private static MemoryResolver Resolver()
    {
        var r = new MemoryResolver();
        r.Files["mem:/dir/a.xml"] = "<a><x>1</x></a>";
        r.Files["mem:/dir/b.xml"] = "<b/>";
        r.Files["mem:/dir/bad.xml"] = "<a><unclosed></a>";
        r.Collections[string.Empty] = new[] { "mem:/dir/a.xml", "mem:/dir/b.xml" };
        r.Collections["mem:/named"] = new[] { "mem:/dir/b.xml", "mem:/dir/b.xml" };
        return r;
    }

    private static string Run(string expression, MemoryResolver? resolver = null, string? baseUri = null)
    {
        var context = new StaticContext { BaseUri = baseUri, ResourceResolver = resolver, CollectionResolver = resolver };
        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    [TestCase("doc('mem:/dir/a.xml')/a/x/string()", "1")]
    [TestCase("doc('mem:/dir/a.xml#frag')/a/x/string()", "1")]
    [TestCase("doc('a.xml')/a/x/string()", "1")]
    [TestCase("doc('../dir/a.xml')/a/x/string()", "1")]
    [TestCase("count(doc(()))", "0")]
    [TestCase("doc('mem:/dir/a.xml') is doc('mem:/dir/a.xml')", "true")]
    [TestCase("doc('mem:/dir/a.xml') is doc('a.xml')", "true")]
    [TestCase("doc-available('mem:/dir/a.xml')", "true")]
    [TestCase("doc-available('mem:/dir/none.xml')", "false")]
    [TestCase("doc-available('mem:/dir/bad.xml')", "false")]
    [TestCase("doc-available(())", "false")]
    [TestCase("count(collection())", "2")]
    [TestCase("collection()[1]/a/x/string()", "1")]
    [TestCase("count(collection('mem:/named'))", "1")]
    [TestCase("collection()[2] is doc('b.xml')", "true")]
    public void Documents(string expression, string expected) =>
        Assert.That(Run(expression, Resolver(), "mem:/dir/q.xml"), Is.EqualTo(expected));

    [Test]
    public void Doc_FetchesEachUriOncePerExecution()
    {
        MemoryResolver resolver = Resolver();

        Run("(doc('a.xml'), doc('a.xml'), doc('mem:/dir/a.xml'))/a/x/string()", resolver, "mem:/dir/q.xml");

        Assert.That(resolver.Requests, Is.EqualTo(new[] { "mem:/dir/a.xml" }));
    }

    [TestCase("doc('mem:/dir/none.xml')", "FODC0002")]
    [TestCase("doc('mem:/dir/bad.xml')", "FODC0002")]
    [TestCase("collection('mem:/missing')", "FODC0002")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression, Resolver(), "mem:/dir/q.xml"));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Doc_WithARelativeUriAndNoBase_RaisesFODC0002()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("doc('a.xml')", Resolver()));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
    }

    [Test]
    public void ByDefaultNothingCanBeFetched()
    {
        Assert.Multiple(() =>
        {
            var ex = Assert.Catch<XmlZoatException>(() => Run("doc('file:///etc/passwd')"));
            Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
            Assert.That(Run("doc-available('http://example.com/x.xml')"), Is.EqualTo("false"));
            var noCollection = Assert.Catch<XmlZoatException>(() => Run("collection()"));
            Assert.That(noCollection!.ErrorCode.LocalName, Is.EqualTo("FODC0002"));
        });
    }

    [Test]
    public void FileSystemResolver_ReadsOnlyInsideTheAllowedDirectories()
    {
        string root = Path.Combine(Path.GetTempPath(), "xmlzoat-" + Path.GetRandomFileName());
        string allowed = Path.Combine(root, "allowed");
        Directory.CreateDirectory(allowed);
        File.WriteAllText(Path.Combine(allowed, "in.xml"), "<in/>");
        File.WriteAllText(Path.Combine(root, "out.xml"), "<out/>");
        try
        {
            var resolver = new FileSystemResourceResolver(allowed);
            string Uri(string path) => new System.Uri(path).AbsoluteUri;

            Assert.Multiple(() =>
            {
                using (Stream? ok = resolver.Open(new ResourceRequest(Uri(Path.Combine(allowed, "in.xml")))))
                {
                    Assert.That(ok, Is.Not.Null);
                }

                Assert.That(resolver.Open(new ResourceRequest(Uri(Path.Combine(root, "out.xml")))), Is.Null);
                Assert.That(resolver.Open(new ResourceRequest(Uri(Path.Combine(allowed, "..", "out.xml")))), Is.Null);
                Assert.That(resolver.Open(new ResourceRequest(Uri(Path.Combine(allowed, "missing.xml")))), Is.Null);
                Assert.That(resolver.Open(new ResourceRequest("http://example.com/in.xml")), Is.Null);
            });

            var context = new StaticContext { ResourceResolver = resolver };
            CompiledExpression compiled = XPathCompiler.Compile("name(doc('" + Uri(Path.Combine(allowed, "in.xml")) + "')/*)", context);
            Assert.That(compiled.Evaluate(compiled.CreateDynamicContext())[0].GetStringValue(), Is.EqualTo("in"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
