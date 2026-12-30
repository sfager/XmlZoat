using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>Casting between <c>xs:boolean</c> and a type derived from it (F&amp;O 1.0 §17.2 and §17.3).</summary>
[TestFixture]
public class DerivedBooleanCastTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'>
  <xs:simpleType name='Yes'><xs:restriction base='xs:boolean'><xs:pattern value='true'/></xs:restriction></xs:simpleType>
</xs:schema>";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile("import schema namespace t = 'urn:t'; " + body, options)
            .CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("(true() cast as t:Yes) instance of t:Yes", "true")]
    [TestCase("((true() cast as t:Yes) cast as xs:boolean) instance of t:Yes", "false")]
    [TestCase("(true() cast as t:Yes) cast as xs:boolean", "true")]
    [TestCase("(true() cast as t:Yes) cast as xs:integer", "1")]
    [TestCase("true() castable as t:Yes", "true")]
    [TestCase("false() castable as t:Yes", "false")]
    public void ACastAmongBooleanTypes_GivesTheValueOfTheTargetType(string body, string expected)
    {
        // Act
        string result = Run(body);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void AValueTheFacetsOfTheDerivedTypeReject_RaisesFORG0001()
    {
        // Act
        TestDelegate act = () => Run("false() cast as t:Yes");

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>().With.Property("ErrorCode").Property("LocalName").EqualTo("FORG0001"));
    }
}
