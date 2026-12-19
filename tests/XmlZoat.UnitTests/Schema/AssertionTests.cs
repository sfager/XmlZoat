using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:assert</c> and the <c>xs:assertion</c> facet (XSD 1.1 Part 1 §3.13, Part 2 §4.3.13).</summary>
[TestFixture]
public class AssertionTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, result.Outcome + ": " + string.Join("; ", result.Errors) + string.Join("; ", result.Unsupported));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Range =
        "<xs:element name='r'><xs:complexType><xs:attribute name='min' type='xs:int'/><xs:attribute name='max' type='xs:int'/><xs:assert test='@min le @max'/></xs:complexType></xs:element>";

    [TestCase("<r min='2' max='10'/>", "Valid")]
    [TestCase("<r min='10' max='2'/>", "Invalid")]
    public void AnAssert_ComparesTheTypedValuesOfAttributes_NotStrings(string instance, string expected)
    {
        Assert.That(Validate(Range, instance), Is.EqualTo(expected));
    }

    [Test]
    public void AnAssert_SeesTheWholeSubtree()
    {
        string schema = "<xs:element name='list'><xs:complexType><xs:sequence><xs:element name='n' type='xs:int' maxOccurs='unbounded'/></xs:sequence><xs:assert test='sum(n) lt 10'/></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<list><n>2</n><n>3</n></list>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<list><n>6</n><n>7</n></list>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void AssertsOfABaseType_ApplyToTheDerivedType()
    {
        string schema = "<xs:complexType name='b'><xs:attribute name='x' type='xs:int'/><xs:assert test='@x gt 0'/></xs:complexType>"
            + "<xs:complexType name='d'><xs:complexContent><xs:extension base='b'><xs:attribute name='y' type='xs:int'/><xs:assert test='@y gt @x'/></xs:extension></xs:complexContent></xs:complexType>"
            + "<xs:element name='e' type='d'/>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<e x='1' y='2'/>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<e x='-1' y='2'/>"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, "<e x='3' y='2'/>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void OnSimpleContent_ValueIsTheTypedValue()
    {
        string schema = "<xs:element name='e'><xs:complexType><xs:simpleContent><xs:extension base='xs:int'><xs:assert test='$value mod 2 = 0'/></xs:extension></xs:simpleContent></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<e>4</e>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<e>5</e>"), Is.EqualTo("Invalid"));
        });
    }

    private const string Even = "<xs:simpleType name='even'><xs:restriction base='xs:integer'><xs:assertion test='$value mod 2 = 0'/></xs:restriction></xs:simpleType><xs:element name='e' type='even'/>";

    [TestCase("<e>8</e>", "Valid")]
    [TestCase("<e>7</e>", "Invalid")]
    public void AnAssertionFacet_ConstrainsTheTypedValue(string instance, string expected)
    {
        Assert.That(Validate(Even, instance), Is.EqualTo(expected));
    }

    [Test]
    public void AnAssertionFacetOnAList_SeesTheItems()
    {
        string schema = "<xs:simpleType name='l'><xs:restriction><xs:simpleType><xs:list itemType='xs:int'/></xs:simpleType><xs:assertion test='count($value) eq 2'/></xs:restriction></xs:simpleType><xs:element name='e' type='l'/>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<e>1 2</e>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<e>1 2 3</e>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void ATestThatIsNotXPath_IsInvalid()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:assert test='@@'/></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnAssertWithoutATest_IsInvalid()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:assert/></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AListOfAnyAtomicType_IsInvalid()
    {
        Assert.That(Check("<xs:simpleType name='t'><xs:list itemType='xs:anyAtomicType'/></xs:simpleType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AssertionsAreNotXsd10()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:assert test='true()'/></xs:complexType>", XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
