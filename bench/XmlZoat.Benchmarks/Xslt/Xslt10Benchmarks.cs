using System.IO;
using System.Xml;
using System.Xml.XPath;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.Compatibility;
using XmlZoat.Xslt;
using BclTransform = System.Xml.Xsl.XslCompiledTransform;
using FacadeTransform = XmlZoat.Compatibility.XslCompiledTransform;

namespace XmlZoat.Benchmarks.Xslt;

/// <summary>The stylesheets and sizes that the XSLT 1.0 benchmarks share.</summary>
public abstract class Xslt10Base
{
    [Params("identity", "dispatch", "keys", "sort", "recursion", "strings", "numbers", "table")]
    public string Workload { get; set; } = string.Empty;

    internal static XmlReader Read(string xml) => XmlReader.Create(new StringReader(xml));

    internal static void Require(string ours, string theirs, string workload)
    {
        if (ours != theirs)
        {
            int at = 0;
            while (at < ours.Length && at < theirs.Length && ours[at] == theirs[at])
            {
                at++;
            }

            throw new System.InvalidOperationException(
                "The engines disagree on '" + workload + "' at character " + at + ": XmlZoat '" + Around(ours, at) + "', System.Xml '" + Around(theirs, at) + "'.");
        }
    }

    internal static string Normalize(string output) => output.Replace("\r\n", "\n").Replace(" />", "/>");

    private static string Around(string text, int at) =>
        text.Substring(System.Math.Max(0, at - 40), System.Math.Min(80, text.Length - System.Math.Max(0, at - 40)));
}

/// <summary>
/// XSLT 1.0 transforms against <c>System.Xml.Xsl.XslCompiledTransform</c>. "Transform" runs each engine over a tree that it has
/// already built; "End to end" reads the source text, transforms it and writes the result through the same calls on both.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class Xslt10Benchmarks : Xslt10Base
{
    private string _xml = string.Empty;
    private BclTransform _bcl = null!;
    private FacadeTransform _facade = null!;
    private XsltExecutable _executable = null!;
    private XPathDocument _bclSource = null!;
    private XdmNode _source = null!;

    // 20,000 waits for the quadratic cases recorded in docs/benchmarks.md (template dispatch and xsl:number) to be fixed.
    [Params(1_000, 4_000)]
    public int Items { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _xml = SampleDocument.Generate(Items);
        string stylesheet = Xslt10Workloads.Stylesheet(Workload);

        _bcl = new BclTransform();
        using (XmlReader reader = Read(stylesheet))
        {
            _bcl.Load(reader);
        }

        _facade = new FacadeTransform(CompatibilityProfile.MatchBcl);
        using (XmlReader reader = Read(stylesheet))
        {
            _facade.Load(reader);
        }

        _executable = XsltExecutable.Compile(stylesheet);
        using (XmlReader reader = Read(_xml))
        {
            _bclSource = new XPathDocument(reader, XmlSpace.Preserve);
        }

        _source = XdmDocument.Parse(_xml);

        CheckOutputs();
    }

    // The engines are compared on a small document, whatever size is measured: some workloads take many seconds at the larger size.
    private void CheckOutputs()
    {
        string xml = SampleDocument.Generate(200);
        var expected = new StringWriter();
        using (XmlReader reader = Read(xml))
        {
            _bcl.Transform(reader, null, expected);
        }

        // The native API writes as the specification asks; System.Xml puts a space in an empty element (docs/compatibility.md).
        Require(Normalize(_executable.CreateTransformer().TransformToString(XdmDocument.Parse(xml))), Normalize(expected.ToString()), Workload);

        var facade = new StringWriter();
        using (XmlReader reader = Read(xml))
        {
            _facade.Transform(reader, null, facade);
        }

        Require(facade.ToString(), expected.ToString(), Workload);
    }

    [BenchmarkCategory("Transform")]
    [Benchmark(Baseline = true, Description = "System.Xml.Xsl")]
    public string SystemXmlTransform()
    {
        var output = new StringWriter();
        _bcl.Transform(_bclSource, null, output);
        return output.ToString();
    }

    [BenchmarkCategory("Transform")]
    [Benchmark(Description = "XmlZoat")]
    public string XmlZoatTransform() => _executable.CreateTransformer().TransformToString(_source);

    [BenchmarkCategory("EndToEnd")]
    [Benchmark(Baseline = true, Description = "System.Xml.Xsl")]
    public string SystemXmlEndToEnd()
    {
        var output = new StringWriter();
        using XmlReader reader = Read(_xml);
        _bcl.Transform(reader, null, output);
        return output.ToString();
    }

    [BenchmarkCategory("EndToEnd")]
    [Benchmark(Description = "XmlZoat facade")]
    public string XmlZoatEndToEnd()
    {
        var output = new StringWriter();
        using XmlReader reader = Read(_xml);
        _facade.Transform(reader, null, output);
        return output.ToString();
    }
}

/// <summary>Stylesheet compilation, reported apart from transformation.</summary>
[MemoryDiagnoser]
public class Xslt10CompileBenchmarks : Xslt10Base
{
    private string _stylesheet = string.Empty;

    [GlobalSetup]
    public void Setup() => _stylesheet = Xslt10Workloads.Stylesheet(Workload);

    [Benchmark(Baseline = true, Description = "System.Xml.Xsl: load")]
    public object SystemXml()
    {
        var transform = new BclTransform();
        using XmlReader reader = Read(_stylesheet);
        transform.Load(reader);
        return transform;
    }

    [Benchmark(Description = "XmlZoat facade: load")]
    public object XmlZoat()
    {
        var transform = new FacadeTransform(CompatibilityProfile.MatchBcl);
        using XmlReader reader = Read(_stylesheet);
        transform.Load(reader);
        return transform;
    }
}
