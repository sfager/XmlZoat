using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Restriction of a complex type that has open content (XSD 1.1 Part 1 §3.4.6.3 clause 2.4.2, §3.4.6.4 Content Type Restricts).</summary>
[TestFixture]
public class OpenContentRestrictionTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t'>";

    private static SchemaCheckResult Check(string body) =>
        SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);

    private static string OpenContent(string mode, string wildcard) =>
        "<xs:openContent mode='" + mode + "'><xs:any namespace='" + wildcard + "' processContents='lax'/></xs:openContent>";

    private const string Sequence = "<xs:sequence><xs:element name='a' maxOccurs='unbounded'/><xs:element name='b' minOccurs='0'/></xs:sequence>";

    private static string Pair(string baseOpen, string derivedOpen, string derivedContent = "<xs:sequence><xs:element name='a'/></xs:sequence>") =>
        "<xs:complexType name='B'>" + baseOpen + Sequence + "</xs:complexType>"
        + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'>" + derivedOpen + derivedContent + "</xs:restriction></xs:complexContent></xs:complexType>";

    [Test]
    public void DroppingTheOpenContent_IsValid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o"), string.Empty));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void KeepingTheSameOpenContent_IsValid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o"), OpenContent("suffix", "urn:o")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void OpenContentForFewerNamespaces_IsValid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o urn:p"), OpenContent("suffix", "urn:o")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void OpenContentForMoreNamespaces_IsInvalid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o"), OpenContent("suffix", "urn:o urn:p")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AddingOpenContentToATypeWithout_IsInvalid()
    {
        SchemaCheckResult result = Check(Pair(string.Empty, OpenContent("suffix", "urn:o")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void InterleavingWhereTheBaseOnlyAppends_IsInvalid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o"), OpenContent("interleave", "urn:o")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void InterleavingWhereTheBaseAppends_IsValidForEmptyContent()
    {
        SchemaCheckResult result = Check(
            "<xs:complexType name='B'>" + OpenContent("suffix", "urn:o") + "<xs:sequence><xs:element name='a' minOccurs='0'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'>" + OpenContent("interleave", "urn:o") + "<xs:sequence/></xs:restriction></xs:complexContent></xs:complexType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void ALaxerOpenWildcard_IsInvalid()
    {
        SchemaCheckResult result = Check(
            "<xs:complexType name='B'><xs:openContent><xs:any namespace='urn:o' processContents='strict'/></xs:openContent>" + Sequence + "</xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'><xs:openContent><xs:any namespace='urn:o' processContents='lax'/></xs:openContent><xs:sequence><xs:element name='a'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AStricterOpenWildcard_IsValid()
    {
        SchemaCheckResult result = Check(
            "<xs:complexType name='B'><xs:openContent><xs:any namespace='urn:o' processContents='skip'/></xs:openContent>" + Sequence + "</xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'><xs:openContent><xs:any namespace='urn:o' processContents='lax'/></xs:openContent><xs:sequence><xs:element name='a'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void ARestrictionThatAddsAnElementTheBaseDoesNotHave_IsInvalid()
    {
        SchemaCheckResult result = Check(Pair(OpenContent("suffix", "urn:o"), string.Empty, "<xs:sequence><xs:element name='a'/><xs:element name='z'/></xs:sequence>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ABaseWildcardParticle_CoversOpenContentAddedByTheRestriction()
    {
        SchemaCheckResult result = Check(
            "<xs:complexType name='B'><xs:sequence><xs:any namespace='urn:o' processContents='lax' minOccurs='0' maxOccurs='unbounded'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='R'><xs:complexContent><xs:restriction base='t:B'>" + OpenContent("interleave", "urn:o") + "<xs:sequence/></xs:restriction></xs:complexContent></xs:complexType>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }
}
