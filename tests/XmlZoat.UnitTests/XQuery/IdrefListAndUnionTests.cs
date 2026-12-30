using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>fn:idref</c> over values whose IDREF type is that of a list item or a union member (XDM 1.0 §6.2.4, §6.3.4).</summary>
[TestFixture]
public class IdrefListAndUnionTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:simpleType name='RefOrNumber'><xs:union memberTypes='xs:integer xs:IDREF'/></xs:simpleType>
  <xs:simpleType name='Mixed'><xs:list itemType='RefOrNumber'/></xs:simpleType>
  <xs:element name='r'><xs:complexType><xs:sequence>
    <xs:element name='id' type='xs:ID' maxOccurs='unbounded'/>
    <xs:element name='list'><xs:complexType><xs:attribute name='v' type='Mixed'/></xs:complexType></xs:element>
    <xs:element name='union' type='RefOrNumber'/>
    <xs:element name='nillable' type='xs:IDREF' nillable='true'/>
    <xs:element name='number' type='RefOrNumber'/>
  </xs:sequence></xs:complexType></xs:element>
</xs:schema>";

    [TestCase("x1", "v")]
    [TestCase("x2", "union")]
    [TestCase("x3", "nillable")]
    [TestCase("7", "v")]
    [TestCase("9", "")]
    public void FnIdref_FindsWhatHoldsAnIdrefValue(string token, string expected)
    {
        // Arrange
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        string query = "import schema default element namespace ''; declare construction preserve; "
            + "let $d := validate lax { document { <r><id>x1</id><id>x2</id><id>x3</id><list v='7 x1'/><union>x2</union><nillable>x3</nillable><number>9</number></r> } } "
            + "return fn:string-join(for $n in fn:idref('" + token + "', $d) return name($n), ' ')";

        // Act
        string result = XQueryExecutable.Compile(query, options).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
