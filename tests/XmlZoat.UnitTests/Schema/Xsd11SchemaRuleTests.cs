using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Four schema rules that differ between the versions: a prohibited attribute with a fixed value, anySimpleType in a union, a complex content extension of a simple content type, and open content without a model in a restriction (msData attKb009, attP029, stE053, particlesZ031; saxon complex018).</summary>
[TestFixture]
public class Xsd11SchemaRuleTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [TestCase("Xsd10", "use='prohibited' fixed='abc'", true)]
    [TestCase("Xsd11", "use='prohibited' fixed='abc'", false)]
    [TestCase("Xsd11", "use='prohibited'", true)]
    [TestCase("Xsd11", "use='optional' fixed='abc'", true)]
    [TestCase("Xsd11", "use='required' fixed='abc'", true)]
    public void AProhibitedAttributeWithAFixedValue_IsAnErrorOnlyInXsd11(string version, string attributes, bool expected)
    {
        Assert.That(Compiles("<xs:complexType name='t'><xs:attribute name='a' " + attributes + "/></xs:complexType>", version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", true)]
    [TestCase("Xsd11", false)]
    public void AnAnySimpleTypeMemberOfAUnion_IsAnErrorOnlyInXsd11(string version, bool expected)
    {
        const string body = "<xs:simpleType name='u'><xs:union memberTypes='xs:boolean xs:anySimpleType'/></xs:simpleType>";

        Assert.That(Compiles(body, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", true)]
    [TestCase("Xsd11", false)]
    public void AComplexContentExtensionOfSimpleContent_IsAnErrorOnlyInXsd11(string version, bool expected)
    {
        const string body =
            "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:string'><xs:attribute name='f'/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='d'><xs:complexContent><xs:extension base='b'><xs:attribute name='g'/></xs:extension></xs:complexContent></xs:complexType>";

        Assert.That(Compiles(body, version), Is.EqualTo(expected));
    }

    [TestCase("[--z]*", false)]
    [TestCase("[!--]*", false)]
    [TestCase("[a-z-[aeiou]]", true)]
    [TestCase("[-a-z]", true)]
    [TestCase("[a-z-]", true)]
    [TestCase("[\\--z]", true)]
    public void Xsd11_AnUnescapedHyphenCannotStartOrEndARange(string pattern, bool expected)
    {
        string body = "<xs:simpleType name='s'><xs:restriction base='xs:string'><xs:pattern value='" + pattern + "'/></xs:restriction></xs:simpleType>";

        Assert.That(Compiles(body, "Xsd11"), Is.EqualTo(expected));
    }

    [TestCase("<xs:attribute name='a' type='u'/>", false)]
    [TestCase("<xs:element name='e' type='u'/>", false)]
    [TestCase("", true)]
    public void Xsd11_AUnionWithBareNotationCannotTypeADeclaration(string declaration, bool expected)
    {
        string body = "<xs:simpleType name='u'><xs:union memberTypes='xs:QName xs:NOTATION'/></xs:simpleType>" + declaration;

        Assert.That(Compiles(body, "Xsd11"), Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("<xs:sequence><xs:element name='c' minOccurs='0'/></xs:sequence>")]
    public void Xsd11_OpenContentInARestriction_NeedsAContentModel(string model)
    {
        string body =
            "<xs:complexType name='b'><xs:openContent><xs:any namespace='##any'/></xs:openContent><xs:sequence><xs:element name='c' minOccurs='0'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:openContent><xs:any namespace='##other'/></xs:openContent>" + model + "</xs:restriction></xs:complexContent></xs:complexType>";

        Assert.That(Compiles(body, "Xsd11"), Is.EqualTo(model.Length > 0));
    }
}
