using System.IO;
using System.Xml;
using System.Xml.Schema;
using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;

namespace XmlZoat.Benchmarks.Schema;

/// <summary>
/// Strict XSD 1.0 validation of the <see cref="SampleDocument"/> text. The <c>System.Xml</c> side is a validating
/// <c>XmlReader</c>, which builds no tree; XmlZoat's result also carries the validated document.
/// </summary>
[MemoryDiagnoser]
public class ValidationBenchmarks
{
    private const string SchemaText = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
 <xs:element name='site'>
  <xs:complexType><xs:sequence>
   <xs:element name='regions'><xs:complexType><xs:sequence>
    <xs:element name='region' maxOccurs='unbounded'><xs:complexType>
     <xs:sequence><xs:element ref='item' minOccurs='0' maxOccurs='unbounded'/></xs:sequence>
     <xs:attribute name='name' type='xs:NCName' use='required'/>
    </xs:complexType></xs:element>
   </xs:sequence></xs:complexType></xs:element>
   <xs:element name='people'><xs:complexType><xs:sequence>
    <xs:element name='person' minOccurs='0' maxOccurs='unbounded'><xs:complexType>
     <xs:sequence><xs:element name='name' type='xs:string'/><xs:element name='emailaddress' type='xs:token'/></xs:sequence>
     <xs:attribute name='id' type='xs:ID' use='required'/>
    </xs:complexType></xs:element>
   </xs:sequence></xs:complexType></xs:element>
  </xs:sequence></xs:complexType>
 </xs:element>
 <xs:element name='item'>
  <xs:complexType>
   <xs:sequence>
    <xs:element name='name' type='xs:string'/>
    <xs:element name='description'><xs:complexType><xs:sequence>
     <xs:element name='text'><xs:complexType mixed='true'><xs:choice minOccurs='0' maxOccurs='unbounded'>
      <xs:element name='keyword' type='xs:string'/><xs:element name='emph' type='xs:string'/>
     </xs:choice></xs:complexType></xs:element>
    </xs:sequence></xs:complexType></xs:element>
    <xs:element name='price'><xs:simpleType><xs:restriction base='xs:decimal'><xs:minInclusive value='0'/><xs:fractionDigits value='2'/></xs:restriction></xs:simpleType></xs:element>
    <xs:element name='quantity' type='xs:positiveInteger'/>
   </xs:sequence>
   <xs:attribute name='id' type='xs:ID' use='required'/>
   <xs:attribute name='featured'><xs:simpleType><xs:restriction base='xs:string'><xs:enumeration value='yes'/></xs:restriction></xs:simpleType></xs:attribute>
  </xs:complexType>
 </xs:element>
</xs:schema>";

    private string _xml = string.Empty;
    private XmlReaderSettings _settings = null!;
    private SchemaSet _schema = null!;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _xml = SampleDocument.Generate(Items);

        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (XmlReader reader = XmlReader.Create(new StringReader(SchemaText)))
        {
            schemas.Add(null, reader);
        }

        schemas.Compile();
        _settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = schemas };
        _settings.ValidationEventHandler += (_, e) => throw e.Exception;

        _schema = SchemaSet.Parse(SchemaText, SchemaVersion.Xsd10);

        // Both must accept the document, or the two times measure different work.
        SystemXml();
        SchemaValidationResult result = _schema.Validate(_xml);
        if (!result.IsValid)
        {
            throw new System.InvalidOperationException("XmlZoat rejects the benchmark document: " + result.Message);
        }
    }

    [Benchmark(Baseline = true, Description = "XmlReader + XmlSchemaSet")]
    public int SystemXml()
    {
        int nodes = 0;
        using XmlReader reader = XmlReader.Create(new StringReader(_xml), _settings);
        while (reader.Read())
        {
            nodes++;
        }

        return nodes;
    }

    [Benchmark(Description = "XmlZoat strict validation")]
    public bool XmlZoat() => _schema.Validate(_xml).IsValid;
}
