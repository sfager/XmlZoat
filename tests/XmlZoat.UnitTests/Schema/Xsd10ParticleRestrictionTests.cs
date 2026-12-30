using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The structural particle rules of XSD 1.0 (Part 1 §3.9.6 "Particle Valid (Restriction)").</summary>
[TestFixture]
public class Xsd10ParticleRestrictionTests
{
    private const string Globals = "<xs:element name='head'/><xs:element name='m1' substitutionGroup='head'/><xs:element name='m2' substitutionGroup='head'/>";

    private static string Check(string baseContent, string restriction, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + Globals
            + "<xs:complexType name='b'>" + baseContent + "</xs:complexType>"
            + "<xs:complexType name='r'><xs:complexContent><xs:restriction base='b'>" + restriction + "</xs:restriction></xs:complexContent></xs:complexType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome.ToString();
    }

    // MapAndSum: each member of the sequence maps into the choice, and the sequence counts as that many choices.
    [TestCase("<xs:choice maxOccurs='2'><xs:element name='a'/><xs:element name='b'/></xs:choice>", "<xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence>", "Xsd10", "Valid")]
    [TestCase("<xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>", "<xs:sequence><xs:element name='a' minOccurs='0'/><xs:element name='b' minOccurs='0'/></xs:sequence>", "Xsd10", "Invalid")]
    [TestCase("<xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>", "<xs:sequence><xs:element name='a' minOccurs='0'/><xs:element name='b' minOccurs='0'/></xs:sequence>", "Xsd11", "Invalid")]

    // A pointless sequence is flattened into the sequence around it, so its elements can no longer map onto one choice.
    [TestCase("<xs:sequence><xs:choice minOccurs='0' maxOccurs='unbounded'><xs:element name='a'/><xs:element name='b'/></xs:choice></xs:sequence>", "<xs:sequence><xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence></xs:sequence>", "Xsd10", "Valid")]
    [TestCase("<xs:sequence><xs:choice minOccurs='0' maxOccurs='unbounded'><xs:element name='a'/><xs:element name='b'/></xs:choice><xs:element name='c' minOccurs='0'/></xs:sequence>", "<xs:sequence><xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence></xs:sequence>", "Xsd10", "Invalid")]
    [TestCase("<xs:sequence><xs:choice minOccurs='0' maxOccurs='unbounded'><xs:element name='a'/><xs:element name='b'/></xs:choice><xs:element name='c' minOccurs='0'/></xs:sequence>", "<xs:sequence><xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence></xs:sequence>", "Xsd11", "Valid")]

    // A substitution group head stands for a choice of its group, in any order. Each declaration of that choice occurs exactly once,
    // so an optional member does not restrict an optional head.
    [TestCase("<xs:sequence><xs:element ref='head'/></xs:sequence>", "<xs:sequence><xs:choice><xs:element ref='m2'/><xs:element ref='m1'/></xs:choice></xs:sequence>", "Xsd10", "Valid")]
    [TestCase("<xs:sequence><xs:element ref='head' minOccurs='0'/></xs:sequence>", "<xs:sequence><xs:element ref='m1' minOccurs='0'/></xs:sequence>", "Xsd10", "Invalid")]
    public void ARestriction_FollowsTheRulesOfItsVersion(string baseContent, string restriction, string version, string expected)
    {
        // Act
        string outcome = Check(baseContent, restriction, version);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }
}
