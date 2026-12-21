using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The <c>enumeration</c> facet of <c>xs:QName</c>, <c>xs:NOTATION</c> and lists of them, compared by expanded name (XSD 1.1 Part 2 §3.3.18, §4.3.5).</summary>
[TestFixture]
public class QNameEnumerationTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:a='urn:a' xmlns:b='urn:b' targetNamespace='urn:t' xmlns='urn:t' elementFormDefault='qualified'>";

    private static string Validate(string body, string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        SchemaCheckResult result = SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), version);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), version).Outcome.ToString();
    }

    private const string QNames = "<xs:simpleType name='q'><xs:restriction base='xs:QName'><xs:enumeration value='a:one'/><xs:enumeration value='b:two'/></xs:restriction></xs:simpleType><xs:element name='root' type='q'/>";

    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a'>a:one</root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:x='urn:b'>x:two</root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:a='urn:b'>a:one</root>", "Invalid")]
    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a'>a:three</root>", "Invalid")]
    [TestCase("<root xmlns='urn:t'>one</root>", "Invalid")]
    public void AQName_IsComparedByNamespaceAndLocalName_NotByPrefix(string instance, string expected)
    {
        // Arrange and Act
        string outcome = Validate(QNames, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [TestCase("<root xmlns='urn:t'>one</root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a'>a:one</root>", "Invalid")]
    public void AnUnprefixedEnumerationValue_TakesTheDefaultNamespaceInScope(string instance, string expected)
    {
        string schema = "<xs:simpleType name='q'><xs:restriction base='xs:QName'><xs:enumeration xmlns='urn:t' value='one'/></xs:restriction></xs:simpleType><xs:element name='root' type='q'/>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a' xmlns:b='urn:b'>a:one b:two</root>", "Valid")]
    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a' xmlns:b='urn:b'>b:two a:one</root>", "Invalid")]
    [TestCase("<root xmlns='urn:t' xmlns:a='urn:a'>a:one</root>", "Invalid")]
    public void AListOfQNames_IsComparedItemByItem(string instance, string expected)
    {
        string schema = "<xs:simpleType name='l'><xs:list itemType='xs:QName'/></xs:simpleType>"
            + "<xs:simpleType name='q'><xs:restriction base='l'><xs:enumeration value='a:one b:two'/></xs:restriction></xs:simpleType>"
            + "<xs:element name='root' type='q'/>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<root xmlns='urn:t'>jpeg</root>", "Valid")]
    [TestCase("<root xmlns='urn:t'>gif</root>", "Invalid")]
    public void ANotationEnumeration_IsComparedByExpandedName(string instance, string expected)
    {
        string schema = "<xs:notation name='jpeg' public='image/jpeg'/>"
            + "<xs:simpleType name='n'><xs:restriction base='xs:NOTATION'><xs:enumeration value='jpeg'/></xs:restriction></xs:simpleType>"
            + "<xs:element name='root' type='n'/>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }
}
