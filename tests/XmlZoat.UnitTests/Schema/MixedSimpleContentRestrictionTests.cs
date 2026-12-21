using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An <c>xs:simpleContent</c> restriction of a mixed complex type whose content is emptiable (XSD 1.1 Part 1 §3.4.2).</summary>
[TestFixture]
public class MixedSimpleContentRestrictionTests
{
    private static SchemaCheckResult Check(string body)
        => SchemaChecker.Check(XDocument.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Typed =
        "<xs:complexType name='m' mixed='true'><xs:sequence><xs:any minOccurs='0' maxOccurs='unbounded'/></xs:sequence><xs:attribute name='kind' type='xs:string'/></xs:complexType>"
        + "<xs:complexType name='d'><xs:simpleContent><xs:restriction base='m'><xs:simpleType><xs:restriction base='xs:date'/></xs:simpleType></xs:restriction></xs:simpleContent></xs:complexType>"
        + "<xs:element name='e' type='d'/>";

    [TestCase("<e>2024-02-29</e>", "Valid")]
    [TestCase("<e kind='x'>2024-02-29</e>", "Valid")]
    [TestCase("<e>not a date</e>", "Invalid")]
    [TestCase("<e>2024-02-29<child/></e>", "Invalid")]
    public void TheRestrictedTypeTakesTheSimpleTypeChildAsItsContent(string instance, string expected)
    {
        // Arrange and Act
        string outcome = Validate(Typed, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [Test]
    public void TheAttributesOfTheMixedBaseAreInherited()
    {
        Assert.That(Validate(Typed, "<e other='x'>2024-02-29</e>"), Is.EqualTo("Invalid"));
        Assert.That(Validate(Typed, "<e kind='x'>2024-02-29</e>"), Is.EqualTo("Valid"));
    }

    [Test]
    public void AMixedBaseWhoseContentIsNotEmptiable_IsASchemaError()
    {
        string body = "<xs:complexType name='m' mixed='true'><xs:sequence><xs:element name='x'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='d'><xs:simpleContent><xs:restriction base='m'><xs:simpleType><xs:restriction base='xs:string'/></xs:simpleType></xs:restriction></xs:simpleContent></xs:complexType>";

        Assert.That(Check(body).Errors, Is.Not.Empty);
    }

    [Test]
    public void AnElementOnlyBase_IsStillASchemaError()
    {
        string body = "<xs:complexType name='m'><xs:sequence><xs:element name='x' minOccurs='0'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='d'><xs:simpleContent><xs:restriction base='m'><xs:simpleType><xs:restriction base='xs:string'/></xs:simpleType></xs:restriction></xs:simpleContent></xs:complexType>";

        Assert.That(Check(body).Errors, Is.Not.Empty);
    }
}
