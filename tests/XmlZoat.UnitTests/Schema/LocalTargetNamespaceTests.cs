using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The <c>targetNamespace</c> attribute of a local element or attribute declaration (XSD 1.1 Part 1 §3.3.2, §3.2.2).</summary>
[TestFixture]
public class LocalTargetNamespaceTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:o='urn:other' targetNamespace='urn:t' xmlns='urn:t' elementFormDefault='qualified'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11)
        => SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Restricted =
        "<xs:complexType name='b'><xs:sequence><xs:any namespace='urn:other' processContents='lax'/></xs:sequence><xs:anyAttribute namespace='urn:other' processContents='lax'/></xs:complexType>"
        + "<xs:complexType name='r'><xs:complexContent><xs:restriction base='b'>"
        + "<xs:sequence><xs:element name='child' targetNamespace='urn:other' type='xs:integer'/></xs:sequence>"
        + "<xs:attribute name='att' targetNamespace='urn:other' type='xs:integer'/>"
        + "</xs:restriction></xs:complexContent></xs:complexType><xs:element name='root' type='r'/>";

    [TestCase("<root xmlns='urn:t' xmlns:o='urn:other'><o:child>1</o:child></root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:o='urn:other'><o:child>x</o:child></root>", "Invalid")]
    [TestCase("<root xmlns='urn:t'><child>1</child></root>", "Invalid")]
    [TestCase("<root xmlns='urn:t' xmlns:o='urn:other' o:att='5'><o:child>1</o:child></root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:o='urn:other' o:att='z'><o:child>1</o:child></root>", "Invalid")]
    public void ALocalDeclarationInARestriction_TakesTheNamespaceOfItsTargetNamespaceAttribute(string instance, string expected)
    {
        // Arrange and Act
        string outcome = Validate(Restricted, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [Test]
    public void ASimpleContentRestriction_MayAddAnAttributeInAnotherNamespace()
    {
        string body = "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:string'><xs:anyAttribute/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:element name='x'><xs:complexType><xs:simpleContent><xs:restriction base='b'><xs:attribute name='a' type='xs:integer' targetNamespace='urn:other'/></xs:restriction></xs:simpleContent></xs:complexType></xs:element>";

        Assert.That(Check(body).Errors, Is.Empty);
    }

    [Test]
    public void ATargetNamespaceEqualToTheSchemasOwn_IsAllowedAnywhere()
    {
        string body = "<xs:complexType name='c'><xs:sequence><xs:element name='e' targetNamespace='urn:t' form='unqualified' type='xs:string'/></xs:sequence></xs:complexType>";

        // form is present, so this one is still an error; without it the declaration is fine.
        Assert.That(Check(body).Errors, Is.Not.Empty);
        Assert.That(Check(body.Replace(" form='unqualified'", string.Empty)).Errors, Is.Empty);
    }

    [TestCase("<xs:complexType name='c'><xs:sequence><xs:element name='e' targetNamespace='urn:other' type='xs:string'/></xs:sequence></xs:complexType>")]
    [TestCase("<xs:complexType name='c'><xs:attribute name='a' targetNamespace='urn:other' type='xs:string'/></xs:complexType>")]
    [TestCase("<xs:complexType name='b'/><xs:complexType name='c'><xs:complexContent><xs:extension base='b'><xs:attribute name='a' targetNamespace='urn:other' type='xs:string'/></xs:extension></xs:complexContent></xs:complexType>")]
    [TestCase("<xs:complexType name='c'><xs:complexContent><xs:restriction base='xs:anyType'><xs:sequence><xs:element name='e' targetNamespace='urn:other' type='xs:string'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>")]
    [TestCase("<xs:complexType name='b'><xs:anyAttribute namespace='urn:other'/></xs:complexType><xs:complexType name='c'><xs:complexContent><xs:restriction base='b'><xs:attribute name='a' form='qualified' targetNamespace='urn:other' type='xs:string'/></xs:restriction></xs:complexContent></xs:complexType>")]
    public void ATargetNamespaceOutsideARestrictionOfAnotherType_IsASchemaError(string body)
    {
        // Arrange and Act
        SchemaCheckResult result = Check(body);

        // Assert
        Assert.That(result.Errors, Is.Not.Empty);
    }

    [Test]
    public void InXsd10_TheAttributeIsNotAllowed()
    {
        Assert.That(Check(Restricted, XsdVersion.Xsd10).Errors, Is.Not.Empty);
    }
}
