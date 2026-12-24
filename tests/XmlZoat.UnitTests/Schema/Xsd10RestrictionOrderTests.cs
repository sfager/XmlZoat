using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>XSD 1.0 maps the particles of a restriction in the base type's order; XSD 1.1 only needs the language to be contained (msData particlesS002, particlesT002, particlesT009).</summary>
[TestFixture]
public class Xsd10RestrictionOrderTests
{
    private static bool Compiles(string baseModel, string derivedModel, string version)
    {
        string body = "<xs:complexType name='b'>" + baseModel + "</xs:complexType>"
            + "<xs:complexType name='r'><xs:complexContent><xs:restriction base='b'>" + derivedModel + "</xs:restriction></xs:complexContent></xs:complexType>";
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    private const string AllAb = "<xs:all><xs:element name='a'/><xs:element name='b'/></xs:all>";
    private const string AllBa = "<xs:all><xs:element name='b'/><xs:element name='a'/></xs:all>";
    private const string ChoiceAb = "<xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>";
    private const string ChoiceBa = "<xs:choice><xs:element name='b'/><xs:element name='a'/></xs:choice>";

    [TestCase("Xsd10", false)]
    [TestCase("Xsd11", true)]
    public void AReorderedAllGroup_IsOnlyValidInXsd11(string version, bool expected)
    {
        Assert.That(Compiles(AllAb, AllBa, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", false)]
    [TestCase("Xsd11", true)]
    public void AReorderedChoiceInsideASequence_IsOnlyValidInXsd11(string version, bool expected)
    {
        string baseModel = "<xs:sequence>" + ChoiceAb + "<xs:element name='z'/></xs:sequence>";
        string derived = "<xs:sequence>" + ChoiceBa + "<xs:element name='z'/></xs:sequence>";

        Assert.That(Compiles(baseModel, derived, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void TheSameOrder_IsValid(string version)
    {
        Assert.That(Compiles(ChoiceAb, ChoiceAb, version), Is.True);
        Assert.That(Compiles(AllAb, AllAb, version), Is.True);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ADroppedParticle_KeepsTheOrderAndIsValid(string version)
    {
        const string baseModel = "<xs:sequence><xs:element name='a'/><xs:element name='b' minOccurs='0'/><xs:element name='c'/></xs:sequence>";
        const string derived = "<xs:sequence><xs:element name='a'/><xs:element name='c'/></xs:sequence>";

        Assert.That(Compiles(baseModel, derived, version), Is.True);
    }
}
