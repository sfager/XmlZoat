using System.IO;
using System.Xml;
using System.Xml.Linq;
using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Benchmarks.Xml;

/// <summary>Parse and build (design.md Section 13): text into the compact tree, against the BCL's readers and trees.</summary>
[MemoryDiagnoser]
public class ParseBenchmarks
{
    private string _xml = string.Empty;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [GlobalSetup]
    public void Setup() => _xml = SampleDocument.Generate(Items);

    [Benchmark(Baseline = true, Description = "XmlReader: scan only")]
    public int XmlReaderScan()
    {
        int nodes = 0;
        using var reader = XmlReader.Create(new StringReader(_xml));
        while (reader.Read())
        {
            nodes++;
        }

        return nodes;
    }

    [Benchmark(Description = "XmlZoat: parse into TinyTree")]
    public object XmlZoatLoad() => XmlReaderParser.Load(_xml);

    [Benchmark(Description = "XDocument.Parse")]
    public object XDocumentParse() => XDocument.Parse(_xml);

    [Benchmark(Description = "XmlDocument.Load")]
    public object XmlDocumentLoad()
    {
        var doc = new XmlDocument { XmlResolver = null };
        using XmlReader reader = XmlReader.Create(new StringReader(_xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        doc.Load(reader);
        return doc;
    }
}
