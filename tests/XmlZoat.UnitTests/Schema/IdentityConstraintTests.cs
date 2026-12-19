using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:unique</c>, <c>xs:key</c> and <c>xs:keyref</c> (XSD 1.1 Part 1 §3.11).</summary>
[TestFixture]
public class IdentityConstraintTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string constraints, string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        string body = "<xs:element name='root'><xs:complexType><xs:sequence><xs:element name='item' maxOccurs='unbounded'><xs:complexType><xs:attribute name='id' type='xs:integer'/><xs:attribute name='ref' type='xs:integer'/></xs:complexType></xs:element></xs:sequence></xs:complexType>"
            + constraints + "</xs:element>";
        SchemaCheckResult result = Check(body, version);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), version).Outcome.ToString();
    }

    private const string Unique = "<xs:unique name='u'><xs:selector xpath='item'/><xs:field xpath='@id'/></xs:unique>";
    private const string Key = "<xs:key name='k'><xs:selector xpath='item'/><xs:field xpath='@id'/></xs:key>";

    [TestCase("<root><item id='1'/><item id='2'/></root>", "Valid")]
    [TestCase("<root><item id='1'/><item id='01'/></root>", "Invalid")]
    [TestCase("<root><item/><item/></root>", "Valid")]
    public void Unique_RejectsDuplicateValues_ByValueNotByText(string instance, string expected)
    {
        Assert.That(Validate(Unique, instance), Is.EqualTo(expected));
    }

    [TestCase("<root><item id='1'/><item id='2'/></root>", "Valid")]
    [TestCase("<root><item id='1'/><item/></root>", "Invalid")]
    public void Key_NeedsEveryFieldToHaveAValue(string instance, string expected)
    {
        Assert.That(Validate(Key, instance), Is.EqualTo(expected));
    }

    [TestCase("<root><item id='1'/><item id='2' ref='1'/></root>", "Valid")]
    [TestCase("<root><item id='1'/><item id='2' ref='3'/></root>", "Invalid")]
    public void KeyRef_NeedsAMatchingKey(string instance, string expected)
    {
        string constraints = Key + "<xs:keyref name='r' refer='k'><xs:selector xpath='item'/><xs:field xpath='@ref'/></xs:keyref>";

        Assert.That(Validate(constraints, instance), Is.EqualTo(expected));
    }

    [Test]
    public void ADefaultedAttribute_ContributesItsDefault()
    {
        string body = "<xs:element name='root'><xs:complexType><xs:sequence><xs:element name='item' maxOccurs='2'><xs:complexType><xs:attribute name='id' type='xs:string' default='d'/></xs:complexType></xs:element></xs:sequence></xs:complexType>"
            + "<xs:unique name='u'><xs:selector xpath='item'/><xs:field xpath='@id'/></xs:unique></xs:element>";
        SchemaCheckResult result = Check(body);

        Assert.That(InstanceValidator.Validate(result.Schema!, XDocument.Parse("<root><item/><item/></root>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AFieldSelectingTwoNodes_IsInvalid()
    {
        string constraints = "<xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='item/@id'/></xs:unique>";

        Assert.That(Validate(constraints, "<root><item id='1'/><item id='2'/></root>"), Is.EqualTo("Invalid"));
    }

    [TestCase("item/@id")]
    [TestCase("child::item/attribute::id")]
    [TestCase(".//item/@id")]
    [TestCase("item/@id | item/@ref")]
    public void TheXPathSubset_IsAccepted(string xpath)
    {
        Assert.That(Check("<xs:element name='root'><xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='" + xpath + "'/></xs:unique></xs:element>").Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [TestCase("item[1]")]
    [TestCase("item/@id/x")]
    [TestCase("..")]
    [TestCase("child::")]
    public void XPathOutsideTheSubset_IsInvalid(string xpath)
    {
        Assert.That(Check("<xs:element name='root'><xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='" + xpath + "'/></xs:unique></xs:element>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AKeyRef_ToAnUnknownKey_IsInvalid()
    {
        string body = "<xs:element name='root'><xs:keyref name='r' refer='nope'><xs:selector xpath='.'/><xs:field xpath='@a'/></xs:keyref></xs:element>";

        Assert.That(Check(body).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AKeyRef_WithADifferentNumberOfFields_IsInvalid()
    {
        string body = "<xs:element name='root'><xs:key name='k'><xs:selector xpath='.'/><xs:field xpath='@a'/></xs:key>"
            + "<xs:keyref name='r' refer='k'><xs:selector xpath='.'/><xs:field xpath='@a'/><xs:field xpath='@b'/></xs:keyref></xs:element>";

        Assert.That(Check(body).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void TwoConstraints_WithTheSameName_AreInvalid()
    {
        string body = "<xs:element name='root'>" + Unique + Unique + "</xs:element>";

        Assert.That(Check(body).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
