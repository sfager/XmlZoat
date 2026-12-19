using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Derivation of a complex type by restriction (XSD 1.1 Part 1 §3.4.6).</summary>
[TestFixture]
public class ComplexRestrictionTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckOutcome Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>"), version).Outcome;

    private const string Base =
        "<xs:complexType name='b'><xs:sequence><xs:element name='a' type='xs:int' minOccurs='0' maxOccurs='3'/><xs:element name='c' minOccurs='0'/></xs:sequence><xs:attribute name='x' type='xs:int'/><xs:attribute name='r' use='required'/></xs:complexType>";

    private static string Restrict(string content, string attributes = "<xs:attribute name='r' use='required'/>") =>
        Base + "<xs:complexType name='d'><xs:complexContent><xs:restriction base='b'>" + content + attributes + "</xs:restriction></xs:complexContent></xs:complexType>";

    [Test]
    public void Restriction_NarrowingOccurrences_IsValid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='a' type='xs:int' maxOccurs='2'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Restriction_WidingOccurrences_IsInvalid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='a' type='xs:int' maxOccurs='4'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_AddingAnElement_IsInvalid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='z'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_ToEmptyContent_NeedsAnEmptiableBase()
    {
        Assert.That(Check(Restrict(string.Empty)), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Restriction_ElementTypeNotDerived_IsInvalid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='a' type='xs:string' maxOccurs='2'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_ElementTypeDerived_IsValid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='a' type='xs:short'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Restriction_MakingAnElementNillable_IsInvalid()
    {
        Assert.That(Check(Restrict("<xs:sequence><xs:element name='a' type='xs:int' nillable='true'/></xs:sequence>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_AddingAnAttributeTheBaseLacks_IsInvalid()
    {
        Assert.That(Check(Restrict(string.Empty, "<xs:attribute name='r' use='required'/><xs:attribute name='extra'/>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_ProhibitingAnOptionalAttribute_IsValid()
    {
        Assert.That(Check(Restrict(string.Empty, "<xs:attribute name='x' use='prohibited'/>")), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Restriction_DroppingARequirement_IsInvalid()
    {
        Assert.That(Check(Restrict(string.Empty, "<xs:attribute name='r'/>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_OfAFinalType_IsInvalid()
    {
        string schema = "<xs:complexType name='b' final='restriction'><xs:sequence/></xs:complexType><xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:sequence/></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Restriction_WildcardToNamedElement_IsValid()
    {
        string schema = "<xs:complexType name='b'><xs:sequence><xs:any maxOccurs='unbounded'/></xs:sequence></xs:complexType><xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:sequence><xs:element name='e'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Restriction_MixedFromElementOnly_IsInvalid()
    {
        string schema = "<xs:complexType name='b'><xs:sequence><xs:element name='e' minOccurs='0'/></xs:sequence></xs:complexType><xs:complexType name='d' mixed='true'><xs:complexContent><xs:restriction base='b'><xs:sequence><xs:element name='e' minOccurs='0'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Choice_WithAZeroOccurrenceParticle_DoesNotAllowEmptyContent()
    {
        string schema = "<xs:complexType name='b'><xs:choice><xs:element name='e1'/><xs:element name='e2'/></xs:choice></xs:complexType><xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:choice><xs:element name='e1' minOccurs='0' maxOccurs='0'/><xs:element name='e2'/></xs:choice></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    private const string SimpleBase =
        "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:integer'><xs:attribute name='x'/></xs:extension></xs:simpleContent></xs:complexType>";

    private static string SimpleRestrict(string facets, string attributes = "") =>
        SimpleBase + "<xs:complexType name='d'><xs:simpleContent><xs:restriction base='b'>" + facets + attributes + "</xs:restriction></xs:simpleContent></xs:complexType>";

    [Test]
    public void SimpleContentRestriction_WithAFacet_IsValid()
    {
        Assert.That(Check(SimpleRestrict("<xs:maxInclusive value='9'/>")), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void SimpleContentRestriction_WithAFacetThatDoesNotFit_IsInvalid()
    {
        Assert.That(Check(SimpleRestrict("<xs:pattern value='[a-z'/>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void SimpleContentRestriction_WithASimpleTypeChild_NarrowsTheContent()
    {
        string schema = SimpleRestrict("<xs:simpleType><xs:restriction base='xs:short'/></xs:simpleType>");

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void SimpleContentRestriction_ProhibitingAnAttribute_IsValid()
    {
        Assert.That(Check(SimpleRestrict(string.Empty, "<xs:attribute name='x' use='prohibited'/>")), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void SimpleContentRestriction_AddingAnAttribute_IsInvalid()
    {
        Assert.That(Check(SimpleRestrict(string.Empty, "<xs:attribute name='extra'/>")), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void SimpleContentRestriction_OfASimpleType_IsInvalid()
    {
        string schema = "<xs:complexType name='d'><xs:simpleContent><xs:restriction base='xs:integer'/></xs:simpleContent></xs:complexType>";

        Assert.That(Check(schema), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
