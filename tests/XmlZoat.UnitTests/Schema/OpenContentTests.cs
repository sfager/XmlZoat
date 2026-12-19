using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:openContent</c> and <c>xs:defaultOpenContent</c> (XSD 1.1 Part 1 §3.4).</summary>
[TestFixture]
public class OpenContentTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private static string Doc(string mode) =>
        "<xs:element name='doc'><xs:complexType><xs:openContent mode='" + mode + "'><xs:any namespace='urn:o' processContents='skip'/></xs:openContent>"
        + "<xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence></xs:complexType></xs:element>";

    [TestCase("<doc><a/><b/></doc>", "Valid")]
    [TestCase("<doc><o:x xmlns:o='urn:o'/><a/><o:y xmlns:o='urn:o'/><b/><o:z xmlns:o='urn:o'/></doc>", "Valid")]
    [TestCase("<doc><p:x xmlns:p='urn:p'/><a/><b/></doc>", "Invalid")]
    [TestCase("<doc><o:x xmlns:o='urn:o'/><a/></doc>", "Invalid")]
    public void Interleave_AllowsOpenElementsAnywhere(string instance, string expected)
    {
        Assert.That(Validate(Doc("interleave"), instance), Is.EqualTo(expected));
    }

    [TestCase("<doc><a/><b/><o:x xmlns:o='urn:o'/></doc>", "Valid")]
    [TestCase("<doc><a/><o:x xmlns:o='urn:o'/><b/></doc>", "Invalid")]
    [TestCase("<doc><a/><o:x xmlns:o='urn:o'/></doc>", "Invalid")]
    public void Suffix_AllowsOpenElementsOnlyAfterTheModel(string instance, string expected)
    {
        Assert.That(Validate(Doc("suffix"), instance), Is.EqualTo(expected));
    }

    [Test]
    public void ModeNone_RemovesOpenContent()
    {
        string schema = "<xs:element name='doc'><xs:complexType><xs:openContent mode='none'/><xs:sequence><xs:element name='a'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Validate(schema, "<doc><a/><o:x xmlns:o='urn:o'/></doc>"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void TheDefault_AppliesToTypesWithContent_AndToEmptyOnlyIfAsked()
    {
        const string Types = "<xs:element name='full'><xs:complexType><xs:sequence><xs:element name='a'/></xs:sequence></xs:complexType></xs:element><xs:element name='empty'><xs:complexType/></xs:element>";
        string Default(string applies) => "<xs:defaultOpenContent mode='interleave' appliesToEmpty='" + applies + "'><xs:any namespace='urn:o' processContents='skip'/></xs:defaultOpenContent>" + Types;
        SchemaCheckResult plain = Check(Default("false"));
        SchemaCheckResult empties = Check(Default("true"));

        Assert.Multiple(() =>
        {
            Assert.That(InstanceValidator.Validate(plain.Schema!, XDocument.Parse("<full><o:x xmlns:o='urn:o'/><a/></full>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Valid"));
            Assert.That(InstanceValidator.Validate(plain.Schema!, XDocument.Parse("<empty><o:x xmlns:o='urn:o'/></empty>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Invalid"));
            Assert.That(InstanceValidator.Validate(empties.Schema!, XDocument.Parse("<empty><o:x xmlns:o='urn:o'/></empty>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Valid"));
        });
    }

    [Test]
    public void AnExtension_CannotNarrowInterleaveToSuffix()
    {
        string schema = "<xs:complexType name='b'><xs:openContent mode='interleave'><xs:any namespace='urn:o'/></xs:openContent><xs:sequence><xs:element name='a'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='d'><xs:complexContent><xs:extension base='b'><xs:openContent mode='suffix'><xs:any namespace='urn:o'/></xs:openContent><xs:sequence><xs:element name='c'/></xs:sequence></xs:extension></xs:complexContent></xs:complexType>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnOpenContentWithoutAWildcard_IsInvalid()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:openContent/><xs:sequence/></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void OpenContent_IsNotXsd10()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:openContent><xs:any/></xs:openContent><xs:sequence/></xs:complexType>", XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
