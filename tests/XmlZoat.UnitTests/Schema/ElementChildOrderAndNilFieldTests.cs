using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The order of the children of an element declaration, and a field that selects a nilled element (MS idZ003, idF018).</summary>
[TestFixture]
public class ElementChildOrderAndNilFieldTests
{
    private static SchemaCheckResult Check(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ATypeAfterAnIdentityConstraint_IsAnError(string version)
    {
        // Arrange
        const string body = "<xs:element name='e'><xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='@a'/></xs:unique>"
            + "<xs:complexType><xs:attribute name='a'/></xs:complexType></xs:element>";

        // Act
        SchemaCheckResult check = Check(body, version);

        // Assert
        Assert.That(check.Schema, Is.Null);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ATypeBeforeAnIdentityConstraint_Compiles(string version)
    {
        // Arrange
        const string body = "<xs:element name='e'><xs:complexType><xs:attribute name='a'/></xs:complexType>"
            + "<xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='@a'/></xs:unique></xs:element>";

        // Act
        SchemaCheckResult check = Check(body, version);

        // Assert
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
    }

    private const string NilSchema =
        "<xs:element name='root'><xs:complexType><xs:sequence><xs:element ref='uid' maxOccurs='unbounded'/></xs:sequence></xs:complexType>"
        + "<xs:unique name='u'><xs:selector xpath='uid'/><xs:field xpath='.'/></xs:unique></xs:element>"
        + "<xs:element name='uid' nillable='true'/>"
        + "<xs:element name='sid' type='xs:string' nillable='true'/>";

    [Test]
    public void AFieldOnANilledElementWithNoSimpleType_IsInvalid()
    {
        // Arrange
        SchemaCheckResult check = Check(NilSchema, "Xsd10");
        var instance = XDocument.Parse("<root xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'><uid xsi:nil='true'/></root>");

        // Act
        ValidationResult result = InstanceValidator.Validate(check.Schema!, instance, XsdVersion.Xsd10);

        // Assert
        Assert.That(result.Outcome.ToString(), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AFieldOnANilledElementOfASimpleType_HasNoValueAndIsNotCompared()
    {
        // Arrange
        string body = NilSchema.Replace("ref='uid'", "ref='sid'").Replace("xpath='uid'", "xpath='sid'");
        SchemaCheckResult check = Check(body, "Xsd10");
        var instance = XDocument.Parse("<root xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'><sid xsi:nil='true'/><sid xsi:nil='true'/></root>");

        // Act
        ValidationResult result = InstanceValidator.Validate(check.Schema!, instance, XsdVersion.Xsd10);

        // Assert
        Assert.That(result.Outcome.ToString(), Is.EqualTo("Valid"));
    }
}
