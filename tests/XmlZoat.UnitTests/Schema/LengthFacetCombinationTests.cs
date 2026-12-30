using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>length</c> beside <c>minLength</c> or <c>maxLength</c> in one derivation step (XSD 1.0 and 1.1 Part 2 §4.3.1.4).</summary>
[TestFixture]
public class LengthFacetCombinationTests
{
    private static string Check(string baseType, string facets, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:simpleType name='t'><xs:restriction base='" + baseType + "'>" + facets + "</xs:restriction></xs:simpleType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome.ToString();
    }

    [TestCase("xs:IDREFS", "<xs:length value='5'/><xs:minLength value='1'/>", "Xsd10", "Valid")]
    [TestCase("xs:NMTOKENS", "<xs:length value='5'/><xs:minLength value='1'/>", "Xsd10", "Valid")]
    [TestCase("xs:IDREFS", "<xs:length value='5'/><xs:minLength value='2'/>", "Xsd10", "Invalid")]
    [TestCase("xs:IDREFS", "<xs:length value='5'/><xs:maxLength value='10'/>", "Xsd10", "Invalid")]
    [TestCase("xs:string", "<xs:length value='5'/><xs:minLength value='1'/>", "Xsd10", "Invalid")]
    [TestCase("xs:string", "<xs:length value='5'/><xs:minLength value='1'/>", "Xsd11", "Invalid")]
    [TestCase("xs:IDREFS", "<xs:length value='5'/><xs:minLength value='1'/>", "Xsd11", "Valid")]
    public void LengthWithMinOrMaxLength_IsAllowedOnlyWhenTheBaseHasThatValue(string baseType, string facets, string version, string expected)
    {
        Assert.That(Check(baseType, facets, version), Is.EqualTo(expected));
    }
}
