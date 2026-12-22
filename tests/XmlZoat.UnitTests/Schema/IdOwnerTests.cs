using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An ID value may repeat on one element in XSD 1.1, where an ID in element content belongs to the parent (XSD 1.1 Part 1, ID/IDREF validation; the parent rule is inferred from the suites).</summary>
[TestFixture]
public class IdOwnerTests
{
    private const string Schema =
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
        + "<xs:element name='root'><xs:complexType><xs:sequence>"
        + "<xs:element name='id' type='xs:ID' maxOccurs='unbounded'/>"
        + "<xs:element name='box' minOccurs='0'><xs:complexType><xs:sequence><xs:element name='id' type='xs:ID'/></xs:sequence>"
        + "<xs:attribute name='k' type='xs:ID'/></xs:complexType></xs:element>"
        + "</xs:sequence><xs:attribute name='k' type='xs:ID'/></xs:complexType></xs:element></xs:schema>";

    private static string Validate(string instance, string version)
    {
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(Schema, LoadOptions.SetLineInfo), xsdVersion);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsdVersion).Outcome.ToString();
    }

    [TestCase("<root><id>a</id><id>a</id></root>", "Xsd11", "Valid")]
    [TestCase("<root><id>a</id><id>a</id></root>", "Xsd10", "Invalid")]
    [TestCase("<root k='a'><id>a</id></root>", "Xsd11", "Valid")]
    [TestCase("<root k='a'><id>a</id></root>", "Xsd10", "Invalid")]
    [TestCase("<root><id>a</id><box><id>a</id></box></root>", "Xsd11", "Invalid")]
    [TestCase("<root><id>a</id><box k='a'><id>b</id></box></root>", "Xsd11", "Invalid")]
    [TestCase("<root><id>a</id><box k='b'><id>c</id></box></root>", "Xsd11", "Valid")]
    public void AnIdMayRepeatOnTheElementThatOwnsIt(string instance, string version, string expected)
    {
        Assert.That(Validate(instance, version), Is.EqualTo(expected));
    }
}
