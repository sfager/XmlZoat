using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xsi:type</c> and <c>xsi:nil</c> (XSD 1.1 Part 1 §3.3.4.3, §2.6.1).</summary>
[TestFixture]
public class XsiTypeAndNilTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t' elementFormDefault='qualified'>";

    private const string Types =
        "<xs:complexType name='B' block='restriction'><xs:sequence><xs:element name='a' minOccurs='0'/></xs:sequence></xs:complexType>"
        + "<xs:complexType name='E'><xs:complexContent><xs:extension base='t:B'><xs:sequence><xs:element name='b'/></xs:sequence></xs:extension></xs:complexContent></xs:complexType>"
        + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'><xs:sequence/></xs:restriction></xs:complexContent></xs:complexType>"
        + "<xs:complexType name='Abs' abstract='true'><xs:complexContent><xs:extension base='t:B'/></xs:complexContent></xs:complexType>"
        + "<xs:simpleType name='Short'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>"
        + "<xs:element name='e' type='t:B'/><xs:element name='n' type='xs:integer' nillable='true'/><xs:element name='m' type='xs:integer'/>"
        + "<xs:element name='s' type='xs:integer'/>";

    private static string Validate(string instance)
    {
        SchemaCheckResult result = SchemaChecker.Check(XDocument.Parse(Header + Types + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Ns = " xmlns='urn:t' xmlns:t='urn:t' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    [TestCase("<e" + Ns + " xsi:type='t:E'><b/></e>", "Valid")]
    [TestCase("<e" + Ns + " xsi:type='t:E'/>", "Invalid")]
    [TestCase("<e" + Ns + " xsi:type='t:B'/>", "Valid")]
    [TestCase("<e" + Ns + " xsi:type='t:R'/>", "Invalid")]
    [TestCase("<e" + Ns + " xsi:type='t:Abs'/>", "Invalid")]
    [TestCase("<e" + Ns + " xsi:type='t:Missing'/>", "Invalid")]
    [TestCase("<e" + Ns + " xsi:type='xs:string'/>", "Invalid")]
    [TestCase("<e" + Ns + " xsi:type='bad name'/>", "Invalid")]
    public void XsiType_OnAComplexElement(string instance, string expected)
    {
        Assert.That(Validate(instance), Is.EqualTo(expected));
    }

    [TestCase("<m" + Ns + " xsi:type='t:Short'>5</m>", "Valid")]
    [TestCase("<m" + Ns + " xsi:type='t:Short'>50</m>", "Invalid")]
    [TestCase("<m" + Ns + " xsi:type='xs:string'>x</m>", "Invalid")]
    [TestCase("<m" + Ns + " xsi:type='xs:int'>7</m>", "Valid")]
    [TestCase("<m" + Ns + " xsi:type='t:B'/>", "Invalid")]
    public void XsiType_OnASimpleElement(string instance, string expected)
    {
        Assert.That(Validate(instance), Is.EqualTo(expected));
    }

    [TestCase("<n" + Ns + " xsi:nil='true'/>", "Valid")]
    [TestCase("<n" + Ns + " xsi:nil='true'>5</n>", "Invalid")]
    [TestCase("<n" + Ns + " xsi:nil='1'/>", "Valid")]
    [TestCase("<n" + Ns + " xsi:nil='false'>5</n>", "Valid")]
    [TestCase("<n" + Ns + " xsi:nil='maybe'/>", "Invalid")]
    [TestCase("<n" + Ns + "/>", "Invalid")]
    [TestCase("<m" + Ns + " xsi:nil='true'/>", "Invalid")]
    [TestCase("<m" + Ns + " xsi:nil='false'>5</m>", "Invalid")]
    public void XsiNil_NeedsANillableElementWithNoContent(string instance, string expected)
    {
        Assert.That(Validate(instance), Is.EqualTo(expected));
    }
}
