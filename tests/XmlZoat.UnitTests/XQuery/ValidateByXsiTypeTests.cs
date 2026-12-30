using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>validate lax</c> of an element that has no declaration but has <c>xsi:type</c> (XQuery 1.0 §3.13).</summary>
[TestFixture]
public class ValidateByXsiTypeTests
{
    private const string First = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:a'>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
</xs:schema>";

    private const string Second = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:b'>
  <xs:simpleType name='Flag'><xs:restriction base='xs:boolean'/></xs:simpleType>
</xs:schema>";

    private const string Imports = "import schema namespace a = 'urn:a'; import schema namespace b = 'urn:b'; ";

    private static string Run(string query)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(First));
        options.Schemas.Add(SchemaSet.Parse(Second));
        return XQueryExecutable.Compile(query, options).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase(Imports + "data(validate lax { <e xsi:type='a:Small' xmlns:a='urn:a'>7</e> }) instance of a:Small", "true")]
    [TestCase(Imports + "data(validate lax { <e xsi:type='b:Flag' xmlns:b='urn:b'>true</e> }) instance of b:Flag", "true")]
    [TestCase("data(validate lax { <e xsi:type='xs:integer' xmlns:xs='http://www.w3.org/2001/XMLSchema'>42</e> }) instance of xs:integer", "true")]
    public void AnElementThatConformsToTheNamedType_HasItsTypedValue(string query, string expected)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase(Imports + "validate lax { <e xsi:type='a:Small' xmlns:a='urn:a'>70</e> }")]
    [TestCase(Imports + "validate lax { <e xsi:type='b:Flag' xmlns:b='urn:b'>maybe</e> }")]
    [TestCase(Imports + "validate lax { <e xsi:type='a:Small'>7</e> }")]
    [TestCase("validate lax { <e xsi:type='xs:integer'>42</e> }")]
    public void AnElementThatDoesNot_RaisesXQDY0027(string query)
    {
        // Act
        TestDelegate act = () => Run(query);

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>().With.Property("ErrorCode").Property("LocalName").EqualTo("XQDY0027"));
    }
}
