using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A substitution group member with no type of its own may have its own type alternatives (XSD 1.1; saxon cta0040, cta0041).</summary>
[TestFixture]
public class MemberTypeAlternativesTests
{
    private const string Types =
        "<xs:complexType name='tInteger'><xs:simpleContent><xs:extension base='xs:integer'><xs:attribute name='k'/></xs:extension></xs:simpleContent></xs:complexType>"
        + "<xs:complexType name='tInt'><xs:simpleContent><xs:extension base='xs:int'><xs:attribute name='k'/></xs:extension></xs:simpleContent></xs:complexType>"
        + "<xs:complexType name='tDate'><xs:simpleContent><xs:extension base='xs:date'><xs:attribute name='k'/></xs:extension></xs:simpleContent></xs:complexType>";

    private const string Schema = Types
        + "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element ref='chap' maxOccurs='unbounded'/></xs:sequence></xs:complexType></xs:element>"
        + "<xs:element name='chap'><xs:alternative test='@k=\"n\"' type='tInteger'/><xs:alternative test='@k=\"d\"' type='tDate'/></xs:element>"
        + "<xs:element name='appendix' substitutionGroup='chap'><xs:alternative test='@k=\"n\"' type='tInt'/><xs:alternative test='@k=\"d\"' type='tDate'/></xs:element>";

    private static string Validate(string instance)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + Schema + "</xs:schema>";
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    [TestCase("<doc><appendix k='n'>5</appendix></doc>", "Valid")]
    [TestCase("<doc><appendix k='n'>five</appendix></doc>", "Invalid")]
    [TestCase("<doc><appendix k='d'>2020-01-02</appendix></doc>", "Valid")]
    [TestCase("<doc><appendix k='d'>nope</appendix></doc>", "Invalid")]
    [TestCase("<doc><chap k='n'>7</chap><appendix k='n'>5</appendix></doc>", "Valid")]
    public void AMemberWithItsOwnAlternatives_ChoosesAmongThem(string instance, string expected)
    {
        Assert.That(Validate(instance), Is.EqualTo(expected));
    }
}
