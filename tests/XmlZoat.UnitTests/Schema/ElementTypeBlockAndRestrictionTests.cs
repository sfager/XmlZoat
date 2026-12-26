using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A restricted element's type may not be derived by extension, and block on an element covers every step up to xs:anyType (MS particlesIj008, particlesIg003).</summary>
[TestFixture]
public class ElementTypeBlockAndRestrictionTests
{
    private static SchemaCheckResult Check(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    private const string Types =
        "<xs:complexType name='foo'><xs:sequence><xs:element name='f1'/></xs:sequence></xs:complexType>"
        + "<xs:complexType name='viaExt'><xs:complexContent><xs:extension base='foo'><xs:sequence><xs:element name='f2'/></xs:sequence></xs:extension></xs:complexContent></xs:complexType>"
        + "<xs:complexType name='viaRes'><xs:complexContent><xs:restriction base='foo'><xs:sequence><xs:element name='f1'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

    private static string Restriction(string baseType, string derivedType) =>
        Types + "<xs:complexType name='B'><xs:sequence><xs:element name='c' type='" + baseType + "'/></xs:sequence></xs:complexType>"
        + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='B'><xs:sequence><xs:element name='c' type='" + derivedType + "'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

    [TestCase("foo", "viaExt", false)]
    [TestCase("foo", "viaRes", true)]
    [TestCase("foo", "foo", true)]
    [TestCase("viaExt", "foo", false)]
    public void ARestrictedElementsType_MayNotBeDerivedByExtension(string baseType, string derivedType, bool accepted)
    {
        foreach (string version in new[] { "Xsd10", "Xsd11" })
        {
            // Arrange
            string body = Restriction(baseType, derivedType);

            // Act
            SchemaCheckResult check = Check(body, version);

            // Assert
            Assert.That(check.Schema is not null, Is.EqualTo(accepted), version + ": " + string.Join("; ", check.Errors));
        }
    }

    [TestCase("restriction", false)]
    [TestCase("extension", false)]
    [TestCase("", true)]
    public void BlockOnAnAnyTypeElement_CoversEveryStepUpToAnyType(string block, bool valid)
    {
        // Arrange: ext extends base, which is a restriction of xs:anyType by omission of a base.
        string body = "<xs:complexType name='base'><xs:choice><xs:element name='e1'/></xs:choice></xs:complexType>"
            + "<xs:complexType name='ext'><xs:complexContent><xs:extension base='base'/></xs:complexContent></xs:complexType>"
            + "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='e' " + (block.Length > 0 ? "block='" + block + "'" : string.Empty) + "/></xs:sequence></xs:complexType></xs:element>";
        SchemaCheckResult check = Check(body, "Xsd10");
        var instance = XDocument.Parse("<doc xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'><e xsi:type='ext'><e1/></e></doc>");

        // Act
        ValidationResult result = InstanceValidator.Validate(check.Schema!, instance, XsdVersion.Xsd10);

        // Assert
        Assert.That(result.Outcome.ToString() == "Valid", Is.EqualTo(valid), result.Outcome + ": " + result.Message);
    }
}
