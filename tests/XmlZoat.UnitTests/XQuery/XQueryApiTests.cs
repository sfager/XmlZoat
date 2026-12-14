using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>The public XQuery API: compile once, evaluate many times, values in and out, serialization.</summary>
[TestFixture]
public class XQueryApiTests
{
    private sealed class Modules : IXQueryModuleResolver
    {
        public IReadOnlyList<XQueryModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
            namespaceUri == "urn:lib"
                ? new[] { new XQueryModuleSource("module namespace l = 'urn:lib'; declare function l:twice($x) { $x * 2 };", "file:///lib.xq") }
                : Array.Empty<XQueryModuleSource>();
    }

    [Test]
    public void Evaluate_ReturnsTypedItems()
    {
        XdmValue result = XQueryExecutable.Compile("(1, 'a', 2.5, true(), xs:double(1.5))").CreateEvaluator().Evaluate();
        Assert.That(result.Count, Is.EqualTo(5));
        Assert.That(((XdmAtomicValue)result[0]).AsInt64(), Is.EqualTo(1));
        Assert.That(((XdmAtomicValue)result[1]).AsString(), Is.EqualTo("a"));
        Assert.That(((XdmAtomicValue)result[2]).AsDecimal(), Is.EqualTo(2.5m));
        Assert.That(((XdmAtomicValue)result[3]).AsBoolean(), Is.True);
        Assert.That(((XdmAtomicValue)result[4]).AsDouble(), Is.EqualTo(1.5));
        Assert.That(((XdmAtomicValue)result[0]).TypeName.LocalName, Is.EqualTo("integer"));
    }

    [Test]
    public void Evaluate_WrongConversionThrows()
    {
        XdmValue result = XQueryExecutable.Compile("'a'").CreateEvaluator().Evaluate();
        Assert.Throws<InvalidCastException>(() => ((XdmAtomicValue)result[0]).AsInt64());
    }

    [Test]
    public void ContextItem_IsTheDocument()
    {
        XdmNode doc = XdmDocument.Parse("<order><line sku='a' qty='5'/><line sku='b' qty='20'/></order>");
        XdmValue result = XQueryExecutable.Compile("//line[@qty > 10]/@sku").CreateEvaluator().WithContextItem(doc).Evaluate();
        Assert.That(result.Count, Is.EqualTo(1));
        var attribute = (XdmNode)result[0];
        Assert.That(attribute.Kind, Is.EqualTo(XdmNodeKind.Attribute));
        Assert.That(attribute.Name!.LocalName, Is.EqualTo("sku"));
        Assert.That(attribute.StringValue, Is.EqualTo("b"));
        Assert.That(attribute.Parent!.Name!.LocalName, Is.EqualTo("line"));
    }

    [Test]
    public void ExternalVariables_AreSuppliedPerEvaluator()
    {
        var options = new XQueryOptions();
        var name = new XdmQName(string.Empty, "n");
        options.ExternalVariables.Add(name);
        XQueryExecutable q = XQueryExecutable.Compile("declare variable $n external; $n * 2", options);
        XdmValue a = q.CreateEvaluator().WithVariable(name, new XdmValue(XdmAtomicValue.FromInt64(4))).Evaluate();
        XdmValue b = q.CreateEvaluator().WithVariable(name, new XdmValue(XdmAtomicValue.FromInt64(10))).Evaluate();
        Assert.That(((XdmAtomicValue)a[0]).AsInt64(), Is.EqualTo(8));
        Assert.That(((XdmAtomicValue)b[0]).AsInt64(), Is.EqualTo(20));
    }

    [Test]
    public void ExternalVariable_Undeclared_IsRejected()
    {
        XQueryEvaluator evaluator = XQueryExecutable.Compile("1").CreateEvaluator();
        Assert.Throws<ArgumentException>(() => evaluator.WithVariable(new XdmQName(string.Empty, "x"), XdmValue.Empty));
    }

    [Test]
    public void ExternalVariable_NotSupplied_IsADynamicError()
    {
        var options = new XQueryOptions();
        options.ExternalVariables.Add(new XdmQName(string.Empty, "n"));
        var ex = Assert.Throws<XmlZoatDynamicException>(() => XQueryExecutable.Compile("declare variable $n external; $n", options).CreateEvaluator().Evaluate());
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPDY0002"));
    }

