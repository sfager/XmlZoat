using System;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A model with huge occurrence bounds is followed by treating a bound the element cannot reach as unbounded (MS particlesZ035_a, particlesZ036_b1, particlesZ036_b2, particlesZ036_c).</summary>
[TestFixture]
public class LargeOccurrenceBoundTests
{
    // (seq(a{1..1e8}){1..1e8} | b)* is ambiguous: every a may continue the inner run or start a new one.
    private const string Ambiguous =
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='doc'><xs:complexType><xs:choice maxOccurs='unbounded'>"
        + "<xs:sequence maxOccurs='100000000'><xs:element name='a' maxOccurs='100000000'/></xs:sequence><xs:element name='b'/></xs:choice></xs:complexType></xs:element></xs:schema>";

    private static string Validate(string schema, string instance, string version)
    {
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsd);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsd).Outcome.ToString();
    }

    private static string Doc(string children) => "<doc>" + children + "</doc>";

    private static string Repeat(string element, int count)
    {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            text.Append(element);
        }

        return text.ToString();
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnAmbiguousModelWithHugeBounds_IsFollowedOverThousandsOfElements(string version)
    {
        Assert.That(Validate(Ambiguous, Doc(Repeat("<a/>", 3000) + "<b/>" + Repeat("<a/>", 2000)), version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnUnexpectedElement_IsStillInvalid(string version)
    {
        Assert.That(Validate(Ambiguous, Doc(Repeat("<a/>", 3000) + "<c/>"), version), Is.EqualTo("Invalid"));
    }

    private const string Counted =
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='doc'><xs:complexType><xs:sequence>"
        + "<xs:element name='a' minOccurs='2' maxOccurs='1000000'/><xs:element name='b' minOccurs='0' maxOccurs='3'/></xs:sequence></xs:complexType></xs:element></xs:schema>";

    [TestCase("<a/>", "Invalid")]
    [TestCase("<a/><a/>", "Valid")]
    [TestCase("<a/><a/><b/><b/><b/>", "Valid")]
    [TestCase("<a/><a/><b/><b/><b/><b/>", "Invalid")]
    public void BoundsThatAreReached_StillCount(string children, string expected)
    {
        Assert.That(Validate(Counted, Doc(children), "Xsd11"), Is.EqualTo(expected));
    }

    [Test]
    public void AMinimumLargerThanTheChildren_IsNeverMet()
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='a' minOccurs='500' maxOccurs='900'/></xs:sequence></xs:complexType></xs:element></xs:schema>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, Doc(Repeat("<a/>", 499)), "Xsd11"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, Doc(Repeat("<a/>", 500)), "Xsd11"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, Doc(Repeat("<a/>", 901)), "Xsd11"), Is.EqualTo("Invalid"));
        });
    }
}
