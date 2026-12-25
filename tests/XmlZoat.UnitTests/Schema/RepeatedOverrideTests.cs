using System;
using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An xs:override of a document that is already loaded (XSD 1.1; saxon over022, over023).</summary>
[TestFixture]
public class RepeatedOverrideTests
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
    public void DeleteDirectory()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private SchemaCheckOutcome Check(string main)
    {
        string path = Path.Combine(_directory, "main.xsd");
        File.WriteAllText(path, main);
        return SchemaChecker.Check(new List<string> { path }, XsdVersion.Xsd11, new FileSystemResourceResolver(_directory)).Outcome;
    }

    [Test]
    public void OverridingTheSameDocumentTwice_IsInvalid()
    {
        File.WriteAllText(Path.Combine(_directory, "base.xsd"), "<xs:schema " + Xs + "><xs:element name='doc' type='xs:string'/></xs:schema>");
        string main = "<xs:schema " + Xs + ">"
            + "<xs:override schemaLocation='base.xsd'><xs:element name='doc' type='xs:date'/></xs:override>"
            + "<xs:override schemaLocation='base.xsd'><xs:element name='doc' type='xs:time'/></xs:override>"
            + "</xs:schema>";

        Assert.That(Check(main), Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void OverridingTheSameDocumentOnce_IsValid()
    {
        File.WriteAllText(Path.Combine(_directory, "base.xsd"), "<xs:schema " + Xs + "><xs:element name='doc' type='xs:string'/></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:override schemaLocation='base.xsd'><xs:element name='doc' type='xs:date'/></xs:override></xs:schema>";

        Assert.That(Check(main), Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void TwoDocumentsThatOverrideEachOtherWithNothingReplaced_AreValid()
    {
        File.WriteAllText(Path.Combine(_directory, "other.xsd"), "<xs:schema " + Xs + "><xs:override schemaLocation='main.xsd'/><xs:element name='doc'/></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:override schemaLocation='other.xsd'><xs:element name='doc' type='xs:date'/></xs:override></xs:schema>";

        Assert.That(Check(main), Is.EqualTo(SchemaCheckOutcome.Valid));
    }
}
