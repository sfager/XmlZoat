using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Complex content extension that involves an <c>xs:all</c> group (XSD 1.1 Part 1 §3.4.2.3.3 clause 4.2.3; XSD 1.0 Part 1 §3.8.6 All Group Limited).</summary>
[TestFixture]
public class ExtensionAllTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Extension(string baseType, string extension, string typeAttributes = "") =>
        baseType + "<xs:complexType name='e'" + typeAttributes + "><xs:complexContent><xs:extension base='b'>" + extension + "</xs:extension></xs:complexContent></xs:complexType><xs:element name='doc' type='e'/>";

    private static string All(string items, string attributes = "") => "<xs:all" + attributes + ">" + items + "</xs:all>";

    private static string Element(string name) => "<xs:element name='" + name + "' minOccurs='0'/>";

    private static string BaseAll(string items, string attributes = "") => "<xs:complexType name='b'>" + All(items, attributes) + "</xs:complexType>";

    [Test]
    public void AllExtendingAll_IsValid_AndAcceptsTheNamesOfBothInAnyOrder()
    {
        // Arrange
        string schema = Extension(BaseAll(Element("a") + Element("b")), All(Element("c")));

        // Act
        SchemaCheckResult result = Check(schema);
        string outcome = InstanceValidator.Validate(result.Schema!, XDocument.Parse("<doc><c/><a/></doc>"), XsdVersion.Xsd11).Outcome.ToString();

        // Assert
        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
        Assert.That(outcome, Is.EqualTo("Valid"));
    }

    [Test]
    public void AllExtendingAll_RejectsAnElementTwice()
    {
        string schema = Extension(BaseAll(Element("a")), All(Element("c")));
        SchemaCheckResult result = Check(schema);

        string outcome = InstanceValidator.Validate(result.Schema!, XDocument.Parse("<doc><a/><a/></doc>"), XsdVersion.Xsd11).Outcome.ToString();

        Assert.That(outcome, Is.EqualTo("Invalid"));
    }

    [Test]
    public void AllExtendingAll_WithTheSameName_IsInvalid()
    {
        string schema = Extension(BaseAll(Element("a")), All(Element("a")));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingAll_WithOverlappingWildcards_IsInvalid()
    {
        string schema = Extension(BaseAll("<xs:any namespace='urn:one' minOccurs='0'/>"), All("<xs:any namespace='##other' minOccurs='0'/>"));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingAll_WithDisjointWildcards_IsValid()
    {
        string schema = Extension(
            BaseAll("<xs:any namespace='urn:one' minOccurs='0'/>"),
            All("<xs:any namespace='urn:two' minOccurs='0'/>"));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AllExtendingAll_WithADifferentMinOccurs_IsInvalid()
    {
        string schema = Extension(BaseAll(Element("a")), All(Element("c"), " minOccurs='0'"));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingAll_BothOptional_IsValid()
    {
        string schema = Extension(BaseAll(Element("a"), " minOccurs='0'"), All(Element("c"), " minOccurs='0'"));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void SequenceExtendingAll_IsInvalid()
    {
        string schema = Extension(BaseAll(Element("a")), "<xs:sequence>" + Element("c") + "</xs:sequence>");

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingSequence_IsInvalid()
    {
        string schema = Extension("<xs:complexType name='b'><xs:sequence><xs:element name='a'/></xs:sequence></xs:complexType>", All(Element("c")));

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingAll_InXsd10_IsInvalid()
    {
        string schema = Extension(BaseAll(Element("a")), All(Element("c")));

        Assert.That(Check(schema, XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AllExtendingAnEmptyAllBase_IsValid()
    {
        string schema = Extension("<xs:complexType name='b'><xs:all/></xs:complexType>", All(Element("c")));

        Assert.That(Check(schema, XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AllExtendingAMixedTypeWithEmptyContent_IsInvalid()
    {
        string schema = Extension("<xs:complexType name='b' mixed='true'><xs:all/></xs:complexType>", All(Element("c")), " mixed='true'");

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ExtendingAnAllBaseWithNothing_KeepsTheBaseContent()
    {
        string schema = Extension(BaseAll(Element("a")), string.Empty);

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }
}
