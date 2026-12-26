using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Facet values must be consistent with the base type (MS IDREFS_enumeration001, QName_enumeration001, int_minExclusive006i, QName009).</summary>
[TestFixture]
public class DatatypeConsistencyTests
{
    private const string Xs = "xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    private static SchemaCheckResult Check(string body, string version = "Xsd10")
    {
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        return SchemaChecker.Check(XDocument.Parse("<xs:schema " + Xs + ">" + body + "</xs:schema>", LoadOptions.SetLineInfo), xsd);
    }

    [TestCase("IDREFS", "")]
    [TestCase("NMTOKENS", "  ")]
    [TestCase("QName", "")]
    [TestCase("QName", "a:b:c")]
    public void Enumeration_AValueTheBaseTypeRejects_IsASchemaError(string baseType, string value)
    {
        // Arrange
        string body = "<xs:simpleType name='t'><xs:restriction base='xs:" + baseType + "'><xs:enumeration value='" + value + "'/></xs:restriction></xs:simpleType>";

        // Act
        SchemaCheckResult check = Check(body);

        // Assert
        Assert.That(check.Schema, Is.Null);
    }

    [TestCase("IDREFS", "a b")]
    [TestCase("NMTOKENS", "x")]
    [TestCase("QName", "a")]
    [TestCase("QName", "xs:string")]
    public void Enumeration_AValueTheBaseTypeAccepts_IsAccepted(string baseType, string value)
    {
        // Arrange
        string body = "<xs:simpleType name='t'><xs:restriction base='xs:" + baseType + "'><xs:enumeration value='" + value + "'/></xs:restriction></xs:simpleType>";

        // Act
        SchemaCheckResult check = Check(body);

        // Assert
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
    }

    private static string DerivedBounds(string baseFacet, string derivedFacet, string derivedValue) =>
        "<xs:simpleType name='base'><xs:restriction base='xs:int'><xs:" + baseFacet + " value='10'/></xs:restriction></xs:simpleType>"
        + "<xs:simpleType name='derived'><xs:restriction base='base'><xs:" + derivedFacet + " value='" + derivedValue + "'/></xs:restriction></xs:simpleType>";

    [TestCase("maxExclusive", "minExclusive", "10", false)]
    [TestCase("maxExclusive", "minExclusive", "11", false)]
    [TestCase("maxExclusive", "minExclusive", "9", true)]
    [TestCase("minExclusive", "maxExclusive", "10", false)]
    [TestCase("minExclusive", "maxExclusive", "11", true)]
    [TestCase("maxInclusive", "minExclusive", "9", true)]
    public void ExclusiveBounds_ThatMeetAcrossTwoSteps_AreRejectedOnlyWhenTheyMeet(string baseFacet, string derivedFacet, string value, bool accepted)
    {
        // Arrange
        string body = DerivedBounds(baseFacet, derivedFacet, value);

        // Act
        SchemaCheckResult check = Check(body);

        // Assert
        Assert.That(check.Schema is not null, Is.EqualTo(accepted), string.Join("; ", check.Errors));
    }

    [Test]
    public void QName_WithTheXmlnsPrefix_IsNotValid()
    {
        // Arrange
        SchemaCheckResult check = Check("<xs:element name='q' type='xs:QName'/>");

        // Act
        string xmlns = InstanceValidator.Validate(check.Schema!, XDocument.Parse("<q xmlns:p='urn:p'>xmlns:p</q>"), XsdVersion.Xsd10).Outcome.ToString();
        string bound = InstanceValidator.Validate(check.Schema!, XDocument.Parse("<q xmlns:p='urn:p'>p:x</q>"), XsdVersion.Xsd10).Outcome.ToString();

        // Assert
        Assert.That(xmlns, Is.EqualTo("Invalid"));
        Assert.That(bound, Is.EqualTo("Valid"));
    }
}
