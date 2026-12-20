using System.Linq;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>References to the <c>xml</c> and <c>xsi</c> attributes without importing a document that declares them (XSD 1.1 Part 1 §3.2).</summary>
[TestFixture]
public class BuiltInAttributeTests
{
    private const string Prefixes = "xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'";

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = SchemaChecker.Check(XDocument.Parse("<xs:schema " + Prefixes + ">" + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors.Concat(result.Unsupported)));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string XmlLang =
        "<xs:element name='doc'><xs:complexType><xs:attribute ref='xml:lang' use='required'/></xs:complexType></xs:element>";

    [TestCase("<doc xml:lang='en'/>", "Valid")]
    [TestCase("<doc/>", "Invalid")]
    public void XmlLang_RefResolvesWithoutAnImport(string instance, string expected)
    {
        Assert.That(Validate(XmlLang, instance), Is.EqualTo(expected));
    }

    private const string RequiredXsiType =
        "<xs:element name='doc' type='B'/><xs:complexType name='B'><xs:attribute ref='xsi:type' use='required'/></xs:complexType>";

    [TestCase("<doc xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:type='B'/>", "Valid")]
    [TestCase("<doc/>", "Invalid")]
    public void XsiType_RequiredUseNeedsTheAttribute(string instance, string expected)
    {
        Assert.That(Validate(RequiredXsiType, instance), Is.EqualTo(expected));
    }

    [Test]
    public void UnknownXmlAttribute_IsASchemaError()
    {
        SchemaCheckResult result = SchemaChecker.Check(
            XDocument.Parse("<xs:schema " + Prefixes + "><xs:attribute name='a'/><xs:complexType name='T'><xs:attribute ref='xml:nothing'/></xs:complexType></xs:schema>", LoadOptions.SetLineInfo),
            XsdVersion.Xsd11);

        Assert.That(result.Errors, Is.Not.Empty);
    }
}
