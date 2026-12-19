using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:override</c> (XSD 1.1 Part 1 §4.2.5).</summary>
[TestFixture]
public class SchemaOverrideTests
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

    private SchemaCheckResult Check(string main, XsdVersion version = XsdVersion.Xsd11)
    {
        string path = Path.Combine(_directory, "main.xsd");
        File.WriteAllText(path, main);
        return SchemaChecker.Check(new List<string> { path }, version, new FileSystemResourceResolver(_directory));
    }

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_directory, name), text);

    [Test]
    public void AnOverride_ReplacesTheNamedComponent()
    {
        Write("base.xsd", "<xs:schema " + Xs + "><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType><xs:element name='e' type='s'/></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:override schemaLocation='base.xsd'><xs:simpleType name='s'><xs:restriction base='xs:string'/></xs:simpleType></xs:override></xs:schema>";

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AReplacementThatMatchesNothing_IsIgnored_SoReferencesToItDangle()
    {
        Write("base.xsd", "<xs:schema " + Xs + "><xs:element name='e' type='xs:int'/></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:override schemaLocation='base.xsd'><xs:element name='e' type='t'/><xs:simpleType name='t'><xs:restriction base='xs:int'/></xs:simpleType></xs:override></xs:schema>";

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnOuterOverride_WinsOverAnInnerOne()
    {
        Write("inner.xsd", "<xs:schema " + Xs + "><xs:element name='e' type='xs:int'/></xs:schema>");
        Write("middle.xsd", "<xs:schema " + Xs + "><xs:override schemaLocation='inner.xsd'><xs:element name='e' type='xs:string'/></xs:override></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:override schemaLocation='middle.xsd'><xs:element name='e' type='xs:date'/></xs:override></xs:schema>";

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AnOverrideWithoutALocation_IsInvalid()
    {
        Assert.That(Check("<xs:schema " + Xs + "><xs:override/></xs:schema>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnOverride_IsNotPartOfXsd10()
    {
        Write("base.xsd", "<xs:schema " + Xs + "/>");

        Assert.That(Check("<xs:schema " + Xs + "><xs:override schemaLocation='base.xsd'/></xs:schema>", XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnElementWithAnUnknownType_IsInvalid()
    {
        Assert.That(Check("<xs:schema " + Xs + "><xs:element name='e' type='nope'/></xs:schema>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
