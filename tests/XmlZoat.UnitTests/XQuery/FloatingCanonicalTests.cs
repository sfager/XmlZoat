using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>The facets of a user-defined <c>xs:double</c> or <c>xs:float</c> type apply to its canonical lexical form.</summary>
[TestFixture]
public class FloatingCanonicalTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t'>
  <xs:simpleType name='Canon'><xs:restriction base='xs:double'><xs:pattern value='-?[0-9]+\.[0-9]+E-?[0-9]+'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='CanonF'><xs:restriction base='xs:float'><xs:pattern value='-?[0-9]+\.[0-9]+E-?[0-9]+'/></xs:restriction></xs:simpleType>
</xs:schema>";

    private static string Run(string query)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile("import schema namespace t = 'urn:t'; " + query, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("93.7 castable as t:Canon", "true")]
    [TestCase("-93.7 castable as t:Canon", "true")]
    [TestCase("0.0e0 castable as t:Canon", "true")]
    [TestCase("-0.0e0 castable as t:Canon", "true")]
    [TestCase("1.5e-7 castable as t:Canon", "true")]
    [TestCase("12345e0 castable as t:Canon", "true")]
    [TestCase("xs:float('2.5') castable as t:CanonF", "true")]
    public void ADoubleOrFloat_IsCheckedInItsCanonicalForm(string query, string expected)
    {
        // Arrange and Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
