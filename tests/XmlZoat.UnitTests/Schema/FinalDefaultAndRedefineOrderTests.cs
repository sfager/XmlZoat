using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A finalDefault of extension reaches simple types in XSD 1.1 (saxon simple005), and a redefined group keeps the original's order in XSD 1.0 (msData schL5).</summary>
[TestFixture]
public class FinalDefaultAndRedefineOrderTests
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

    private static bool Compiles(string schemaAttributes, string body, string version)
    {
        string schema = "<xs:schema " + Xs + " " + schemaAttributes + ">" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    private const string ExtendsASimpleType =
        "<xs:simpleType name='d'><xs:restriction base='xs:date'/></xs:simpleType>"
        + "<xs:complexType name='c'><xs:simpleContent><xs:extension base='d'><xs:attribute name='a'/></xs:extension></xs:simpleContent></xs:complexType>";

    [TestCase("Xsd10", "finalDefault='extension'", true)]
    [TestCase("Xsd11", "finalDefault='extension'", false)]
    [TestCase("Xsd11", "finalDefault='restriction'", true)]
    [TestCase("Xsd11", "", true)]
    public void AFinalDefaultOfExtension_ReachesSimpleTypesOnlyInXsd11(string version, string attributes, bool expected)
    {
        Assert.That(Compiles(attributes, ExtendsASimpleType, version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnExplicitFinalOfExtension_BlocksTheExtensionInBothVersions(string version)
    {
        string body = "<xs:simpleType name='d' final='extension'><xs:restriction base='xs:date'/></xs:simpleType>"
            + "<xs:complexType name='c'><xs:simpleContent><xs:extension base='d'><xs:attribute name='a'/></xs:extension></xs:simpleContent></xs:complexType>";

        Assert.That(Compiles(string.Empty, body, version), Is.False);
    }

    private bool CompilesRedefinition(string redefinedModel, string version)
    {
        File.WriteAllText(Path.Combine(_directory, "original.xsd"),
            "<xs:schema " + Xs + "><xs:group name='g'><xs:all><xs:element name='a'/><xs:element name='b'/></xs:all></xs:group></xs:schema>");
        string main = Path.Combine(_directory, "main.xsd");
        File.WriteAllText(main, "<xs:schema " + Xs + "><xs:redefine schemaLocation='original.xsd'><xs:group name='g'>" + redefinedModel + "</xs:group></xs:redefine></xs:schema>");
        return SchemaChecker.Check(new List<string> { main }, (XsdVersion)Enum.Parse(typeof(XsdVersion), version), new FileSystemResourceResolver(_directory)).Outcome == SchemaCheckOutcome.Valid;
    }

    [TestCase("Xsd10", false)]
    [TestCase("Xsd11", true)]
    public void ARedefinedGroupWithItsParticlesReordered_IsOnlyValidInXsd11(string version, bool expected)
    {
        Assert.That(CompilesRedefinition("<xs:all><xs:element name='b'/><xs:element name='a'/></xs:all>", version), Is.EqualTo(expected));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ARedefinedGroupInTheSameOrder_IsValid(string version)
    {
        Assert.That(CompilesRedefinition("<xs:all><xs:element name='a'/><xs:element name='b'/></xs:all>", version), Is.True);
    }
}
