using System.IO;
using System.Xml;
using System.Xml.Linq;
using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.Core.Items;
using XmlZoat.Serialization;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Benchmarks.Xml;

/// <summary>Serialization to the XML method (design.md Section 13), against <c>XmlWriter</c> over a loaded tree.</summary>
[MemoryDiagnoser]
public class SerializationBenchmarks
{
    private NodeItem _root = null!;
    private XDocument _xdoc = null!;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        string xml = SampleDocument.Generate(Items);
        _root = NodeItem.Root(XmlReaderParser.Load(xml));
        _xdoc = XDocument.Parse(xml);
    }

    [Benchmark(Baseline = true, Description = "XDocument.Save via XmlWriter")]
    public int XmlWriterOverXDocument()
    {
        using var sw = new StringWriter();
        using (var writer = XmlWriter.Create(sw, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            _xdoc.Save(writer);
        }

        return sw.GetStringBuilder().Length;
    }

    [Benchmark(Description = "XmlZoat: Serializer (xml method)")]
    public int XmlZoatSerializer() => Serializer.ToString(_root).Length;
}
