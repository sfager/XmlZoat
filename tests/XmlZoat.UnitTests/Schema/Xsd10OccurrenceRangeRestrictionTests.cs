using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>XSD 1.0 maps each particle of a restriction onto the base's and compares occurrence ranges; XSD 1.1 compares what the types accept (MS addB118, particlesHa161, Hb008).</summary>
[TestFixture]
public class Xsd10OccurrenceRangeRestrictionTests
{
    private static bool Compiles(string baseContent, string derivedContent, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:complexType name='B'>" + baseContent + "</xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='B'>" + derivedContent + "</xs:restriction></xs:complexContent></xs:complexType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [Test]
    public void AnOptionalElement_MayNotRestrictARequiredOneInAnOptionalChoice_InXsd10Only()
    {
        // Arrange: the base choice may be empty, but its elements are required whenever it is used.
        const string baseContent = "<xs:sequence><xs:choice minOccurs='0'><xs:element name='a'/><xs:element name='b'/></xs:choice></xs:sequence>";
        const string derived = "<xs:sequence><xs:element name='a' minOccurs='0'/></xs:sequence>";

        // Act
        bool xsd10 = Compiles(baseContent, derived, "Xsd10");
        bool xsd11 = Compiles(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.False);
        Assert.That(xsd11, Is.True);
    }

    [Test]
    public void AnOptionalChoice_MayNotRestrictARequiredChoiceInASequence_InXsd10Only()
    {
        // Arrange: the base's inner choice is emptiable only because of an optional branch.
        const string baseContent = "<xs:sequence><xs:element name='f'/><xs:choice><xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>"
            + "<xs:sequence minOccurs='0'><xs:element name='a1'/><xs:element name='b1'/></xs:sequence></xs:choice></xs:sequence>";
        const string derived = "<xs:sequence><xs:element name='f'/><xs:choice minOccurs='0'><xs:element name='a'/><xs:element name='b'/></xs:choice></xs:sequence>";

        // Act
        bool xsd10 = Compiles(baseContent, derived, "Xsd10");
        bool xsd11 = Compiles(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.False);
        Assert.That(xsd11, Is.True);
    }

    [TestCase("<xs:sequence><xs:choice maxOccurs='2'><xs:element name='a'/><xs:element name='b'/></xs:choice></xs:sequence>", "<xs:sequence><xs:choice maxOccurs='2'><xs:element name='a'/></xs:choice></xs:sequence>")]
    [TestCase("<xs:choice minOccurs='3' maxOccurs='9'><xs:element name='e1'/><xs:element name='e2'/></xs:choice>", "<xs:sequence minOccurs='2' maxOccurs='4'><xs:element name='e1'/><xs:element name='e2'/></xs:sequence>")]
    [TestCase("<xs:choice><xs:element name='e1'/><xs:element name='e2'/></xs:choice>", "<xs:choice><xs:element name='e1' minOccurs='0' maxOccurs='0'/><xs:element name='e2'/></xs:choice>")]
    [TestCase("<xs:sequence><xs:element name='a' minOccurs='0' maxOccurs='3'/></xs:sequence>", "<xs:sequence><xs:element name='a' minOccurs='1' maxOccurs='2'/></xs:sequence>")]
    public void ARestrictionThatNarrowsEveryRange_IsAccepted(string baseContent, string derived)
    {
        foreach (string version in new[] { "Xsd10", "Xsd11" })
        {
            Assert.That(Compiles(baseContent, derived, version), Is.True, version);
        }
    }
}
