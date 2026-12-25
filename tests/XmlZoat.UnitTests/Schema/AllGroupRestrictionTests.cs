using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An xs:all group too large for the state-by-state comparison is compared particle by particle (XSD 1.1; saxon all225, all226).</summary>
[TestFixture]
public class AllGroupRestrictionTests
{
    private const string Base =
        "<xs:complexType name='b'><xs:all>"
        + "<xs:element ref='a' minOccurs='10' maxOccurs='unbounded'/>"
        + "<xs:element name='b' minOccurs='0' maxOccurs='5'/>"
        + "<xs:element name='c' minOccurs='0' maxOccurs='unbounded'/>"
        + "<xs:element name='d' minOccurs='0' maxOccurs='1'/>"
        + "</xs:all></xs:complexType>"
        + "<xs:element name='a'/><xs:element name='A1' substitutionGroup='a'/><xs:element name='A2' substitutionGroup='a'/>";

    private static bool Compiles(string derivedElements)
    {
        string body = Base + "<xs:complexType name='r'><xs:complexContent><xs:restriction base='b'><xs:all>" + derivedElements + "</xs:all></xs:restriction></xs:complexContent></xs:complexType>";
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11).Schema is not null;
    }

    [Test]
    public void MembersOfTheBaseSubstitutionGroup_AddUpWithinTheBaseRange()
    {
        Assert.That(Compiles("<xs:element ref='A1' minOccurs='6' maxOccurs='15'/><xs:element ref='A2' minOccurs='6' maxOccurs='15'/><xs:element name='c' minOccurs='21' maxOccurs='22'/>"), Is.True);
    }

    [Test]
    public void LocalElementsWithTheMembersNames_AreAcceptedToo()
    {
        Assert.That(Compiles("<xs:element name='A1' minOccurs='6' maxOccurs='15'/><xs:element name='A2' minOccurs='6' maxOccurs='15'/><xs:element name='c' minOccurs='21' maxOccurs='22'/>"), Is.True);
    }

    [Test]
    public void ABaseElementThatIsRequiredButNotMapped_IsNotARestriction()
    {
        Assert.That(Compiles("<xs:element name='c' minOccurs='21' maxOccurs='22'/>"), Is.False);
    }

    [Test]
    public void MembersThatTogetherNeedFewerThanTheBaseRequires_AreNotARestriction()
    {
        Assert.That(Compiles("<xs:element ref='A1' minOccurs='4' maxOccurs='15'/><xs:element ref='A2' minOccurs='4' maxOccurs='15'/><xs:element name='c' minOccurs='21' maxOccurs='22'/>"), Is.False);
    }

    [Test]
    public void AnElementThatMayOccurMoreOftenThanTheBaseAllows_IsNotARestriction()
    {
        Assert.That(Compiles("<xs:element ref='A1' minOccurs='6' maxOccurs='15'/><xs:element ref='A2' minOccurs='6' maxOccurs='15'/><xs:element name='b' minOccurs='0' maxOccurs='6'/>"), Is.False);
    }

    [Test]
    public void AnElementTheBaseDoesNotHave_IsNotARestriction()
    {
        Assert.That(Compiles("<xs:element ref='A1' minOccurs='6' maxOccurs='15'/><xs:element ref='A2' minOccurs='6' maxOccurs='15'/><xs:element name='z'/>"), Is.False);
    }
}
