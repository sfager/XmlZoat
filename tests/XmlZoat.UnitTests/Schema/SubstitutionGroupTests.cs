using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Substitution groups (XSD 1.1 Part 1 §3.3.2, §3.3.6).</summary>
[TestFixture]
public class SubstitutionGroupTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t' elementFormDefault='qualified'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Group =
        "<xs:element name='head' type='xs:integer'/><xs:element name='member' substitutionGroup='t:head'/><xs:element name='grand' type='xs:int' substitutionGroup='t:member'/>"
        + "<xs:element name='root'><xs:complexType><xs:sequence><xs:element ref='t:head' maxOccurs='3'/></xs:sequence></xs:complexType></xs:element>";

    [TestCase("<root xmlns='urn:t'><head>1</head></root>", "Valid")]
    [TestCase("<root xmlns='urn:t'><member>1</member><grand>2</grand></root>", "Valid")]
    [TestCase("<root xmlns='urn:t'><member>x</member></root>", "Invalid")]
    [TestCase("<root xmlns='urn:t'><other/></root>", "Invalid")]
    public void Members_CanStandForTheHead(string instance, string expected)
    {
        Assert.That(Validate(Group, instance), Is.EqualTo(expected));
    }

    [Test]
    public void AnAbstractHead_IsReplacedByAMember()
    {
        string schema = Group.Replace("name='head' type='xs:integer'", "name='head' type='xs:integer' abstract='true'");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<root xmlns='urn:t'><head>1</head></root>"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, "<root xmlns='urn:t'><member>1</member></root>"), Is.EqualTo("Valid"));
        });
    }

    [Test]
    public void BlockSubstitution_KeepsMembersOut()
    {
        string schema = Group.Replace("name='head' type='xs:integer'", "name='head' type='xs:integer' block='substitution'");

        Assert.That(Validate(schema, "<root xmlns='urn:t'><member>1</member></root>"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void ABlockedDerivation_KeepsAMemberOutOfTheContentModel()
    {
        string schema = "<xs:element name='head' type='xs:integer' block='restriction'/><xs:element name='member' type='xs:int' substitutionGroup='t:head'/>"
            + "<xs:element name='root'><xs:complexType><xs:sequence><xs:element ref='t:head'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Validate(schema, "<root xmlns='urn:t'><member>1</member></root>"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AMemberWithoutAType_TakesTheHeads()
    {
        string schema = "<xs:element name='head' type='xs:int'/><xs:element name='member' substitutionGroup='t:head'/>";

        Assert.That(Validate(schema, "<member xmlns='urn:t'>abc</member>"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AMemberWhoseTypeIsNotDerived_IsInvalid()
    {
        string schema = "<xs:element name='head' type='xs:int'/><xs:element name='member' type='xs:string' substitutionGroup='t:head'/>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AFinalHead_ForbidsADerivationByRestriction()
    {
        string schema = "<xs:element name='head' type='xs:integer' final='restriction'/><xs:element name='member' type='xs:int' substitutionGroup='t:head'/>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ACircularGroup_IsInvalid()
    {
        string schema = "<xs:element name='a' substitutionGroup='t:b'/><xs:element name='b' substitutionGroup='t:a'/>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ARestriction_MayNarrowAHeadToAMember()
    {
        string schema = Group
            + "<xs:complexType name='base'><xs:sequence><xs:element ref='t:head'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='derived'><xs:complexContent><xs:restriction base='t:base'><xs:sequence><xs:element ref='t:member'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }
}