    [Test]
    public void StaticError_IsRaisedAtCompileTime()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XQueryExecutable.Compile("1 +"));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPST0003"));
    }

    [Test]
    public void Namespaces_AreInScope()
    {
        var options = new XQueryOptions();
        options.Namespaces["p"] = "urn:p";
        XdmValue result = XQueryExecutable.Compile("namespace-uri(<p:a/>)", options).CreateEvaluator().Evaluate();
        Assert.That(result[0].StringValue, Is.EqualTo("urn:p"));
    }

    [Test]
    public void Modules_ComeFromTheResolver()
    {
        var options = new XQueryOptions { ModuleResolver = new Modules() };
        XdmValue result = XQueryExecutable.Compile("import module namespace l = 'urn:lib'; l:twice(21)", options).CreateEvaluator().Evaluate();
        Assert.That(((XdmAtomicValue)result[0]).AsInt64(), Is.EqualTo(42));
    }

    [Test]
    public void Modules_WithoutAResolverAreNotFound()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XQueryExecutable.Compile("import module namespace l = 'urn:lib'; 1"));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XQST0059"));
    }

    [Test]
    public void Executable_IsSharedByManyThreads()
    {
        XQueryExecutable q = XQueryExecutable.Compile("sum(for $i in 1 to 100 return $i)");
        var results = new long[8];
        var threads = Enumerable.Range(0, results.Length).Select(i => new Thread(() => results[i] = ((XdmAtomicValue)q.CreateEvaluator().Evaluate()[0]).AsInt64())).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.That(results, Is.All.EqualTo(5050));
    }

    [Test]
    public void Serialize_UsesTheQueryOptions()
    {
        const string query = "declare option output:indent 'yes'; declare option output:omit-xml-declaration 'yes'; <a><b/></a>";
        string text = XQueryExecutable.Compile("declare namespace output = 'http://www.w3.org/2010/xslt-xquery-serialization'; " + query).CreateEvaluator().SerializeToString();
        Assert.That(text, Is.EqualTo("<a>\n  <b/>\n</a>"));
    }

    [Test]
    public void Serialize_ParametersOverrideTheQuery()
    {
        string text = XQueryExecutable.Compile("<a/>").CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
        Assert.That(text, Is.EqualTo("<a/>"));
    }

    [Test]
    public void Serialize_ToAStream_UsesTheEncoding()
    {
        using var stream = new MemoryStream();
        XQueryExecutable.Compile("'é'").CreateEvaluator().Serialize(stream, new Dictionary<string, string> { ["method"] = "text", ["encoding"] = "ISO-8859-1" }, CancellationToken.None);
        Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 0xE9 }));
    }

    [Test]
    public void Serialize_LoneAttribute_IsSENR0001()
    {
        var ex = Assert.Throws<XmlZoatSerializationException>(() => XQueryExecutable.Compile("attribute a { 'x' }").CreateEvaluator().SerializeToString());
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("SENR0001"));
    }

    [Test]
    public void Serialize_InvalidParameter_FailsBeforeTheQueryRuns()
    {
        var ex = Assert.Throws<XmlZoatSerializationException>(() => XQueryExecutable.Compile("error()").CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["indent"] = "maybe" }));
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("SEPM0016"));
    }

    [Test]
    public void Evaluate_Cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => XQueryExecutable.Compile("sum(1 to 1000000)").CreateEvaluator().Evaluate(cts.Token));
    }

    [Test]
    public void Documents_ResolveThroughTheResolver()
    {
        var options = new XQueryOptions { Resolver = new Docs() };
        XdmValue result = XQueryExecutable.Compile("string(doc('file:///d.xml')/d)", options).CreateEvaluator().Evaluate();
        Assert.That(result[0].StringValue, Is.EqualTo("v"));
    }

    private sealed class Docs : IResourceResolver
    {
        public Stream? Open(ResourceRequest request) =>
            request.AbsoluteUri == "file:///d.xml" ? new MemoryStream(Encoding.UTF8.GetBytes("<d>v</d>")) : null;
    }
}
