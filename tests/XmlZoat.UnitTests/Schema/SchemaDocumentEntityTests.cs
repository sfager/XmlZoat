using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Entities declared in the internal subset of a schema document expand; nothing external is read (wgData iri-001).</summary>
[TestFixture]
public class SchemaDocumentEntityTests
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

    private SchemaCheckResult Check(string mainText, string version)
    {
        string main = Path.Combine(_directory, "main.xsd");
        File.WriteAllText(main, mainText, new UTF8Encoding(false));
        return SchemaChecker.Check(new List<string> { main }, (XsdVersion)Enum.Parse(typeof(XsdVersion), version), new FileSystemResourceResolver(_directory));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEntityOfTheInternalSubset_ExpandsInThePattern(string version)
    {
        string text = "<!DOCTYPE xs:schema [<!ENTITY DIGIT '[0-9]'><!ENTITY TWO '&DIGIT;&DIGIT;'>]>"
            + "<xs:schema " + Xs + "><xs:simpleType name='t'><xs:restriction base='xs:string'><xs:pattern value='&TWO;'/></xs:restriction></xs:simpleType></xs:schema>";

        Assert.That(Check(text, version).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AnEntityOfTheInternalSubset_ExpandsInAnIncludedDocument()
    {
        File.WriteAllText(Path.Combine(_directory, "part.xsd"), "<!DOCTYPE xs:schema [<!ENTITY N 'part'>]><xs:schema " + Xs + "><xs:element name='&N;' type='xs:string'/></xs:schema>");
        string main = "<xs:schema " + Xs + "><xs:include schemaLocation='part.xsd'/><xs:element name='e'><xs:complexType><xs:sequence><xs:element ref='part'/></xs:sequence></xs:complexType></xs:element></xs:schema>";

        Assert.That(Check(main, "Xsd11").Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void AnEntityDeclaredOnlyInAnExternalSubset_IsNotRead()
    {
        File.WriteAllText(Path.Combine(_directory, "ext.dtd"), "<!ENTITY N 'x'>");
        string text = "<!DOCTYPE xs:schema SYSTEM 'ext.dtd'><xs:schema " + Xs + "><xs:element name='&N;' type='xs:string'/></xs:schema>";

        Assert.That(Check(text, "Xsd11").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void AnExpansionBeyondTheLimit_IsAnInvalidSchemaNotAHang()
    {
        var subset = new StringBuilder("<!ENTITY a0 'aaaaaaaaaa'>");
        for (int i = 1; i <= 8; i++)
        {
            string previous = "&a" + (i - 1) + ";";
            subset.Append("<!ENTITY a" + i + " '" + string.Concat(previous, previous, previous, previous, previous, previous, previous, previous, previous, previous) + "'>");
        }

        string text = "<!DOCTYPE xs:schema [" + subset + "]><xs:schema " + Xs + "><xs:element name='e' type='xs:string'><xs:annotation><xs:documentation>&a8;</xs:documentation></xs:annotation></xs:element></xs:schema>";

        Assert.That(Check(text, "Xsd11").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
