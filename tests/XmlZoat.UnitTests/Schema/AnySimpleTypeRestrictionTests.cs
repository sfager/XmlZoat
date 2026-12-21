using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Restriction whose base is <c>xs:anySimpleType</c>, directly or through the simple content of a complex type (XSD 1.0 Part 1 §3.14.6; XSD 1.1 Part 1 §3.16.6).</summary>
[TestFixture]
public class AnySimpleTypeRestrictionTests
{
    private static SchemaCheckResult Check(string body, XsdVersion version)
        => SchemaChecker.Check(XDocument.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ASimpleTypeRestrictingAnySimpleType_IsASchemaError(string versionName)
    {
        // Arrange and Act
        SchemaCheckResult result = Check("<xs:simpleType name='t'><xs:restriction base='xs:anySimpleType'/></xs:simpleType>", (XsdVersion)System.Enum.Parse(typeof(XsdVersion), versionName));

        // Assert
        Assert.That(result.Errors, Is.Not.Empty);
    }

    [Test]
    public void ASimpleTypeRestrictingAnySimpleTypeWithAFacet_IsASchemaError()
    {
        SchemaCheckResult result = Check("<xs:simpleType name='t'><xs:restriction base='xs:anySimpleType'><xs:length value='9'/></xs:restriction></xs:simpleType>", XsdVersion.Xsd10);

        Assert.That(result.Errors, Is.Not.Empty);
    }

    private const string Content =
        "<xs:complexType name='ct1'><xs:simpleContent><xs:extension base='xs:anySimpleType'/></xs:simpleContent></xs:complexType>"
        + "<xs:complexType name='ct2'><xs:simpleContent><xs:restriction base='ct1'/></xs:simpleContent></xs:complexType>"
        + "<xs:element name='e' type='ct2'/>";

    [Test]
    public void InXsd10_ASimpleContentRestrictionWithoutFacets_KeepsAnySimpleTypeAsTheContent()
    {
        // Arrange and Act
        SchemaCheckResult result = Check(Content, XsdVersion.Xsd10);

        // Assert
        Assert.That(result.Errors, Is.Empty);
        Assert.That(InstanceValidator.Validate(result.Schema!, XDocument.Parse("<e>anything at all</e>"), XsdVersion.Xsd10).Outcome.ToString(), Is.EqualTo("Valid"));
    }

    [Test]
    public void InXsd10_ASimpleContentRestrictionWithAFacet_IsASchemaError()
    {
        string body = Content.Replace("<xs:restriction base='ct1'/>", "<xs:restriction base='ct1'><xs:minLength value='1'/></xs:restriction>");

        Assert.That(Check(body, XsdVersion.Xsd10).Errors, Is.Not.Empty);
    }

    [Test]
    public void InXsd11_ASimpleContentRestrictionOfAnySimpleTypeContent_IsASchemaError()
    {
        Assert.That(Check(Content, XsdVersion.Xsd11).Errors, Is.Not.Empty);
    }
}
