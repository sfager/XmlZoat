using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>Static errors a prolog raises about its imports: XQST0058, XQST0047 (XQuery 1.0 §4.10, §4.11) and XQST0034 (§4.15).</summary>
[TestFixture]
public class PrologImportConflictTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'>
  <xs:simpleType name='Size'><xs:restriction base='xs:integer'/></xs:simpleType>
  <xs:simpleType name='Sizes'><xs:list itemType='xs:integer'/></xs:simpleType>
</xs:schema>";

    private static void Compile(string query)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        XQueryExecutable.Compile(query, options);
    }

    [TestCase("import schema 'urn:t'; import schema 'urn:t'; 1", "XQST0058")]
    [TestCase("import schema 'urn:none'; import schema 'urn:none'; 1", "XQST0058")]
    [TestCase("import module namespace a = 'urn:none'; import module namespace b = 'urn:none'; 1", "XQST0047")]
    [TestCase("import schema namespace t = 'urn:t'; declare function t:Size($a) { $a }; 1", "XQST0034")]
    public void AFaultOfTheProlog_IsRaised(string query, string code)
    {
        // Act
        TestDelegate act = () => Compile(query);

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>().With.Property("ErrorCode").Property("LocalName").EqualTo(code));
    }

    [TestCase("declare function t:Size($a, $b) { $a }; 1")]
    [TestCase("declare function t:Size() { 1 }; 1")]
    [TestCase("declare function t:Sizes($a) { $a }; 1")]
    [TestCase("declare function t:Other($a) { $a }; 1")]
    public void AFunctionThatNoConstructorFunctionHasTheSignatureOf_Compiles(string declaration)
    {
        // Act
        TestDelegate act = () => Compile("import schema namespace t = 'urn:t'; " + declaration);

        // Assert
        Assert.That(act, Throws.Nothing);
    }
}
