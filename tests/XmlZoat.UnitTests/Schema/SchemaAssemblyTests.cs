using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:include</c> and <c>xs:import</c> (XSD 1.1 Part 1 §4.2).</summary>
[TestFixture]
public class SchemaAssemblyTests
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

    private string Write(string name, string text)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private SchemaCheckResult Check(string main, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(new List<string> { main }, version, new FileSystemResourceResolver(_directory));

    [Test]
    public void Include_SameNamespace_SharesTypes()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType></xs:schema>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t'><xs:include schemaLocation='b.xsd'/><xs:element name='e' type='t:s'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Include_WithoutNamespace_TakesTheIncluderNamespace()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType><xs:element name='f' type='s'/></xs:schema>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t'><xs:include schemaLocation='b.xsd'/><xs:element name='e' type='t:s'/></xs:schema>");

        SchemaCheckResult result = Check(main);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
        Assert.That(result.Schema!.FindElement("urn:t", "f"), Is.Not.Null);
    }

    [Test]
    public void Include_OfADifferentNamespace_IsInvalid()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:other'/>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:include schemaLocation='b.xsd'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Include_Cycle_IsReadOnce()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:include schemaLocation='a.xsd'/><xs:element name='f'/></xs:schema>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:include schemaLocation='b.xsd'/><xs:element name='e'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Import_MakesTheNamespaceVisible()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:b'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType></xs:schema>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:b='urn:b' targetNamespace='urn:t'><xs:import namespace='urn:b' schemaLocation='b.xsd'/><xs:element name='e' type='b:s'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }

    [Test]
    public void Reference_WithoutAnImport_IsInvalid()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:b'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType></xs:schema>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:b='urn:b' targetNamespace='urn:t'><xs:simpleType name='u'><xs:restriction base='b:s'/></xs:simpleType></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Import_WithWrongNamespaceInTheDocument_IsInvalid()
    {
        Write("b.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:c'/>");
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:import namespace='urn:b' schemaLocation='b.xsd'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Import_OfTheOwnNamespace_IsInvalid()
    {
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:import namespace='urn:t'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Import_WithoutALocation_LeavesReferencesUndecided()
    {
        string main = Write("a.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:b='urn:b' targetNamespace='urn:t'><xs:import namespace='urn:b'/><xs:element name='e' type='b:s'/></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    [Test]
    public void ResolverBoundary_BlocksDocumentsOutsideTheAllowedDirectory()
    {
        string sub = Path.Combine(_directory, "sub");
        Directory.CreateDirectory(sub);
        Write("outside.xsd", "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:element name='f'/></xs:schema>");
        string main = Path.Combine(sub, "a.xsd");
        File.WriteAllText(main, "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:include schemaLocation='../outside.xsd'/></xs:schema>");

        SchemaCheckResult result = SchemaChecker.Check(new List<string> { main }, XsdVersion.Xsd11, new FileSystemResourceResolver(sub));

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }

    private const string Xs = "xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    [Test]
    public void Redefine_SimpleType_RestrictsTheOriginal()
    {
        Write("b.xsd", "<xs:schema " + Xs + " targetNamespace='urn:t'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType></xs:schema>");
        string main = Write("a.xsd", "<xs:schema " + Xs + " xmlns:t='urn:t' targetNamespace='urn:t'><xs:redefine schemaLocation='b.xsd'><xs:simpleType name='s'><xs:restriction base='t:s'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType></xs:redefine></xs:schema>");

        SchemaCheckResult result = Check(main);

        Assert.That(result.Outcome, Is.EqualTo(SchemaCheckOutcome.Valid), string.Join("; ", result.Errors));
    }

    [Test]
    public void Redefine_SimpleType_NotBasedOnItself_IsInvalid()
    {
        Write("b.xsd", "<xs:schema " + Xs + " targetNamespace='urn:t'><xs:simpleType name='s'><xs:restriction base='xs:int'/></xs:simpleType></xs:schema>");
        string main = Write("a.xsd", "<xs:schema " + Xs + " targetNamespace='urn:t'><xs:redefine schemaLocation='b.xsd'><xs:simpleType name='s'><xs:restriction base='xs:string'/></xs:simpleType></xs:redefine></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Redefine_OfAMissingComponent_IsInvalid()
    {
        Write("b.xsd", "<xs:schema " + Xs + " targetNamespace='urn:t'/>");
        string main = Write("a.xsd", "<xs:schema " + Xs + " xmlns:t='urn:t' targetNamespace='urn:t'><xs:redefine schemaLocation='b.xsd'><xs:simpleType name='s'><xs:restriction base='t:s'/></xs:simpleType></xs:redefine></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void Redefine_Group_WithOneSelfReference_IsValid()
    {
        Write("b.xsd", "<xs:schema " + Xs + " targetNamespace='urn:t'><xs:group name='g'><xs:sequence><xs:element name='a'/></xs:sequence></xs:group></xs:schema>");
        string main = Write("a.xsd", "<xs:schema " + Xs + " xmlns:t='urn:t' targetNamespace='urn:t'><xs:redefine schemaLocation='b.xsd'><xs:group name='g'><xs:sequence><xs:group ref='t:g'/><xs:element name='b'/></xs:sequence></xs:group></xs:redefine></xs:schema>");

        Assert.That(Check(main).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
    }
}
