using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Whether a member type may stand for a union (saxon simple012 to simple016): not once a restriction has narrowed the union with a facet.</summary>
[TestFixture]
public class UnionSubstitutabilityTests
{
    private const string Xsi = " xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    private static string Validate(string unionDefinition, string instanceType, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='doc' type='u'/>" + unionDefinition + "</xs:schema>";
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsd);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse("<doc" + Xsi + " xsi:type='" + instanceType + "'>2010-10-12</doc>"), xsd).Outcome.ToString();
    }

    private const string Plain =
        "<xs:simpleType name='u'><xs:union memberTypes='xs:date xs:time'/></xs:simpleType>";

    private const string Restricted =
        "<xs:simpleType name='u'><xs:restriction base='b'><xs:pattern value='.*'/></xs:restriction></xs:simpleType>"
        + "<xs:simpleType name='b'><xs:union memberTypes='xs:date xs:time'/></xs:simpleType>";

    private const string RestrictedWithoutFacets =
        "<xs:simpleType name='u'><xs:restriction base='b'/></xs:simpleType>"
        + "<xs:simpleType name='b'><xs:union memberTypes='xs:date xs:time'/></xs:simpleType>";

    private const string MemberRestrictedByFacet =
        "<xs:simpleType name='u'><xs:union memberTypes='d xs:time'/></xs:simpleType>"
        + "<xs:simpleType name='d'><xs:restriction><xs:simpleType><xs:union memberTypes='xs:date xs:dateTime'/></xs:simpleType><xs:pattern value='.*Z'/></xs:restriction></xs:simpleType>";

    [TestCase(Plain, "xs:date", "Valid")]
    [TestCase(Restricted, "xs:date", "Invalid")]
    [TestCase(RestrictedWithoutFacets, "xs:date", "Valid")]
    [TestCase(MemberRestrictedByFacet, "xs:date", "Invalid")]
    public void AnXsiTypeNamingAMemberOfAUnion_NeedsAnUnnarrowedUnion(string union, string instanceType, string expected)
    {
        Assert.That(Validate(union, instanceType, "Xsd11"), Is.EqualTo(expected));
    }
}
