using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The content of an attribute group reference, and the XSD 1.0 limit of one ID attribute per element (msData attgD037 to attgD039, annotB010, attZ014a, attZ014b).</summary>
[TestFixture]
public class AttributeGroupReferenceAndIdAttributeTests
{
    private static SchemaCheckResult Check(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    private static bool Compiles(string refContent, string version)
    {
        string body = "<xs:attributeGroup name='g'><xs:attribute name='a'/></xs:attributeGroup>"
            + "<xs:complexType name='t'><xs:attributeGroup ref='g'>" + refContent + "</xs:attributeGroup></xs:complexType>";
        return Check(body, version).Schema is not null;
    }

    [TestCase("Xsd10", "")]
    [TestCase("Xsd11", "")]
    [TestCase("Xsd10", "<xs:annotation/>")]
    [TestCase("Xsd11", "<xs:annotation><xs:documentation>text</xs:documentation></xs:annotation>")]
    public void AnAttributeGroupReference_MayHoldOneAnnotation(string version, string content)
    {
        Assert.That(Compiles(content, version), Is.True);
    }

    [TestCase("Xsd10", "<xs:attribute name='b'/>")]
    [TestCase("Xsd11", "<xs:attributeGroup ref='g'/>")]
    [TestCase("Xsd10", "<xs:anyAttribute/>")]
    [TestCase("Xsd11", "<xs:annotation/><xs:annotation/>")]
    public void AnythingElseInAnAttributeGroupReference_IsAnError(string version, string content)
    {
        Assert.That(Compiles(content, version), Is.False);
    }

    private static string Validate(string instance, string version)
    {
        const string body = "<xs:complexType name='t'><xs:attribute name='x' type='xs:ID'/><xs:anyAttribute processContents='lax'/></xs:complexType>"
            + "<xs:attribute name='y' type='xs:ID'/><xs:attribute name='z' type='xs:string'/><xs:element name='doc' type='t'/>";
        SchemaCheckResult check = Check(body, version);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome.ToString();
    }

    [TestCase("<doc x='a' y='b'/>", "Xsd10", "Invalid")]
    [TestCase("<doc x='a' y='b'/>", "Xsd11", "Valid")]
    [TestCase("<doc x='a'/>", "Xsd10", "Valid")]
    [TestCase("<doc y='b'/>", "Xsd10", "Valid")]
    [TestCase("<doc x='a' z='c'/>", "Xsd10", "Valid")]
    public void TwoIdAttributesOnOneElement_AreInvalidInXsd10Only(string instance, string version, string expected)
    {
        Assert.That(Validate(instance, version), Is.EqualTo(expected));
    }

    [Test]
    public void TheIdAttributeCount_StartsAgainOnEachElement()
    {
        const string body = "<xs:complexType name='t'><xs:sequence><xs:element name='c' type='u' maxOccurs='3'/></xs:sequence><xs:attribute name='x' type='xs:ID'/></xs:complexType>"
            + "<xs:complexType name='u'><xs:attribute name='x' type='xs:ID'/></xs:complexType><xs:element name='doc' type='t'/>";
        SchemaCheckResult check = Check(body, "Xsd10");
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        var instance = XDocument.Parse("<doc x='a1'><c x='a2'/><c x='a3'/></doc>");

        Assert.That(InstanceValidator.Validate(check.Schema!, instance, XsdVersion.Xsd10).Outcome.ToString(), Is.EqualTo("Valid"));
    }
}
