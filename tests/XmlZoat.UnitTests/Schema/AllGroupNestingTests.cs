using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Where an xs:all group may sit and what it may hold in XSD 1.1 (msData mgQ010 to mgQ013, mgA018 to mgA020; saxon all008 to all011, all243).</summary>
[TestFixture]
public class AllGroupNestingTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    private const string AllGroup = "<xs:group name='g'><xs:all><xs:element name='b'/></xs:all></xs:group>";
    private const string SequenceGroup = "<xs:group name='g'><xs:sequence><xs:element name='b'/></xs:sequence></xs:group>";

    private static string Type(string content) => "<xs:complexType name='t'>" + content + "</xs:complexType>";

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnAllGroupInsideASequence_IsAnError(string version)
    {
        Assert.That(Compiles(Type("<xs:sequence><xs:all><xs:element name='a'/></xs:all></xs:sequence>"), version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ASequenceOrChoiceInsideAnAllGroup_IsAnError(string version)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Compiles(Type("<xs:all><xs:sequence><xs:element name='a'/></xs:sequence></xs:all>"), version), Is.False);
            Assert.That(Compiles(Type("<xs:all><xs:choice><xs:element name='a'/></xs:choice></xs:all>"), version), Is.False);
        });
    }

    [Test]
    public void Xsd11_AReferenceToAnAllGroupInsideASequence_IsAnError()
    {
        Assert.That(Compiles(AllGroup + Type("<xs:sequence><xs:element name='a'/><xs:group ref='g'/></xs:sequence>"), "Xsd11"), Is.False);
    }

    [Test]
    public void Xsd11_AReferenceToASequenceGroupInsideAnAllGroup_IsAnError()
    {
        Assert.That(Compiles(SequenceGroup + Type("<xs:all><xs:element name='a'/><xs:group ref='g'/></xs:all>"), "Xsd11"), Is.False);
    }

    [TestCase("", true)]
    [TestCase("minOccurs='0'", false)]
    [TestCase("maxOccurs='3'", false)]
    public void Xsd11_AReferenceToAnAllGroupInsideAnAllGroup_NeedsOccurrenceOne(string occurs, bool expected)
    {
        Assert.That(Compiles(AllGroup + Type("<xs:all><xs:element name='a'/><xs:group ref='g' " + occurs + "/></xs:all>"), "Xsd11"), Is.EqualTo(expected));
    }

    [Test]
    public void Xsd11_AReferenceToAnAllGroupAsTheWholeContent_Compiles()
    {
        Assert.That(Compiles(AllGroup + Type("<xs:group ref='g'/>"), "Xsd11"), Is.True);
    }

    [TestCase("urn:a urn:b", "urn:b urn:c", false)]
    [TestCase("urn:a", "urn:b", true)]
    [TestCase("##any", "urn:b", false)]
    public void Xsd11_TwoWildcardsOfOneAllGroup_MayNotOverlap(string first, string second, bool expected)
    {
        string content = "<xs:all><xs:any namespace='" + first + "'/><xs:any namespace='" + second + "'/></xs:all>";

        Assert.That(Compiles(Type(content), "Xsd11"), Is.EqualTo(expected));
    }

    [Test]
    public void Xsd11_AWildcardMayOverlapAnElementOfAnAllGroup()
    {
        Assert.That(Compiles(Type("<xs:all><xs:element name='a'/><xs:any namespace='##any'/></xs:all>"), "Xsd11"), Is.True);
    }
}
