using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A redefined group or attribute group that does not refer to itself restricts its original (XSD 1.0 Part 1 §4.2.2 src-redefine.6.2.2 and 7.2.2).</summary>
[TestFixture]
public class RedefineRestrictionTests
{
    private const string Xs = "xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "xmlzoat-" + Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    private SchemaCheckResult Redefine(string original, string redefinition, XsdVersion version = XsdVersion.Xsd11)
    {
        File.WriteAllText(Path.Combine(_directory, "b.xsd"), "<xs:schema " + Xs + " targetNamespace='urn:t'>" + original + "</xs:schema>");
        string main = Path.Combine(_directory, "a.xsd");
        File.WriteAllText(main, "<xs:schema " + Xs + " xmlns:t='urn:t' targetNamespace='urn:t'><xs:redefine schemaLocation='b.xsd'>" + redefinition + "</xs:redefine></xs:schema>");
        return SchemaChecker.Check(new List<string> { main }, version, new FileSystemResourceResolver(_directory));
    }

    private static string Group(string body) => "<xs:group name='g'>" + body + "</xs:group>";

    private static string Attributes(string body) => "<xs:attributeGroup name='g'>" + body + "</xs:attributeGroup>";

    [Test]
    public void AGroup_ThatNarrowsTheOriginal_IsValid()
    {
        SchemaCheckResult result = Redefine(
            Group("<xs:sequence><xs:element name='a' minOccurs='0'/><xs:element name='b'/></xs:sequence>"),
            Group("<xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void AGroup_ThatAddsAnElement_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Group("<xs:sequence><xs:element name='a'/></xs:sequence>"),
            Group("<xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AGroup_ThatTurnsAChoiceIntoASequence_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Group("<xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>"),
            Group("<xs:sequence><xs:element name='a'/><xs:element name='b'/></xs:sequence>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AGroup_ThatPicksOneBranchOfAChoice_IsValid()
    {
        SchemaCheckResult result = Redefine(
            Group("<xs:choice><xs:element name='a'/><xs:element name='b'/></xs:choice>"),
            Group("<xs:choice><xs:element name='a'/></xs:choice>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void AnAttributeGroup_ThatTightensAUse_IsValid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a' type='xs:int'/>"),
            Attributes("<xs:attribute name='a' type='xs:short' use='required'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void AnAttributeGroup_ThatAddsAnAttribute_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a'/>"),
            Attributes("<xs:attribute name='a'/><xs:attribute name='b'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnAttributeGroup_ThatWidensAType_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a' type='xs:int'/>"),
            Attributes("<xs:attribute name='a' type='xs:string'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnAttributeGroup_ThatDropsARequiredAttribute_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a' use='required'/><xs:attribute name='b'/>"),
            Attributes("<xs:attribute name='b'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnAttributeGroup_ThatDropsAnOptionalAttribute_IsValid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a'/><xs:attribute name='b'/>"),
            Attributes("<xs:attribute name='b'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void AnAttributeGroup_ThatAddsAnAttributeTheOriginalWildcardAllows_IsValid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:anyAttribute namespace='##any'/>"),
            Attributes("<xs:attribute name='a'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void TheSameComponentRedefinedTwiceInOneRedefine_IsInvalid()
    {
        SchemaCheckResult result = Redefine(
            Attributes("<xs:attribute name='a'/>"),
            Attributes("<xs:attribute name='a'/>") + Attributes("<xs:attribute name='a'/>"));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
