using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Two wildcards that can accept the same name are ambiguous in a sequence or a choice in both versions (msData wildI009, wildI010, wildI013, wildI014).</summary>
[TestFixture]
public class WildcardOverlapTests
{
    private static bool Compiles(string group, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:element name='e'><xs:complexType>" + group + "</xs:complexType></xs:element></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [TestCase("Xsd10", "choice", "##other", "urn:a", false)]
    [TestCase("Xsd11", "choice", "##other", "urn:a", false)]
    [TestCase("Xsd11", "choice", "urn:a", "urn:a", false)]
    [TestCase("Xsd11", "choice", "urn:a", "urn:b", true)]
    [TestCase("Xsd11", "choice", "##any", "urn:a", false)]
    [TestCase("Xsd11", "sequence", "##local", "urn:a", true)]
    public void TwoWildcardsThatShareANamespace_AreAmbiguous(string version, string compositor, string first, string second, bool expected)
    {
        string group = "<xs:" + compositor + " maxOccurs='10'><xs:any namespace='" + first + "'/><xs:any namespace='" + second + "'/></xs:" + compositor + ">";

        Assert.That(Compiles(group, version), Is.EqualTo(expected));
    }

    [Test]
    public void Xsd11_AnOptionalWildcardBeforeAnOverlappingOne_IsAmbiguous()
    {
        const string group = "<xs:sequence><xs:any namespace='##other' maxOccurs='2'/><xs:any namespace='urn:a'/></xs:sequence>";

        Assert.That(Compiles(group, "Xsd11"), Is.False);
    }
}
