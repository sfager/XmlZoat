using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A prohibited attribute in an attribute group does not remove the attribute a restriction inherits (msData attZ015).</summary>
[TestFixture]
public class ProhibitedGroupAttributeTests
{
    private static string Validate(string restrictionBody, string instance, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:complexType name='base'><xs:attribute name='a'/></xs:complexType>"
            + "<xs:complexType name='derived'><xs:complexContent><xs:restriction base='base'>" + restrictionBody + "</xs:restriction></xs:complexContent></xs:complexType>"
            + "<xs:attributeGroup name='g'><xs:attribute name='a' use='prohibited'/></xs:attributeGroup>"
            + "<xs:element name='doc' type='derived'/></xs:schema>";
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsdVersion);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsdVersion).Outcome.ToString();
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AProhibitedAttributeInAGroup_LeavesTheInheritedAttributeAllowed(string version)
    {
        Assert.That(Validate("<xs:attributeGroup ref='g'/>", "<doc a='x'/>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AProhibitedAttributeWrittenInTheRestriction_RemovesTheInheritedAttribute(string version)
    {
        Assert.That(Validate("<xs:attribute name='a' use='prohibited'/>", "<doc a='x'/>", version), Is.EqualTo("Invalid"));
    }
}
