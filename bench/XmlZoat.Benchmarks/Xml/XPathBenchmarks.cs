using System.Xml;
using System.Xml.XPath;
using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Benchmarks.Xml;

/// <summary>
/// XPath evaluation over a loaded document, with the expression compiled once and compilation reported apart
/// (design.md Section 13). The queries are valid XPath 1.0, so <c>System.Xml.XPath</c> runs the same text.
/// </summary>
[MemoryDiagnoser]
public class XPathBenchmarks
{
    private CompiledExpression _compiled = null!;
    private DynamicContext _dynamic = null!;
    private XPathNavigator _navigator = null!;
    private XPathExpression _expression = null!;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [Params(
        "count(//item)",
        "//item[@id='item500']/name",
        "sum(//item/price)",
        "count(//item[price > 50 and quantity < 5])",
        "count(//keyword/ancestor::item)")]
    public string Query { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        string xml = SampleDocument.Generate(Items);

        _compiled = XPathCompiler.Compile(Query, new StaticContext());
        _dynamic = _compiled.CreateDynamicContext();
        _dynamic.SetFocus(NodeItem.Root(XmlReaderParser.Load(xml)), 1, 1);

        var doc = new XmlDocument { XmlResolver = null };
        using (XmlReader reader = XmlReader.Create(new System.IO.StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            doc.Load(reader);
        }

        _navigator = doc.CreateNavigator()!;
        _expression = _navigator.Compile(Query);

        string ours = Describe(_compiled.Evaluate(_dynamic));
        string theirs = Describe(_navigator.Evaluate(_expression)!);
        if (ours != theirs)
        {
            throw new System.InvalidOperationException("The engines disagree on '" + Query + "': XmlZoat " + ours + ", System.Xml " + theirs + ".");
        }
    }

    private static string Describe(Item[] items) =>
        items.Length == 1 && items[0] is not NodeItem
            ? double.Parse(items[0].GetStringValue(), System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            : "nodes:" + items.Length;

    private static string Describe(object result) =>
        result is XPathNodeIterator nodes
            ? "nodes:" + nodes.Clone().Count
            : System.Convert.ToDouble(result, System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    [Benchmark(Baseline = true, Description = "System.Xml.XPath (compiled)")]
    public double SystemXml()
    {
        // A node-set result is a lazy iterator, so walk it: the engine has not done the work until it has.
        object result = _navigator.Evaluate(_expression)!;
        if (result is XPathNodeIterator nodes)
        {
            int count = 0;
            while (nodes.MoveNext())
            {
                count++;
            }

            return count;
        }

        return (double)result;
    }

    [Benchmark(Description = "XmlZoat (compiled)")]
    public int XmlZoat() => _compiled.Evaluate(_dynamic).Length;
}

/// <summary>XPath 2.0 expressions that System.Xml cannot run: XmlZoat only, to track them across builds.</summary>
[MemoryDiagnoser]
public class XPath20Benchmarks
{
    private CompiledExpression _compiled = null!;
    private DynamicContext _dynamic = null!;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [Params(
        "for $i in //item return xs:decimal($i/price) * xs:integer($i/quantity)",
        "string-join(//item[@featured]/name, ',')",
        "count(distinct-values(//item/quantity))",
        "max(//item/xs:decimal(price))",
        "count(//item[matches(name, '^Item [0-9]*5 ')])")]
    public string Query { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        _compiled = XPathCompiler.Compile(Query, new StaticContext());
        _dynamic = _compiled.CreateDynamicContext();
        _dynamic.SetFocus(NodeItem.Root(XmlReaderParser.Load(SampleDocument.Generate(Items))), 1, 1);
    }

    [Benchmark(Description = "XmlZoat XPath 2.0 (compiled)")]
    public int Evaluate() => _compiled.Evaluate(_dynamic).Length;
}

/// <summary>Compilation cost, reported separately from evaluation.</summary>
[MemoryDiagnoser]
public class XPathCompileBenchmarks
{
    private const string Expression = "//item[@featured and price > 50]/name[contains(., 'co')]/string-length(.)";
    private const string Expression10 = "//item[@featured and price > 50]/name[contains(., 'co')]";

    [Benchmark(Baseline = true, Description = "System.Xml.XPath: compile")]
    public object SystemXml() => XPathExpression.Compile(Expression10);

    [Benchmark(Description = "XmlZoat: compile (XPath 1.0 text)")]
    public object XmlZoat10() => XPathCompiler.Compile(Expression10, new StaticContext());

    [Benchmark(Description = "XmlZoat: compile (XPath 2.0 text)")]
    public object XmlZoat20() => XPathCompiler.Compile(Expression, new StaticContext());
}
