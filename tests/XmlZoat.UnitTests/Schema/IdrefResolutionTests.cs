using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An IDREF must match an ID in both versions, and an ID can come from a list, a union or a default (msData idIDREF s3_3_4v10, v11, v26, ii02, ii26).</summary>
[TestFixture]
public class IdrefResolutionTests
{
    private const string Types =
        "<xs:simpleType name='ids'><xs:list itemType='xs:ID'/></xs:simpleType>"
        + "<xs:simpleType name='idOrInt'><xs:union memberTypes='xs:integer xs:ID'/></xs:simpleType>";

    private static string Validate(string schemaBody, string instance, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + Types + schemaBody + "</xs:schema>";
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsdVersion);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsdVersion).Outcome.ToString();
    }

    private const string TwoChildren =
        "<xs:element name='root'><xs:complexType><xs:sequence>"
        + "<xs:element name='id' type='{0}'/><xs:element name='ref' type='xs:IDREF'/></xs:sequence></xs:complexType></xs:element>";

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnIdrefThatMatchesNoId_IsInvalid(string version)
    {
        Assert.That(Validate(string.Format(TwoChildren, "xs:ID"), "<root><id>a</id><ref>b</ref></root>", version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnIdrefThatMatchesAnId_IsValid(string version)
    {
        Assert.That(Validate(string.Format(TwoChildren, "xs:ID"), "<root><id>a</id><ref>a</ref></root>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnItemOfAListOfIds_IsAnId(string version)
    {
        Assert.That(Validate(string.Format(TwoChildren, "ids"), "<root><id>a b c</id><ref>c</ref></root>", version), Is.EqualTo("Valid"));
        Assert.That(Validate(string.Format(TwoChildren, "ids"), "<root><id>a b c</id><ref>d</ref></root>", version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AUnionValueThatTheIdMemberTakes_IsAnId(string version)
    {
        Assert.That(Validate(string.Format(TwoChildren, "idOrInt"), "<root><id>abc</id><ref>abc</ref></root>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AUnionValueThatAnEarlierMemberTakes_IsNotAnId(string version)
    {
        Assert.That(Validate(string.Format(TwoChildren, "idOrInt"), "<root><id>123</id><ref>123</ref></root>", version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd11")]
    public void ADefaultedAttributeValue_IsAnId(string version)
    {
        const string body = "<xs:element name='root'><xs:complexType><xs:sequence><xs:element name='ref' type='xs:IDREF'/></xs:sequence>"
            + "<xs:attribute name='key' type='xs:ID' default='zxc'/></xs:complexType></xs:element>";
        Assert.That(Validate(body, "<root><ref>zxc</ref></root>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd11")]
    public void ADefaultedElementValue_IsAnId(string version)
    {
        const string body = "<xs:element name='root'><xs:complexType><xs:sequence>"
            + "<xs:element name='id' type='xs:ID' default='asd'/><xs:element name='ref' type='xs:IDREF'/></xs:sequence></xs:complexType></xs:element>";
        Assert.That(Validate(body, "<root><id/><ref>asd</ref></root>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd11")]
    public void AnIdInTheContentOfTheRoot_DenotesNoElement(string version)
    {
        const string body = "<xs:element name='root'><xs:complexType><xs:simpleContent><xs:extension base='ids'>"
            + "<xs:attribute name='r' type='xs:IDREF'/></xs:extension></xs:simpleContent></xs:complexType></xs:element>";
        Assert.That(Validate(body, "<root r='b2'>b1 b2 b3</root>", version), Is.EqualTo("Invalid"));
    }
}
