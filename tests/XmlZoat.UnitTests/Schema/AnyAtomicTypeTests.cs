using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>xs:anyAtomicType (XSD 1.1): it allows any text as an element's type, but no simple type may restrict it (saxon simple050, simple051; IBM d4_3_15v19, d4_3_15ii19).</summary>
[TestFixture]
public class AnyAtomicTypeTests
{
    private static SchemaCheckResult Compile(string body)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
    }

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult check = Compile(body);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    [TestCase("<e>anything at all 42 &amp; more</e>")]
    [TestCase("<e/>")]
    public void AnElementOfTypeAnyAtomicType_AllowsAnyText(string instance)
    {
        Assert.That(Validate("<xs:element name='e' type='xs:anyAtomicType'/>", instance), Is.EqualTo("Valid"));
    }

    [Test]
    public void ASimpleTypeThatRestrictsAnyAtomicType_IsAnError()
    {
        Assert.That(Compile("<xs:simpleType name='t'><xs:restriction base='xs:anyAtomicType'><xs:maxLength value='3'/></xs:restriction></xs:simpleType>").Schema, Is.Null);
    }

    private const string Extension =
        "<xs:element name='root' type='rootType'/><xs:complexType name='rootType'><xs:simpleContent><xs:extension base='xs:anyAtomicType'>"
        + "<xs:attribute name='attr' type='xs:string'/><xs:assert test='@attr'/></xs:extension></xs:simpleContent></xs:complexType>";

    [TestCase("<root attr='x'>text</root>", "Valid")]
    [TestCase("<root>text</root>", "Invalid")]
    public void ASimpleContentExtensionOfAnyAtomicType_RunsItsAssertions(string instance, string expected)
    {
        Assert.That(Validate(Extension, instance), Is.EqualTo(expected));
    }
}
