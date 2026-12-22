using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The order of the children of a complex type, and the mixed type of an empty extension (msData ctB121, ctC010, ctD042, ctF008, ctZ013).</summary>
[TestFixture]
public class ComplexTypeChildOrderTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsdVersion).Schema is not null;
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnAttributeAfterAnAnyAttribute_IsAnError(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute/><xs:attribute name='a'/></xs:complexType>", version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnAttributeGroupAfterAnAnyAttributeInAnExtension_IsAnError(string version)
    {
        const string body = "<xs:attributeGroup name='g'/><xs:complexType name='t'><xs:simpleContent><xs:extension base='xs:string'>"
            + "<xs:anyAttribute/><xs:attributeGroup ref='g'/></xs:extension></xs:simpleContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AttributesBeforeAnAnyAttribute_Compile(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:attribute name='a'/><xs:anyAttribute/></xs:complexType>", version), Is.True);
    }

    [TestCase("Xsd11")]
    public void AnAttributeAfterAnAssert_IsAnError(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:assert test='true()'/><xs:attribute name='a'/></xs:complexType>", version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnAnnotationAfterTheDerivationInSimpleContent_IsAnError(string version)
    {
        const string body = "<xs:complexType name='t'><xs:simpleContent><xs:extension base='xs:string'/><xs:annotation/></xs:simpleContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AFacetAfterAnAttributeInASimpleContentRestriction_IsAnError(string version)
    {
        const string body = "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:string'><xs:anyAttribute/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='t'><xs:simpleContent><xs:restriction base='b'><xs:attribute name='a'/><xs:length value='5'/></xs:restriction></xs:simpleContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AFacetBeforeAnAttributeInASimpleContentRestriction_Compiles(string version)
    {
        const string body = "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:string'><xs:anyAttribute/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='t'><xs:simpleContent><xs:restriction base='b'><xs:length value='5'/><xs:attribute name='a'/></xs:restriction></xs:simpleContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.True);
    }

    private const string ElementOnlyBase = "<xs:complexType name='b'><xs:choice><xs:element name='x'/><xs:element name='y'/></xs:choice></xs:complexType>";

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEmptyMixedExtensionOfAnElementOnlyType_IsAnError(string version)
    {
        string body = ElementOnlyBase + "<xs:complexType name='t'><xs:complexContent mixed='true'><xs:extension base='b'/></xs:complexContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEmptyExtensionOfAnElementOnlyType_Compiles(string version)
    {
        string body = ElementOnlyBase + "<xs:complexType name='t'><xs:complexContent><xs:extension base='b'/></xs:complexContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.True);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEmptyMixedExtensionOfAMixedType_Compiles(string version)
    {
        const string body = "<xs:complexType name='b' mixed='true'><xs:choice><xs:element name='x'/></xs:choice></xs:complexType>"
            + "<xs:complexType name='t'><xs:complexContent mixed='true'><xs:extension base='b'/></xs:complexContent></xs:complexType>";
        Assert.That(Compiles(body, version), Is.True);
    }

    private static string ValidateFixedMixed(string instance, string version)
    {
        const string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:complexType name='ct' mixed='true'><xs:sequence><xs:element name='a' type='xs:byte' minOccurs='0'/></xs:sequence></xs:complexType>"
            + "<xs:element name='e' type='ct' fixed='abc'/></xs:schema>";
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsdVersion);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsdVersion).Outcome.ToString();
    }

    [TestCase("<e/>", "Valid")]
    [TestCase("<e>abc</e>", "Valid")]
    [TestCase("<e>def</e>", "Invalid")]
    [TestCase("<e>abc<a>1</a></e>", "Invalid")]
    [TestCase("<e><a>1</a>abc</e>", "Invalid")]
    public void AFixedValueOnAMixedType_NeedsEmptyOrEqualTextAndNoElementChildren(string instance, string expected)
    {
        Assert.That(ValidateFixedMixed(instance, "Xsd10"), Is.EqualTo(expected));
        Assert.That(ValidateFixedMixed(instance, "Xsd11"), Is.EqualTo(expected));
    }
}
