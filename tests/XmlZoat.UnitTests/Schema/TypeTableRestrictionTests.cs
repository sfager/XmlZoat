using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The type table of an element in a restriction against the base element's (XSD 1.1; saxon cta0043).</summary>
[TestFixture]
public class TypeTableRestrictionTests
{
    private static bool Compiles(string restrictedElement, string version)
    {
        const string types = "<xs:complexType name='ta'><xs:simpleContent><xs:extension base='xs:integer'><xs:attribute name='k' type='xs:string'/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='tb'><xs:simpleContent><xs:extension base='xs:string'><xs:attribute name='k' type='xs:string'/></xs:extension></xs:simpleContent></xs:complexType>"
            + "<xs:complexType name='ta2'><xs:simpleContent><xs:restriction base='ta'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleContent></xs:complexType>";
        string body = types
            + "<xs:complexType name='base'><xs:sequence><xs:element name='e'><xs:alternative test='@k=\"a\"' type='ta'/><xs:alternative test='@k=\"b\"' type='tb'/></xs:element></xs:sequence></xs:complexType>"
            + "<xs:complexType name='derived'><xs:complexContent><xs:restriction base='base'><xs:sequence>" + restrictedElement + "</xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [TestCase("<xs:element name='e'><xs:alternative test='@k=\"a\"' type='ta'/><xs:alternative test='@k=\"b\"' type='tb'/></xs:element>", true)]
    [TestCase("<xs:element name='e'><xs:alternative test='@k=\"a\"' type='ta2'/><xs:alternative test='@k=\"b\"' type='tb'/></xs:element>", true)]
    [TestCase("<xs:element name='e'><xs:alternative test='@k=\"a\"' type='tb'/><xs:alternative test='@k=\"b\"' type='tb'/></xs:element>", false)]
    [TestCase("<xs:element name='e'><xs:alternative test='@k=\"a\"' type='ta'/></xs:element>", false)]
    [TestCase("<xs:element name='e'><xs:alternative test='@k=\"x\"' type='ta'/><xs:alternative test='@k=\"b\"' type='tb'/></xs:element>", false)]
    public void ARestrictedElement_KeepsTheBaseTypeTableInXsd11(string element, bool expected)
    {
        Assert.That(Compiles(element, "Xsd11"), Is.EqualTo(expected));
    }
}
