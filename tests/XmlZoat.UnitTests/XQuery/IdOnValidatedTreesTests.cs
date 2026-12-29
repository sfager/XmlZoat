using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>fn:id</c> and <c>fn:idref</c> find the attributes and elements a schema typed as <c>xs:ID</c> and <c>xs:IDREF</c>.</summary>
[TestFixture]
public class IdOnValidatedTreesTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='r'><xs:complexType><xs:sequence>
    <xs:element name='a' maxOccurs='unbounded'><xs:complexType><xs:attribute name='i' type='xs:ID'/></xs:complexType></xs:element>
    <xs:element name='ref' type='xs:IDREF' maxOccurs='unbounded'/>
  </xs:sequence></xs:complexType></xs:element>
</xs:schema>";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        string query = "import schema default element namespace ''; let $d := validate { document { <r><a i='x1'/><a i='x2'/><ref>x1</ref></r> } } return " + body;
        return XQueryExecutable.Compile(query, options).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [Test]
    public void FnId_FindsTheElementWithAnIdAttributeOfAValidatedTree()
    {
        // Arrange and Act
        string result = Run("fn:id('x2', $d)");

        // Assert
        Assert.That(result, Is.EqualTo("<a i=\"x2\"/>"));
    }

    [Test]
    public void FnIdref_FindsTheElementTypedAsIdref()
    {
        // Arrange and Act
        string result = Run("fn:node-name(fn:idref('x1', $d))");

        // Assert
        Assert.That(result, Is.EqualTo("ref"));
    }

    [Test]
    public void FnId_FindsNothingInATreeThatWasNotValidated()
    {
        // Arrange and Act
        string result = Run("fn:count(fn:id('x1', document { <r><a i='x1'/></r> }))");

        // Assert
        Assert.That(result, Is.EqualTo("0"));
    }
}
