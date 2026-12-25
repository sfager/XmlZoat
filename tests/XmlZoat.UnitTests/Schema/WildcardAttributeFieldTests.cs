using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An identity constraint field that selects an attribute a wildcard matched: with no type (skipped, or lax with no declaration) it is an error; with a declaration it has that type (msData idZ015).</summary>
[TestFixture]
public class WildcardAttributeFieldTests
{
    private static string Validate(string process, string instance, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:attribute name='bar' type='xs:int'/>"
            + "<xs:element name='foo'><xs:complexType><xs:anyAttribute namespace='##any' processContents='" + process + "'/></xs:complexType>"
            + "<xs:key name='aKey'><xs:selector xpath='.'/><xs:field xpath='@bar'/></xs:key></xs:element></xs:schema>";
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsd);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsd).Outcome.ToString();
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ASkippedAttribute_HasNoTypeForAKeyField(string version)
    {
        Assert.That(Validate("skip", "<foo bar='abc'/>", version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ALaxAttributeWithADeclaration_HasItsDeclaredType(string version)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate("lax", "<foo bar='12'/>", version), Is.EqualTo("Valid"));
            Assert.That(Validate("lax", "<foo bar='abc'/>", version), Is.EqualTo("Invalid"));
        });
    }
}
