using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A restriction between content models with many counter states is decided, not reported as too large to compare (MS particlesHb011, particlesT014, particlesV001).</summary>
[TestFixture]
public class LargeRestrictionComparisonTests
{
    private static SchemaCheckOutcome Check(string baseContent, string derivedContent, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:complexType name='B'>" + baseContent + "</xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='B'>" + derivedContent + "</xs:restriction></xs:complexContent></xs:complexType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome;
    }

    [Test]
    public void ASequenceOfBoundedElements_RestrictsAChoiceOfThem()
    {
        // Arrange: the base choice repeats up to 10 times over three counted elements, so the models have thousands of states.
        const string baseContent = "<xs:choice minOccurs='1' maxOccurs='10'><xs:element name='e1' minOccurs='1' maxOccurs='10'/>"
            + "<xs:element name='e2' minOccurs='2' maxOccurs='10'/><xs:element name='e3' minOccurs='3' maxOccurs='10'/></xs:choice>";
        const string derived = "<xs:sequence minOccurs='1' maxOccurs='3'><xs:element name='e1' minOccurs='1' maxOccurs='10'/>"
            + "<xs:element name='e2' minOccurs='2' maxOccurs='10'/><xs:element name='e3' minOccurs='3' maxOccurs='10'/></xs:sequence>";

        // Act
        SchemaCheckOutcome xsd10 = Check(baseContent, derived, "Xsd10");
        SchemaCheckOutcome xsd11 = Check(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Valid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void ARepeatedGroupOfCountedElements_IsInvalidInXsd10AndValidInXsd11()
    {
        // Arrange: a sequence that repeats twice stands for e1 in a base choice that allows e1 up to ten times.
        const string baseContent = "<xs:choice minOccurs='2' maxOccurs='unbounded'><xs:element name='e1' minOccurs='0' maxOccurs='10'/>"
            + "<xs:element name='e2' minOccurs='0'/><xs:element name='e3' minOccurs='0'/></xs:choice>";
        const string derived = "<xs:choice minOccurs='2' maxOccurs='unbounded'><xs:sequence maxOccurs='2'><xs:element name='e1' maxOccurs='2'/></xs:sequence>"
            + "<xs:element name='e2'/><xs:element name='e3' minOccurs='1'/></xs:choice>";

        // Act
        SchemaCheckOutcome xsd10 = Check(baseContent, derived, "Xsd10");
        SchemaCheckOutcome xsd11 = Check(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Invalid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void ANarrowedRepeatedChoiceOfLargeBounds_IsValid()
    {
        // Arrange: an unbounded choice of elements counted up to 100, narrowed to smaller counts, in front of a required element.
        const string baseContent = "<xs:sequence><xs:choice maxOccurs='unbounded'><xs:element name='c1' minOccurs='0' maxOccurs='100'/>"
            + "<xs:element name='c2' minOccurs='0' maxOccurs='100'/><xs:element name='c3' minOccurs='1' maxOccurs='unbounded'/></xs:choice>"
            + "<xs:element name='foo'/></xs:sequence>";
        const string derived = "<xs:sequence><xs:choice maxOccurs='unbounded'><xs:element name='c1' minOccurs='0' maxOccurs='0'/>"
            + "<xs:element name='c2' minOccurs='1' maxOccurs='10'/><xs:element name='c3' minOccurs='1' maxOccurs='100'/></xs:choice>"
            + "<xs:element name='foo'/></xs:sequence>";

        // Act
        SchemaCheckOutcome xsd10 = Check(baseContent, derived, "Xsd10");
        SchemaCheckOutcome xsd11 = Check(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(xsd10, Is.EqualTo(SchemaCheckOutcome.Valid));
        Assert.That(xsd11, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void ARestrictionThatAddsAnElementToALargeModel_IsStillRejected()
    {
        // Arrange: the same shape as the narrowed case, with an element c4 that the base does not have.
        const string baseContent = "<xs:sequence><xs:choice maxOccurs='unbounded'><xs:element name='c1' minOccurs='0' maxOccurs='100'/>"
            + "<xs:element name='c2' minOccurs='0' maxOccurs='10'/><xs:element name='c3' minOccurs='1' maxOccurs='unbounded'/></xs:choice>"
            + "<xs:element name='foo'/></xs:sequence>";
        const string derived = "<xs:sequence><xs:choice maxOccurs='unbounded'><xs:element name='c1' minOccurs='0' maxOccurs='0'/>"
            + "<xs:element name='c2' minOccurs='1' maxOccurs='10'/><xs:element name='c4'/></xs:choice>"
            + "<xs:element name='foo'/></xs:sequence>";

        // Act
        SchemaCheckOutcome outcome = Check(baseContent, derived, "Xsd11");

        // Assert
        Assert.That(outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
