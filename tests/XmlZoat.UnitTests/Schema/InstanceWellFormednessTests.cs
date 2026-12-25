using System;
using System.IO;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An instance document that is not well-formed XML is not valid, whatever the schema says (sun Wildcard psContents00201m1, psContents00301m2, psContents00302m2).</summary>
[TestFixture]
public class InstanceWellFormednessTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "xmlzoat-wf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    private string Validate(string instance, string version)
    {
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='doc' type='xs:anyType'/></xs:schema>"), xsd);
        Assert.That(check.Schema, Is.Not.Null);
        string path = Path.Combine(_directory, "i.xml");
        File.WriteAllText(path, instance);
        return InstanceValidator.ValidateFile(check.Schema!, path, xsd).Outcome.ToString();
    }

    [TestCase("<doc><a></doc>", "Xsd10")]
    [TestCase("<doc><a></doc>", "Xsd11")]
    [TestCase("<doc><-bad/></doc>", "Xsd10")]
    [TestCase("<doc a='1' a='2'/>", "Xsd11")]
    public void ANotWellFormedInstance_IsInvalid(string instance, string version)
    {
        Assert.That(Validate(instance, version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AWellFormedInstance_IsStillValidated(string version)
    {
        Assert.That(Validate("<doc><a/></doc>", version), Is.EqualTo("Valid"));
    }
}
