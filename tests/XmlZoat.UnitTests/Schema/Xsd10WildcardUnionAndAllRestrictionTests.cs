using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>XSD 1.0 cannot state some attribute wildcard unions, and maps a restriction of an xs:all group by element (MS wildZ013, particlesK006).</summary>
[TestFixture]
public class Xsd10WildcardUnionAndAllRestrictionTests
{
    private static SchemaCheckOutcome Check(string schema, string version) =>
        SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome;

    private static string Extension(string derivedNamespace) =>
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='a' xmlns:a='a'>"
        + "<xs:complexType name='base'><xs:anyAttribute namespace='##other' processContents='lax'/></xs:complexType>"
        + "<xs:complexType name='derived'><xs:complexContent><xs:extension base='a:base'><xs:anyAttribute namespace='" + derivedNamespace + "' processContents='lax'/></xs:extension></xs:complexContent></xs:complexType>"
        + "</xs:schema>";

    [Test]
    public void ExtendingAnOtherWildcardWithLocalAndAnotherNamespace_IsInvalidInXsd10Only()
    {
        // Arrange: the union of ##other (not 'a', not absent) with {absent, b} leaves out 'a' only, which XSD 1.0 cannot state.
        string schema = Extension("##local b");

        // Act
        SchemaCheckOutcome xsd10 = Check(schema, "Xsd10");
        SchemaCheckOutcome xsd11 = Check(schema, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Invalid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [TestCase("##targetNamespace b")]
    [TestCase("##targetNamespace ##local")]
    [TestCase("b c")]
    [TestCase("##any")]
    public void ExtendingAnOtherWildcardWithOtherNamespaceLists_IsValid(string derivedNamespace)
    {
        // Arrange
        string schema = Extension(derivedNamespace);

        // Act
        SchemaCheckOutcome xsd10 = Check(schema, "Xsd10");
        SchemaCheckOutcome xsd11 = Check(schema, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Valid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    private static SchemaCheckOutcome AllRestriction(string baseElementAttributes, string derivedElementAttributes, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:complexType name='B'><xs:all minOccurs='0'>"
            + "<xs:element name='a0' minOccurs='0'/><xs:element name='a1' " + baseElementAttributes + "/><xs:element name='a2' minOccurs='0'/></xs:all></xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='B'><xs:sequence><xs:element name='a1' " + derivedElementAttributes + "/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType></xs:schema>";
        return Check(schema, version);
    }

    [Test]
    public void AnOptionalElement_MayNotRestrictARequiredElementOfAnAllGroup_InXsd10Only()
    {
        // Arrange: the group may be empty, but a1 is required whenever it is used.
        const string baseElement = "minOccurs='1' maxOccurs='1'";
        const string derivedElement = "minOccurs='0' maxOccurs='1'";

        // Act
        SchemaCheckOutcome xsd10 = AllRestriction(baseElement, derivedElement, "Xsd10");
        SchemaCheckOutcome xsd11 = AllRestriction(baseElement, derivedElement, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Invalid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void ARequiredElement_MayRestrictARequiredElementOfAnAllGroup()
    {
        // Arrange
        const string baseElement = "minOccurs='1' maxOccurs='1'";
        const string derivedElement = "minOccurs='1' maxOccurs='1'";

        // Act
        SchemaCheckOutcome xsd10 = AllRestriction(baseElement, derivedElement, "Xsd10");
        SchemaCheckOutcome xsd11 = AllRestriction(baseElement, derivedElement, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Valid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AnOptionalElement_MayRestrictAnOptionalElementOfAnAllGroup()
    {
        // Arrange
        const string baseElement = "minOccurs='0'";
        const string derivedElement = "minOccurs='0'";

        // Act
        SchemaCheckOutcome xsd10 = AllRestriction(baseElement, derivedElement, "Xsd10");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Valid));
    }
}
