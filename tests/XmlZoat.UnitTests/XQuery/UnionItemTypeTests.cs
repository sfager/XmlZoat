using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>Each item of a typed value has the member type of a union that validates it (XDM 1.0 §3.3.1.2).</summary>
[TestFixture]
public class UnionItemTypeTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:simpleType name='word'><xs:restriction base='xs:string'><xs:length value='3'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='digit'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='either'><xs:union memberTypes='digit word'/></xs:simpleType>
  <xs:simpleType name='digits'><xs:list itemType='digit'/></xs:simpleType>
  <xs:element name='listOfUnion'><xs:simpleType><xs:list itemType='either'/></xs:simpleType></xs:element>
  <xs:element name='unionWithList'><xs:simpleType><xs:union memberTypes='digits word'/></xs:simpleType></xs:element>
</xs:schema>";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile("import schema default element namespace ''; " + body, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("for $v in data(validate { <listOfUnion>one 1</listOfUnion> }) return ($v instance of word, $v instance of digit)", "true false false true")]
    [TestCase("for $v in data(validate { <unionWithList>1 2</unionWithList> }) return $v instance of digit", "true true")]
    public void TheItems_HaveTheMemberType(string body, string expected)
    {
        // Act
        string result = Run(body);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
