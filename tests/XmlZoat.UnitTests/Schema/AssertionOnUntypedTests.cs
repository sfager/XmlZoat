using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An assertion sees attributes and elements declared with no type as xs:anySimpleType, with an untyped value (saxon assert001 to assert005, vc001).</summary>
[TestFixture]
public class AssertionOnUntypedTests
{
    private static string Validate(string schemaBody, string instance)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + schemaBody + "</xs:schema>";
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string AttributeSchema =
        "<xs:element name='temp'><xs:complexType><xs:attribute name='x' use='required'/><xs:attribute name='y'/><xs:assert test='@x &gt; 300'/></xs:complexType></xs:element>";

    [TestCase("<temp x='400'/>", "Valid")]
    [TestCase("<temp x='200'/>", "Invalid")]
    [TestCase("<temp x='400' y='abc'/>", "Valid")]
    public void AnAssertionOnAnUntypedAttribute_ComparesItsValue(string instance, string expected)
    {
        Assert.That(Validate(AttributeSchema, instance), Is.EqualTo(expected));
    }

    private const string ElementSchema =
        "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='n'/></xs:sequence><xs:assert test='n &gt; 5'/></xs:complexType></xs:element>";

    [TestCase("<doc><n>9</n></doc>", "Valid")]
    [TestCase("<doc><n>2</n></doc>", "Invalid")]
    public void AnAssertionOnAnUntypedElement_ComparesItsValue(string instance, string expected)
    {
        Assert.That(Validate(ElementSchema, instance), Is.EqualTo(expected));
    }
}
