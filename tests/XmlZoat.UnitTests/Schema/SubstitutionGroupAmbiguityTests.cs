using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Element Declarations Consistent across a substitution group, and Unique Particle Attribution between elements in XSD 1.1 (saxon subsgroup901 to 903, sg-abstract-upa).</summary>
[TestFixture]
public class SubstitutionGroupAmbiguityTests
{
    private static bool Compiles(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    private const string Heads =
        "<xs:element name='head' abstract='true' type='xs:string'/>"
        + "<xs:element name='member' substitutionGroup='head' type='xs:string'/>";

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ALocalElementWithAMembersNameButAnotherType_IsInconsistent(string version)
    {
        string schema = Heads
            + "<xs:element name='r'><xs:complexType><xs:sequence><xs:element name='member' type='xs:date'/><xs:element ref='head' minOccurs='0'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Compiles(schema, version), Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ALocalElementWithAMembersNameAndType_IsConsistent_WhenTheModelIsUnambiguous(string version)
    {
        string schema = Heads
            + "<xs:element name='r'><xs:complexType><xs:sequence><xs:element name='member' type='xs:string'/><xs:element name='z'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Compiles(schema, version), Is.True);
    }

    [Test]
    public void Xsd11_AnElementInTwoHeadsOfAnAllGroup_IsAmbiguous()
    {
        string schema = "<xs:element name='h1' abstract='true' type='xs:string'/><xs:element name='h2' abstract='true' type='xs:string'/>"
            + "<xs:element name='m' substitutionGroup='h1 h2' type='xs:string'/>"
            + "<xs:element name='r'><xs:complexType><xs:all><xs:element ref='h1' minOccurs='0'/><xs:element ref='h2' minOccurs='0'/></xs:all></xs:complexType></xs:element>";

        Assert.That(Compiles(schema, "Xsd11"), Is.False);
    }

    [Test]
    public void Xsd11_AWildcardMayStillCompeteWithAnElement()
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:sequence><xs:element name='a' minOccurs='0'/><xs:any namespace='##any' processContents='skip'/></xs:sequence></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Compiles(schema, "Xsd11"), Is.True);
            Assert.That(Compiles(schema, "Xsd10"), Is.False);
        });
    }
}
