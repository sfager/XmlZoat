using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>Library modules and <c>import module</c> (XQuery 1.0 §4.2, §4.12).</summary>
[TestFixture]
public class XQueryModuleTests
{
    private sealed class Modules : IModuleResolver
    {
        private readonly Dictionary<string, string[]> _sources;

        public Modules(Dictionary<string, string[]> sources) => _sources = sources;

        public IReadOnlyList<ModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
            _sources.TryGetValue(namespaceUri, out string[]? texts)
                ? texts.Select((t, i) => new ModuleSource(t, "file:///m/" + namespaceUri.GetHashCode() + "/" + i)).ToArray()
                : System.Array.Empty<ModuleSource>();
    }

    private const string Lib = "module namespace l = 'urn:l'; declare variable $l:v := 5; declare function l:f($x) { $x + $l:v }; declare function l:g() { 'g' };";

    private static string Run(string query, params string[] libraries)
    {
        var sources = new Dictionary<string, string[]>();
        foreach (string text in libraries)
        {
            int start = text.IndexOf('\'') + 1;
            string uri = text.Substring(start, text.IndexOf('\'', start) - start);
            sources[uri] = sources.TryGetValue(uri, out string[]? existing) ? existing.Append(text).ToArray() : new[] { text };
        }

        var context = new StaticContext { Level = LanguageLevel.XQuery10, ModuleResolver = new Modules(sources) };
        CompiledExpression compiled = XPathCompiler.CompileModule(query, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string query, params string[] libraries)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(query, libraries), query);
        return ex!.ErrorCode.LocalName;
    }

    [Test]
    public void Import_FunctionAndVariable() =>
        Assert.That(Run("import module namespace m = 'urn:l'; (m:f(1), $m:v, m:g())", Lib), Is.EqualTo("6|5|g"));

    [Test]
    public void Import_WithLocationHint() =>
        Assert.That(Run("import module namespace m = 'urn:l' at 'x.xq'; m:g()", Lib), Is.EqualTo("g"));

    [Test]
    public void Import_WithoutPrefix_BindsNothing() =>
        Assert.That(Run("import module 'urn:l'; declare namespace q = 'urn:l'; q:g()", Lib), Is.EqualTo("g"));

    [Test]
    public void Library_ImportsAnother() =>
        Assert.That(
            Run(
                "import module namespace a = 'urn:a'; a:twice(2)",
                "module namespace a = 'urn:a'; import module namespace l = 'urn:l'; declare function a:twice($x) { l:f($x) * 2 };",
                Lib),
            Is.EqualTo("14"));

    [Test]
    public void Library_ImportsAreNotTransitive() =>
        Assert.That(
            ErrorOf(
                "import module namespace a = 'urn:a'; declare namespace l = 'urn:l'; l:g()",
                "module namespace a = 'urn:a'; import module namespace l = 'urn:l'; declare function a:h() { l:g() };",
                Lib),
            Is.EqualTo("XPST0017"));

    [Test]
    public void Library_ImportedVariableIsNotTransitive() =>
        Assert.That(
            ErrorOf(
                "import module namespace a = 'urn:a'; declare namespace l = 'urn:l'; $l:v",
                "module namespace a = 'urn:a'; import module namespace l = 'urn:l'; declare function a:h() { $l:v };",
                Lib),
            Is.EqualTo("XPST0008"));

    [Test]
    public void Libraries_ImportEachOther() =>
        Assert.That(
            Run(
                "import module namespace a = 'urn:a'; a:ping(3)",
                "module namespace a = 'urn:a'; import module namespace b = 'urn:b'; declare function a:ping($n) { if ($n le 0) then 'done' else b:pong($n - 1) };",
                "module namespace b = 'urn:b'; import module namespace a = 'urn:a'; declare function b:pong($n) { a:ping($n) };"),
            Is.EqualTo("done"));

    [Test]
    public void Library_VariableUsesFunction() =>
        Assert.That(
            Run(
                "import module namespace a = 'urn:a'; $a:w",
                "module namespace a = 'urn:a'; declare variable $a:w := a:f(2); declare function a:f($x) { $x * 10 };"),
            Is.EqualTo("20"));

    [Test]
    public void Library_HasItsOwnNamespaces() =>
        Assert.That(
            ErrorOf(
                "declare namespace z = 'urn:z'; import module namespace a = 'urn:a'; a:f()",
                "module namespace a = 'urn:a'; declare function a:f() { z:g() };"),
            Is.EqualTo("XPST0081"));

    [TestCase("import module namespace m = 'urn:none'; 1", "XQST0059")]
    [TestCase("import module namespace m = ''; 1", "XQST0088")]
    [TestCase("import module namespace m = 'urn:l'; import module namespace n = 'urn:l'; 1", "XQST0047")]
    [TestCase("import module namespace m = 'urn:l'; declare namespace m = 'urn:other'; 1", "XQST0033")]
    [TestCase("import module namespace xml = 'urn:l'; 1", "XQST0070")]
    [TestCase("module namespace q = 'urn:q'; 1", "XPST0003")]
    [TestCase("import module namespace m = 'urn:l'; $m:nosuch", "XPST0008")]
    public void Import_Fails(string query, string code) => Assert.That(ErrorOf(query, Lib), Is.EqualTo(code));

    [Test]
    public void Import_WrongTargetNamespace() =>
        Assert.That(ErrorOf("import module namespace m = 'urn:x'; 1", "module namespace n = 'urn:x2'; declare function n:f() { 1 };").Length, Is.GreaterThan(0));

    [TestCase("module namespace a = 'urn:a'; declare function b:f() { 1 };", "XPST0081")]
    [TestCase("module namespace a = 'urn:a'; declare namespace b = 'urn:b'; declare function b:f() { 1 };", "XQST0048")]
    [TestCase("module namespace a = 'urn:a'; declare variable $v := 1;", "XQST0048")]
    [TestCase("module namespace a = 'urn:a'; 1", "XPST0003")]
    public void Library_Fails(string library, string code) =>
        Assert.That(ErrorOf("import module namespace a = 'urn:a'; 1", library), Is.EqualTo(code));
}
