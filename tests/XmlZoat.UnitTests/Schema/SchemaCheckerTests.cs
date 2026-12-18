using System.Linq;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Schema validity of simple type definitions (XSD 1.1 Part 1 §3.16.6, Part 2 §4.3).</summary>
[TestFixture]
public class SchemaCheckerTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:string'><xs:maxLength value='5'/></xs:restriction></xs:simpleType>")]
    [TestCase("<xs:simpleType name='a'><xs:list itemType='xs:int'/></xs:simpleType>")]
    [TestCase("<xs:simpleType name='a'><xs:union memberTypes='xs:int xs:string'/></xs:simpleType>")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:int'><xs:minInclusive value='1'/><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:string'><xs:pattern value='[a-z]+'/></xs:restriction></xs:simpleType>")]
    [TestCase("<xs:element name='e' type='xs:string'/><xs:element name='f' type='t:missing'/>")]
    public void ValidSimpleTypes_AreValid(string body)
    {
        SchemaCheckResult result = Check(body);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:string'><xs:minLength value='5'/><xs:maxLength value='2'/></xs:restriction></xs:simpleType>", "minLength-less-than-equal-to-maxLength")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:string'><xs:totalDigits value='2'/></xs:restriction></xs:simpleType>", "cos-applicable-facets")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:int'><xs:minInclusive value='9'/><xs:maxInclusive value='1'/></xs:restriction></xs:simpleType>", "minInclusive-less-than-equal-to-maxInclusive")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:int'><xs:maxInclusive value='99999999999'/></xs:restriction></xs:simpleType>", "cos-valid-facet-value")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:decimal'><xs:totalDigits value='2'/><xs:fractionDigits value='3'/></xs:restriction></xs:simpleType>", "fractionDigits-totalDigits")]
    [TestCase("<xs:simpleType name='a'><xs:list itemType='t:a'/></xs:simpleType>", "st-props-correct.2")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:string'/></xs:simpleType><xs:simpleType name='a'><xs:restriction base='xs:int'/></xs:simpleType>", "sch-props-correct.2")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='t:absent'/></xs:simpleType>", "src-resolve")]
    [TestCase("<xs:simpleType name='l'><xs:list itemType='xs:int'/></xs:simpleType><xs:simpleType name='a'><xs:list itemType='t:l'/></xs:simpleType>", "cos-st-restricts.2.1")]
    [TestCase("<xs:simpleType name='a' final='restriction'><xs:restriction base='xs:int'/></xs:simpleType><xs:simpleType name='b'><xs:restriction base='t:a'/></xs:simpleType>", "st-props-correct.3")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:token'><xs:whiteSpace value='preserve'/></xs:restriction></xs:simpleType>", "whiteSpace-valid-restriction")]
    [TestCase("<xs:simpleType name='a'><xs:restriction base='xs:int'><xs:minInclusive value='1'/></xs:restriction></xs:simpleType><xs:simpleType name='b'><xs:restriction base='t:a'><xs:minInclusive value='0'/></xs:restriction></xs:simpleType>", "minInclusive-valid-restriction")]
    public void InvalidSimpleTypes_AreReportedWithTheConstraint(string body, string code)
    {
        SchemaCheckResult result = Check(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
            Assert.That(result.Errors.Any(e => e.StartsWith(code + ":", System.StringComparison.Ordinal)), Is.True, string.Join("; ", result.Errors));
        });
    }

    [Test]
    public void ComplexContentRestriction_IsNotSupportedYet_NotGuessed()
    {
        SchemaCheckResult result = Check("<xs:complexType name='c'><xs:complexContent><xs:restriction base='xs:anyType'/></xs:complexContent></xs:complexType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void AnErrorInASupportedComponent_WinsOverAnUnsupportedOne()
    {
        SchemaCheckResult result = Check("<xs:complexType name='c'><xs:complexContent><xs:restriction base='xs:anyType'/></xs:complexContent></xs:complexType><xs:simpleType name='a'><xs:restriction base='t:absent'/></xs:simpleType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ExplicitTimezone_IsXsd11Only()
    {
        const string Body = "<xs:simpleType name='a'><xs:restriction base='xs:dateTime'><xs:explicitTimezone value='required'/></xs:restriction></xs:simpleType>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(Body, XsdVersion.Xsd11).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
            Assert.That(Check(Body, XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void DerivedDurationTypes_ExistOnlyInXsd11()
    {
        const string Body = "<xs:simpleType name='a'><xs:restriction base='xs:dayTimeDuration'/></xs:simpleType>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(Body, XsdVersion.Xsd11).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
            Assert.That(Check(Body, XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void NotationType_NeedsAnEnumerationOfDeclaredNotations()
    {
        const string Declared = "<xs:notation name='n' public='p'/>";
        string Derive(string facet) => Declared + "<xs:simpleType name='a'><xs:restriction base='xs:NOTATION'>" + facet + "</xs:restriction></xs:simpleType>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(Derive("<xs:enumeration value='t:n'/>")).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
            Assert.That(Check(Derive("<xs:enumeration value='t:other'/>")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
            Assert.That(Check(Derive("<xs:pattern value='.*'/>")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void ImportedNamespaces_AreNotSupportedYet()
    {
        SchemaCheckResult result = Check("<xs:import namespace='urn:o'/><xs:simpleType name='a'><xs:restriction base='o:x' xmlns:o='urn:o'/></xs:simpleType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }
}
