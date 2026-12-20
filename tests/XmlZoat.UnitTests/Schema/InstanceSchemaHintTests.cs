using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Schema location hints on an instance: <c>xsi:schemaLocation</c> and <c>xsi:noNamespaceSchemaLocation</c> (XSD 1.1 Part 1 §4.3.2).</summary>
[TestFixture]
public class InstanceSchemaHintTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "xmlzoat-hints-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string content)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private string Validate(string instancePath, params string[] schemaPaths)
    {
        SchemaCheckResult check = SchemaChecker.CheckForInstance(schemaPaths, instancePath, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory));
        if (check.Outcome == SchemaCheckOutcome.Invalid)
        {
            return "SchemaInvalid";
        }

        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors.Concat(check.Unsupported)));
        return InstanceValidator.ValidateFile(check.Schema!, instancePath, XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Xsi = "xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'";
    private const string Schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:a' xmlns='urn:a' elementFormDefault='qualified'><xs:element name='doc' type='xs:int'/></xs:schema>";

    [Test]
    public void Collect_ReadsBothHintsAndResolvesThemAgainstTheInstance()
    {
        var doc = XDocument.Parse("<a " + Xsi + " xsi:schemaLocation='urn:a a.xsd urn:b sub/b.xsd'><c " + Xsi + " xsi:noNamespaceSchemaLocation='n.xsd'/></a>");

        IReadOnlyList<string> hints = InstanceSchemaHints.Collect(doc, "file:///C:/data/instance.xml", out _);

        Assert.That(hints, Is.EqualTo(new[] { "file:///C:/data/a.xsd", "file:///C:/data/sub/b.xsd", "file:///C:/data/n.xsd" }));
    }

    [Test]
    public void Collect_ReportsANamespaceThatTwoHintsGiveDifferentDocuments()
    {
        var doc = XDocument.Parse("<a " + Xsi + " xsi:schemaLocation='urn:a one.xsd urn:b other.xsd'><c " + Xsi + " xsi:schemaLocation='urn:a two.xsd'/></a>");

        IReadOnlyList<string> hints = InstanceSchemaHints.Collect(doc, "file:///C:/d/i.xml", out string? conflict);

        Assert.Multiple(() =>
        {
            Assert.That(hints, Has.Count.EqualTo(3));
            Assert.That(conflict, Is.EqualTo("urn:a"));
        });
    }

    [TestCase(true, "Invalid")]
    [TestCase(false, "Valid")]
    public void TwoDifferentHintsForOneNamespace_AreInvalidOnlyInXsd10(bool xsd10, string expected)
    {
        XsdVersion version = xsd10 ? XsdVersion.Xsd10 : XsdVersion.Xsd11;
        Write("a1.xsd", Schema);
        Write("a2.xsd", Schema.Replace("name='doc'", "name='other'"));
        string instance = Write("two.xml", "<doc " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a a1.xsd urn:a a2.xsd'>5</doc>");
        SchemaCheckResult check = SchemaChecker.CheckForInstance(Array.Empty<string>(), instance, version, new FileSystemResourceResolver(_directory));
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors.Concat(check.Unsupported)));

        Assert.That(InstanceValidator.ValidateFile(check.Schema!, instance, version).Outcome.ToString(), Is.EqualTo(expected));
    }
    [Test]
    public void SchemaLocationHint_SuppliesTheOnlySchema()
    {
        Write("a.xsd", Schema);
        string valid = Write("valid.xml", "<doc " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a a.xsd'>5</doc>");
        string invalid = Write("invalid.xml", "<doc " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a a.xsd'>five</doc>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(valid), Is.EqualTo("Valid"));
            Assert.That(Validate(invalid), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void ElementWithNoDeclaration_IsInvalidOnceTheHintsAreFollowed()
    {
        Write("a.xsd", Schema);
        string instance = Write("other.xml", "<other " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a a.xsd'/>");

        Assert.That(Validate(instance), Is.EqualTo("Invalid"));
    }

    [Test]
    public void HintToAMissingDocument_LeavesTheOutcomeUndecided()
    {
        string instance = Write("m.xml", "<doc " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a missing.xsd'>5</doc>");

        SchemaCheckResult check = SchemaChecker.CheckForInstance(Array.Empty<string>(), instance, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory));

        Assert.That(check.Outcome, Is.Not.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void HintToADocumentThatIsNotWellFormed_MakesTheInstanceInvalid()
    {
        Write("bad.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>");
        string instance = Write("b.xml", "<doc " + Xsi + " xsi:noNamespaceSchemaLocation='bad.xsd'/>");

        SchemaCheckResult check = SchemaChecker.CheckForInstance(Array.Empty<string>(), instance, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory));

        Assert.That(check.Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void NoSchemaAndNoHints_AssessesTheInstanceAgainstTheBuiltInTypesOnly()
    {
        string plain = Write("p.xml", "<doc/>");
        string typed = Write("t.xml", "<doc " + Xsi + " xmlns:xs='http://www.w3.org/2001/XMLSchema' xsi:type='xs:int'>5</doc>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(plain), Is.EqualTo("Invalid"));
            Assert.That(Validate(typed), Is.EqualTo("Valid"));
        });
    }

    [Test]
    public void HintThatNamesTheDocumentAlreadyGiven_IsAlsoFollowed()
    {
        string schema = Write("a.xsd", Schema);
        string instance = Write("same.xml", "<other " + Xsi + " xmlns='urn:a' xsi:schemaLocation='urn:a a.xsd'/>");

        Assert.That(Validate(instance, schema), Is.EqualTo("Invalid"));
    }
}
