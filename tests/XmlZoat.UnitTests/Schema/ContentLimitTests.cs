using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Two limits on content: a reference to an xs:all group that is a complex type's whole content has maxOccurs 1, and the simpleType of a simple content restriction derives from the base's simple content (msData particlesEa025, particlesZ018).</summary>
[TestFixture]
public class ContentLimitTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [TestCase("Xsd10", "", true)]
    [TestCase("Xsd11", "", true)]
    [TestCase("Xsd10", "minOccurs='0'", true)]
    [TestCase("Xsd11", "minOccurs='1' maxOccurs='1'", true)]
    [TestCase("Xsd10", "maxOccurs='2'", false)]
    [TestCase("Xsd11", "maxOccurs='2'", false)]
    [TestCase("Xsd11", "maxOccurs='unbounded'", false)]
    public void AReferenceToAnAllGroup_HasMaxOccursOne(string version, string occurs, bool expected)
    {
        string body = "<xs:group name='g'><xs:all><xs:element name='a'/><xs:element name='b'/></xs:all></xs:group>"
            + "<xs:element name='doc'><xs:complexType><xs:group ref='g' " + occurs + "/></xs:complexType></xs:element>";

        Assert.That(Compiles(body, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", "maxOccurs='3'", true)]
    [TestCase("Xsd11", "maxOccurs='3'", true)]
    public void AReferenceToASequenceGroup_MayRepeat(string version, string occurs, bool expected)
    {
        string body = "<xs:group name='g'><xs:sequence><xs:element name='a'/></xs:sequence></xs:group>"
            + "<xs:element name='doc'><xs:complexType><xs:group ref='g' " + occurs + "/></xs:complexType></xs:element>";

        Assert.That(Compiles(body, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", "<xs:simpleType><xs:list itemType='xs:int'/></xs:simpleType>", false)]
    [TestCase("Xsd11", "<xs:simpleType><xs:list itemType='xs:int'/></xs:simpleType>", false)]
    [TestCase("Xsd10", "<xs:simpleType><xs:restriction base='xs:integer'/></xs:simpleType>", true)]
    [TestCase("Xsd11", "<xs:simpleType><xs:restriction base='xs:integer'/></xs:simpleType>", true)]
    [TestCase("Xsd10", "<xs:simpleType><xs:restriction base='xs:string'/></xs:simpleType>", false)]
    [TestCase("Xsd11", "<xs:maxInclusive value='5'/>", true)]
    public void ASimpleContentRestriction_TakesASimpleTypeDerivedFromTheBase(string version, string content, bool expected)
    {
        string body = "<xs:complexType name='b'><xs:simpleContent><xs:extension base='xs:decimal'/></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='r'><xs:simpleContent><xs:restriction base='b'>" + content + "</xs:restriction></xs:simpleContent></xs:complexType>";

        Assert.That(Compiles(body, version), Is.EqualTo(expected));
    }
}
