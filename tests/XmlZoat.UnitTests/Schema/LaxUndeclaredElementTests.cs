using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A lax wildcard that matches an element with no declaration assesses it against xs:anyType, so descendants that have a declaration are assessed (XSD 1.0 and 1.1; suntest idc006.nogen).</summary>
[TestFixture]
public class LaxUndeclaredElementTests
{
    private const string Schema =
        "<xs:element name='root'><xs:complexType><xs:sequence><xs:any processContents='lax' maxOccurs='unbounded'/></xs:sequence></xs:complexType>"
        + "<xs:unique name='ids'><xs:selector xpath='.//n'/><xs:field xpath='@id'/></xs:unique></xs:element>"
        + "<xs:element name='n'><xs:complexType><xs:simpleContent><xs:extension base='xs:int'><xs:attribute name='id' type='xs:string'/></xs:extension></xs:simpleContent></xs:complexType></xs:element>";

    private static string Validate(string instance, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + Schema + "</xs:schema>";
        XsdVersion xsd = (XsdVersion)Enum.Parse(typeof(XsdVersion), version);
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), xsd);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), xsd).Outcome.ToString();
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ADeclaredDescendantOfAnUndeclaredElement_IsValidatedAgainstItsDeclaration(string version)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate("<root><x><y><n id='a'>5</n></y></x></root>", version), Is.EqualTo("Valid"));
            Assert.That(Validate("<root><x><y><n id='a'>five</n></y></x></root>", version), Is.EqualTo("Invalid"));
        });
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnIdentityConstraint_SeesDeclaredDescendantsOfAnUndeclaredElement(string version)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate("<root><x><n id='a'>1</n><n id='b'>2</n></x></root>", version), Is.EqualTo("Valid"));
            Assert.That(Validate("<root><x><n id='a'>1</n></x><z><n id='a'>2</n></z></root>", version), Is.EqualTo("Invalid"));
        });
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void UndeclaredDescendantsAreStillLeftAlone(string version)
    {
        Assert.That(Validate("<root><x><unknown a='1'>text<deeper/></unknown></x></root>", version), Is.EqualTo("Valid"));
    }
}
