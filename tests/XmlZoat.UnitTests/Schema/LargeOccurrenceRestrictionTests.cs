using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Restriction checks for models with occurrence bounds too large to explore one count at a time (XSD 1.1 Part 1 §3.4.6, §3.9.6).</summary>
[TestFixture]
public class LargeOccurrenceRestrictionTests
{
    private static SchemaCheckResult Check(string baseParticle, string derivedParticle)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:complexType name='b'><xs:sequence>" + baseParticle + "</xs:sequence></xs:complexType>"
            + "<xs:complexType name='r'><xs:complexContent><xs:restriction base='b'><xs:sequence>" + derivedParticle + "</xs:sequence></xs:restriction></xs:complexContent></xs:complexType>"
            + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
    }

    private static string E(string min, string max) => "<xs:element name='a' minOccurs='" + min + "' maxOccurs='" + max + "'/>";

    [TestCase("1", "unbounded", "1", "9999999")]
    [TestCase("1", "unbounded", "5000", "9999999")]
    [TestCase("1", "5000", "1", "4000")]
    [TestCase("1000", "5000", "2000", "4000")]
    [TestCase("0", "9999999", "0", "9999999")]
    public void ALargeRangeInsideTheBasesRange_IsARestriction(string baseMin, string baseMax, string min, string max)
    {
        // Arrange and Act
        SchemaCheckResult result = Check(E(baseMin, baseMax), E(min, max));

        // Assert
        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [TestCase("1", "4000", "1", "5000")]
    [TestCase("200", "5000", "100", "5000")]
    [TestCase("1", "9999998", "1", "9999999")]
    [TestCase("1", "5000", "1", "unbounded")]
    public void ALargeRangeThatReachesOutsideTheBasesRange_IsNotARestriction(string baseMin, string baseMax, string min, string max)
    {
        SchemaCheckResult result = Check(E(baseMin, baseMax), E(min, max));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ARepeatWithALargeBoundInsideAnother_IsStillNotCompared()
    {
        string nested = "<xs:sequence minOccurs='1' maxOccurs='1000'>" + E("1", "1000") + "</xs:sequence>";

        SchemaCheckResult result = Check(nested, nested);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }
}
