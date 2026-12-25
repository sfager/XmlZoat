using System;
using System.IO;
using System.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Schema location hints are advisory: with schema documents given, a hinted document that cannot combine with them is dropped and the others are still used (msData schA7).</summary>
[TestFixture]
public class ConflictingHintTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "xmlzoat-conflict-" + Guid.NewGuid().ToString("N"));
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

    private static string Schema(string ns, string type) =>
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='" + ns + "' xmlns='" + ns + "' elementFormDefault='qualified'><xs:element name='e' type='xs:" + type + "'/></xs:schema>";

    private const string Root = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:a' xmlns='urn:a'><xs:element name='root'><xs:complexType><xs:sequence><xs:any namespace='##any' maxOccurs='unbounded'/></xs:sequence></xs:complexType></xs:element></xs:schema>";

    private string Validate(string instance, params string[] schemaPaths)
    {
        string path = Write("i.xml", instance);
        SchemaCheckResult check = SchemaChecker.CheckForInstance(schemaPaths, path, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory));
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors.Concat(check.Unsupported)));
        return InstanceValidator.ValidateFile(check.Schema!, path, XsdVersion.Xsd11).Outcome.ToString();
    }

    [Test]
    public void AHintForANamespaceTheGivenSchemaDeclares_IsIgnored_WhileAnotherHintIsUsed()
    {
        // Arrange: urn:a is given (with its own root element); the hints name a second urn:a document that redeclares root, and a urn:b document.
        string given = Write("a.xsd", Root);
        Write("a2.xsd", Root);
        Write("b.xsd", Schema("urn:b", "int"));

        // Act
        string valid = Validate("<a:root xmlns:a='urn:a' xmlns:b='urn:b' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:schemaLocation='urn:a a2.xsd urn:b b.xsd'><b:e>12</b:e></a:root>", given);
        string invalid = Validate("<a:root xmlns:a='urn:a' xmlns:b='urn:b' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:schemaLocation='urn:a a2.xsd urn:b b.xsd'><b:e>twelve</b:e></a:root>", given);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(valid, Is.EqualTo("Valid"));
            Assert.That(invalid, Is.EqualTo("Invalid"));
        });
    }
}
