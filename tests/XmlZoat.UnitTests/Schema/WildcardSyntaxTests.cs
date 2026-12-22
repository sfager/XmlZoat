using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The <c>namespace</c> tokens of a wildcard, and the number of <c>xs:anyAttribute</c> children (XSD 1.1 Part 1 §3.10.2; msData wildC035, wildK002, wildQ001).</summary>
[TestFixture]
public class WildcardSyntaxTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'>" + body + "</xs:schema>";
        var xsdVersion = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsdVersion).Schema is not null;
    }

    [TestCase("Xsd10", "##target")]
    [TestCase("Xsd11", "##all")]
    [TestCase("Xsd11", "##anyAttribute ##local")]
    [TestCase("Xsd10", "##local ##targetNamespace ##anyAttribute")]
    public void AnUnknownHashToken_IsAnErrorOnAnElementWildcard(string version, string tokens)
    {
        Assert.That(Compiles("<xs:element name='e'><xs:complexType><xs:sequence><xs:any namespace='" + tokens + "'/></xs:sequence></xs:complexType></xs:element>", version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnUnknownHashToken_IsAnErrorOnAnAttributeWildcard(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute namespace='##target'/></xs:complexType>", version), Is.False);
    }

    [Test]
    public void AnUnknownHashToken_IsAnErrorInNotNamespace()
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute notNamespace='##target'/></xs:complexType>", "Xsd11"), Is.False);
    }

    [TestCase("Xsd10", "##local ##targetNamespace")]
    [TestCase("Xsd11", "urn:a urn:b ##local")]
    [TestCase("Xsd10", "##other")]
    [TestCase("Xsd11", "##any")]
    public void TheKeywordsAndNamespaceNames_StillCompile(string version, string tokens)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute namespace='" + tokens + "'/></xs:complexType>", version), Is.True);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void TwoAnyAttributeChildren_AreAnError(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute namespace='##any'/><xs:anyAttribute namespace='##local'/></xs:complexType>", version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void OneAnyAttributeChild_Compiles(string version)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:anyAttribute/></xs:complexType>", version), Is.True);
    }
}
