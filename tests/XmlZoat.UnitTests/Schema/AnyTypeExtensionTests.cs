using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A complex type may extend xs:anyType, keeping its mixed content of any elements and its attribute wildcard (msData ctZ010, ctZ012a, annotZ002).</summary>
[TestFixture]
public class AnyTypeExtensionTests
{
    private static SchemaCheckResult Compile(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    [TestCase("Xsd10", "<xs:extension base='xs:anyType'/>")]
    [TestCase("Xsd11", "<xs:extension base='xs:anyType'/>")]
    [TestCase("Xsd10", "<xs:extension base='xs:anyType'><xs:attribute name='lang' type='xs:string'/></xs:extension>")]
    [TestCase("Xsd11", "<xs:extension base='xs:anyType'><xs:attribute name='lang' type='xs:string'/></xs:extension>")]
    public void AnExtensionOfAnyType_Compiles(string version, string extension)
    {
        string body = "<xs:complexType name='t'><xs:complexContent mixed='false'>" + extension + "</xs:complexContent></xs:complexType>";

        Assert.That(Compile(body, version).Schema, Is.Not.Null);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnElementOfAnExtensionOfAnyType_AcceptsAnyContentAndAttributes(string version)
    {
        const string body = "<xs:complexType name='t'><xs:complexContent><xs:extension base='xs:anyType'><xs:attribute name='lang' type='xs:string'/></xs:extension></xs:complexContent></xs:complexType>"
            + "<xs:element name='doc' type='t'/>";
        SchemaCheckResult check = Compile(body, version);
        Assert.That(check.Schema, Is.Not.Null);
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);

        Assert.Multiple(() =>
        {
            Assert.That(InstanceValidator.Validate(check.Schema!, XDocument.Parse("<doc lang='en' other='x'>text <a><b/></a> more</doc>"), xsd).Outcome.ToString(), Is.EqualTo("Valid"));
            Assert.That(InstanceValidator.Validate(check.Schema!, XDocument.Parse("<doc lang='en'/>"), xsd).Outcome.ToString(), Is.EqualTo("Valid"));
        });
    }
}
