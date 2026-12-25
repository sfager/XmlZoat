using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An assertion sees an xs:QName attribute as a QName whose namespace is the one its prefix is bound to where it appears (saxon assert024).</summary>
[TestFixture]
public class AssertionQNameTests
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private static string Validate(string test, string instance)
    {
        string schema = "<xsd:schema xmlns:xsd='" + Xs + "'><xsd:element name='Test'><xsd:complexType><xsd:sequence><xsd:element name='Rule' maxOccurs='unbounded'><xsd:complexType>"
            + "<xsd:attribute name='name' type='xsd:QName' use='required'/><xsd:assert test=\"" + test + "\"/></xsd:complexType></xsd:element></xsd:sequence></xsd:complexType></xsd:element></xsd:schema>";
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    [TestCase("@name eq xsd:QName('xsd:element')", "<Test xmlns:xsd='" + Xs + "'><Rule name='xsd:element'/></Test>", "Valid")]
    [TestCase("@name eq xsd:QName('xsd:element')", "<Test xmlns:xsd='" + Xs + "'><Rule name='xsd:attribute'/></Test>", "Invalid")]
    [TestCase("@name eq xsd:QName('xsd:element')", "<Test xmlns:q='" + Xs + "'><Rule name='q:element'/></Test>", "Valid")]
    [TestCase("@name eq xsd:QName('xsd:element')", "<Test xmlns:xsd='urn:other'><Rule name='xsd:element' xmlns:xsd='" + Xs + "'/></Test>", "Valid")]
    [TestCase("@name eq xsd:QName('xsd:element')", "<Test xmlns:xsd='urn:other'><Rule name='xsd:element'/></Test>", "Invalid")]
    [TestCase("namespace-uri-from-QName(@name) eq '" + Xs + "' and local-name-from-QName(@name) eq 'element'", "<Test xmlns:xsd='" + Xs + "'><Rule name='xsd:element'/></Test>", "Valid")]
    [TestCase("@name instance of attribute()", "<Test xmlns:xsd='" + Xs + "'><Rule name='xsd:element'/></Test>", "Valid")]
    public void AQNameAttribute_ComparesByNamespaceAndLocalName(string test, string instance, string expected)
    {
        Assert.That(Validate(test, instance), Is.EqualTo(expected));
    }
}
