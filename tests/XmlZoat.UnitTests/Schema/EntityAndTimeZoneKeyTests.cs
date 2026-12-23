using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An ENTITY value must name an unparsed entity of the document (saxon id017 to id021), and a time with a zone is never equal to one without in a key (saxon zone206).</summary>
[TestFixture]
public class EntityAndTimeZoneKeyTests
{
    private static string Validate(string schemaBody, string instance, string version = "Xsd11")
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + schemaBody + "</xs:schema>";
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsd);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsd).Outcome.ToString();
    }

    private const string Declared = "<!DOCTYPE doc [<!NOTATION gif SYSTEM 'gif'><!ENTITY pic SYSTEM 'a.gif' NDATA gif><!ENTITY other SYSTEM \"b.gif\" NDATA gif><!ENTITY text 'plain'>]>";

    private const string AttributeSchema =
        "<xs:element name='doc'><xs:complexType><xs:attribute name='e' type='xs:ENTITY'/><xs:attribute name='l' type='xs:ENTITIES'/></xs:complexType></xs:element>";

    [TestCase("<doc e='pic'/>", "Valid")]
    [TestCase("<doc e='missing'/>", "Invalid")]
    [TestCase("<doc e='text'/>", "Invalid")]
    [TestCase("<doc l='pic other'/>", "Valid")]
    [TestCase("<doc l='pic missing'/>", "Invalid")]
    public void AnEntityValue_MustNameAnUnparsedEntityOfTheDocument(string element, string expected)
    {
        Assert.That(Validate(AttributeSchema, Declared + element), Is.EqualTo(expected));
    }

    [Test]
    public void AnEntityValue_IsInvalidInADocumentWithoutADocumentType()
    {
        Assert.That(Validate(AttributeSchema, "<doc e='pic'/>"), Is.EqualTo("Invalid"));
    }

    private const string DefaultSchema =
        "<xs:element name='doc'><xs:complexType><xs:attribute name='e' type='xs:ENTITY' default='pic'/></xs:complexType></xs:element>";

    [Test]
    public void ADefaultEntityValue_IsCheckedAgainstTheDocument()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate(DefaultSchema, Declared + "<doc/>"), Is.EqualTo("Valid"));
            Assert.That(Validate(DefaultSchema, "<doc/>"), Is.EqualTo("Invalid"));
        });
    }

    private const string TimeKeys =
        "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='target' type='xs:time'/><xs:element name='equiv' type='xs:time' maxOccurs='unbounded'/></xs:sequence></xs:complexType>"
        + "<xs:key name='t'><xs:selector xpath='target'/><xs:field xpath='.'/></xs:key>"
        + "<xs:keyref name='r' refer='t'><xs:selector xpath='equiv'/><xs:field xpath='.'/></xs:keyref></xs:element>";

    [TestCase("12:00:00Z", "12:00:00Z", "Valid")]
    [TestCase("12:00:00Z", "12:00:00", "Invalid")]
    [TestCase("12:00:00", "12:00:00Z", "Invalid")]
    [TestCase("12:00:00", "12:00:00", "Valid")]
    [TestCase("12:00:00+01:00", "11:00:00Z", "Valid")]
    [TestCase("00:00:00", "24:00:00", "Valid")]
    public void ATimeWithAZone_IsNeverEqualToOneWithout(string target, string equiv, string expected)
    {
        Assert.That(Validate(TimeKeys, "<doc><target>" + target + "</target><equiv>" + equiv + "</equiv></doc>"), Is.EqualTo(expected));
    }
}
