using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:include</c> and <c>xs:redefine</c> of a document that does not exist, as against one the resolver will not open (XSD 1.1 Part 1 §4.2.1, §4.2.2).</summary>
[TestFixture]
public class UnreadableIncludeTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t'>";

    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "xmlzoat-" + Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private SchemaCheckResult Check(string body, string version = "Xsd11", IResourceResolver? resolver = null)
    {
        string main = Path.Combine(_directory, "main.xsd");
        File.WriteAllText(main, Open + body + "</xs:schema>");
        return SchemaChecker.Check(new List<string> { main }, (XsdVersion)System.Enum.Parse(typeof(XsdVersion), version), resolver ?? new FileSystemResourceResolver(_directory));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnIncludeOfAMissingDocument_AddsNothingAndLeavesTheRestOfTheSchemaValid(string version)
    {
        // Arrange and Act
        SchemaCheckResult result = Check("<xs:include schemaLocation='missing.xsd'/><xs:element name='e' type='xs:string'/>", version);

        // Assert
        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AReferenceToANameTheMissingDocumentMightDeclare_IsNotSupported()
    {
        SchemaCheckResult result = Check("<xs:include schemaLocation='missing.xsd'/><xs:element name='e' type='t:fromElsewhere'/>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void AnIncludeTheResolverWillNotOpen_IsNotSupported()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "allowed"));

        SchemaCheckResult result = Check("<xs:include schemaLocation='missing.xsd'/>", resolver: new FileSystemResourceResolver(Path.Combine(_directory, "allowed")));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void AResolverThatCannotTellMissingFromBlocked_LeavesAnIncludeNotSupported()
    {
        SchemaCheckResult result = Check("<xs:include schemaLocation='missing.xsd'/>", resolver: new OpaqueResolver());

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void ARedefineOfAMissingDocumentWithOnlyAnAnnotation_IsValid()
    {
        SchemaCheckResult result = Check("<xs:redefine schemaLocation='missing.xsd'><xs:annotation/></xs:redefine>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [TestCase("<xs:notation name='n' public='p'/>")]
    [TestCase("<xs:group name='g'><xs:all maxOccurs='2'><xs:element name='a'/></xs:all></xs:group>")]
    [TestCase("<xs:element name='x'/>")]
    public void ARedefineOfAMissingDocumentWhoseContentIsWrongInItself_IsInvalid(string content)
    {
        SchemaCheckResult result = Check("<xs:redefine schemaLocation='missing.xsd'>" + content + "</xs:redefine>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ARedefineOfAMissingDocumentWithAWellFormedRedefinition_IsStillNotSupported()
    {
        SchemaCheckResult result = Check("<xs:redefine schemaLocation='missing.xsd'><xs:simpleType name='s'><xs:restriction base='t:s'/></xs:simpleType></xs:redefine>");

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void TheFileSystemResolver_ReportsMissingOnlyInsideItsDirectories()
    {
        var resolver = new FileSystemResourceResolver(_directory);
        string inside = new System.Uri(Path.Combine(_directory, "nothing.xsd")).AbsoluteUri;
        string outside = new System.Uri(Path.Combine(Path.GetTempPath(), "xmlzoat-outside", "nothing.xsd")).AbsoluteUri;

        Assert.Multiple(() =>
        {
            Assert.That(resolver.IsMissing(new ResourceRequest(inside)), Is.True);
            Assert.That(resolver.IsMissing(new ResourceRequest(outside)), Is.False);
            Assert.That(resolver.IsMissing(new ResourceRequest("http://example.invalid/a.xsd")), Is.False);
        });
    }

    private sealed class OpaqueResolver : IResourceResolver
    {
        public Stream? Open(ResourceRequest request) => null;
    }
}
