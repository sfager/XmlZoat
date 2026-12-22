using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The context a type alternative's <c>test</c> sees: base URIs and an empty default collection (XSD 1.1 Part 1 §3.12.4).</summary>
[TestFixture]
public class AlternativeContextTests
{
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

    // The alternative picks xs:date when its test holds, and xs:error (always invalid) otherwise.
    private string Validate(string test)
    {
        string schemaPath = Path.Combine(_directory, "alt.xsd");
        File.WriteAllText(
            schemaPath,
            "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='when' type='xs:anySimpleType'>"
            + "<xs:alternative test=\"" + test + "\" type='xs:date'/><xs:alternative type='xs:error'/></xs:element></xs:schema>");
        string instancePath = Path.Combine(_directory, "inst.xml");
        File.WriteAllText(instancePath, "<when>2010-10-16</when>");
        SchemaCheckResult check = SchemaChecker.Check(new List<string> { schemaPath }, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory));
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.ValidateFile(check.Schema!, instancePath, XsdVersion.Xsd11).Outcome.ToString();
    }

    [TestCase("ends-with(base-uri(.), 'inst.xml')", "Valid")]
    [TestCase("ends-with(base-uri(.), 'other.xml')", "Invalid")]
    [TestCase("ends-with(static-base-uri(), 'alt.xsd')", "Valid")]
    [TestCase("ends-with(static-base-uri(), 'inst.xml')", "Invalid")]
    [TestCase("empty(collection())", "Valid")]
    [TestCase("empty(collection('urn:none'))", "Invalid")]
    public void TheTestSeesTheBaseUrisAndAnEmptyDefaultCollection(string test, string expected)
    {
        Assert.That(Validate(test), Is.EqualTo(expected));
    }
}
