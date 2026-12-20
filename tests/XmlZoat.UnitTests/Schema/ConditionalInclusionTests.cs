using System.Linq;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Conditional inclusion with the <c>vc:</c> attributes (XSD 1.1 Part 1 §4.2.2).</summary>
[TestFixture]
public class ConditionalInclusionTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:vc='http://www.w3.org/2007/XMLSchema-versioning'>";

    private static SchemaCheckResult Check(string body, bool xsd10) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), xsd10 ? XsdVersion.Xsd10 : XsdVersion.Xsd11);

    /// <summary>Two declarations of one name, each kept under a condition; the schema is valid only when exactly one of them stays.</summary>
    private static string Twins(string first, string second) =>
        "<xs:element name='a' type='xs:string' " + first + "/><xs:element name='a' type='xs:string' " + second + "/>";

    [TestCase(true)]
    [TestCase(false)]
    public void WithoutAConditionTheTwinsAreDuplicates(bool xsd10)
    {
        Assert.That(Check(Twins(string.Empty, string.Empty), xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [TestCase("vc:minVersion='1.1'", "vc:maxVersion='1.1'", true)]
    [TestCase("vc:minVersion='1.1'", "vc:maxVersion='1.1'", false)]
    [TestCase("vc:minVersion='1.0'", "vc:maxVersion='1.0'", true)]
    [TestCase("vc:minVersion='1.0'", "vc:maxVersion='1.0'", false)]
    public void MinVersionIsInclusiveAndMaxVersionIsExclusive_SoRangesLeaveNoGap(string first, string second, bool xsd10)
    {
        SchemaCheckResult result = Check(Twins(first, second), xsd10);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BothBoundsKeepTheElementOnlyInsideTheRange(bool xsd10)
    {
        // Kept by both versions: 1.0 <= V < 1.2. Twinned with a copy that is always kept, so a surviving element would be a duplicate.
        string kept = Twins("vc:minVersion='1.0' vc:maxVersion='1.2'", string.Empty);
        string dropped = Twins("vc:minVersion='1.2' vc:maxVersion='9'", string.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(Check(kept, xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
            Assert.That(Check(dropped, xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TypeAvailableAndTypeUnavailable_SplitOnATypeOnlyXsd11Knows(bool xsd10)
    {
        SchemaCheckResult result = Check(Twins("vc:typeAvailable='xs:error'", "vc:typeUnavailable='xs:error'"), xsd10);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void TypeAvailable_NeedsEveryTypeToBeKnown()
    {
        string schema = Twins("vc:typeAvailable='xs:int xs:bananaSkin'", string.Empty);

        Assert.That(Check(schema, xsd10: false).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void TypeUnavailable_NeedsOnlyOneTypeToBeUnknown()
    {
        string schema = Twins("vc:typeUnavailable='xs:int xs:bananaSkin'", string.Empty);

        Assert.That(Check(schema, xsd10: false).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FacetAvailableAndFacetUnavailable_SplitOnAFacetOnlyXsd11Knows(bool xsd10)
    {
        SchemaCheckResult result = Check(Twins("vc:facetAvailable='xs:assertion'", "vc:facetUnavailable='xs:assertion'"), xsd10);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void AnEmptyAvailableListNeverIgnoresAndAnEmptyUnavailableListAlwaysDoes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Check(Twins("vc:typeAvailable=''", string.Empty), xsd10: false).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
            Assert.That(Check(Twins("vc:typeUnavailable=''", string.Empty), xsd10: false).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ARootWhoseConditionFails_LosesItsChildren(bool xsd10)
    {
        var doc = XDocument.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:vc='http://www.w3.org/2007/XMLSchema-versioning' vc:minVersion='9.0'><xs:bogus/></xs:schema>");

        Assert.That(SchemaChecker.Check(doc, xsd10 ? XsdVersion.Xsd10 : XsdVersion.Xsd11).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [TestCase("vc:minVersion='1.1.3'")]
    [TestCase("vc:maxVersion='10g'")]
    [TestCase("vc:typeAvailable='xs:int 23'")]
    [TestCase("vc:typeUnavailable='nope:int'")]
    public void AMalformedCondition_IsAnError(string condition)
    {
        Assert.That(Check("<xs:element name='a' type='xs:string' " + condition + "/>", xsd10: false).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AMalformedCondition_IsNotDetectedInXsd10()
    {
        Assert.That(Check("<xs:element name='a' type='xs:string' vc:minVersion='10g'/>", xsd10: true).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void TheCallersDocumentIsNotChanged()
    {
        var doc = XDocument.Parse(Header + Twins("vc:minVersion='1.1'", "vc:maxVersion='1.1'") + "</xs:schema>");
        int before = doc.Root!.Elements().Count();

        SchemaChecker.Check(doc, XsdVersion.Xsd11);

        Assert.That(doc.Root!.Elements().Count(), Is.EqualTo(before));
    }
}
