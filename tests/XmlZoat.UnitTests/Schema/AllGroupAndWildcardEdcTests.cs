using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The occurrence limits of an xs:all group in XSD 1.1, and the dynamic EDC constraint on wildcard-matched elements (msData mgC013, mgP039, mgO001; saxon wild061 to wild076).</summary>
[TestFixture]
public class AllGroupAndWildcardEdcTests
{
    private static SchemaCheckResult Check(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    private static bool AllCompiles(string occurs, string version) =>
        Check("<xs:complexType name='t'><xs:all " + occurs + "><xs:element name='a'/></xs:all></xs:complexType>", version).Schema is not null;

    [TestCase("Xsd10", "maxOccurs='2'")]
    [TestCase("Xsd11", "maxOccurs='2'")]
    [TestCase("Xsd10", "minOccurs='2' maxOccurs='2'")]
    [TestCase("Xsd11", "minOccurs='2'")]
    [TestCase("Xsd11", "minOccurs='1' maxOccurs='unbounded'")]
    [TestCase("Xsd10", "minOccurs='0' maxOccurs='0'")]
    public void AnAllGroupOccurringMoreOftenThanOnce_IsAnError(string version, string occurs)
    {
        Assert.That(AllCompiles(occurs, version), Is.False);
    }

    [TestCase("Xsd10", "")]
    [TestCase("Xsd11", "")]
    [TestCase("Xsd10", "minOccurs='0'")]
    [TestCase("Xsd11", "minOccurs='0' maxOccurs='1'")]
    [TestCase("Xsd11", "minOccurs='0' maxOccurs='0'")]
    public void AnAllGroupOccurringOnceOrNotAtAll_Compiles(string version, string occurs)
    {
        Assert.That(AllCompiles(occurs, version), Is.True);
    }

    private const string Xsi = " xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    private static string Validate(string localType, string globalType, string instance, string version)
    {
        string body = "<xs:complexType name='zing'><xs:sequence><xs:element name='e' type='" + localType + "'/><xs:element name='f' type='xs:string'/>"
            + "<xs:any namespace='##local' processContents='lax'/></xs:sequence></xs:complexType>"
            + "<xs:element name='doc' type='zing'/><xs:element name='e' type='" + globalType + "'/>";
        SchemaCheckResult check = Check(body, version);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome.ToString();
    }

    [TestCase("xs:date", "xs:time", "<doc" + Xsi + "><e>2008-11-03</e><f/><e>12:20:02</e></doc>", "Xsd11", "Invalid")]
    [TestCase("xs:date", "xs:time", "<doc" + Xsi + "><e>2008-11-03</e><f/><e>12:20:02</e></doc>", "Xsd10", "Valid")]
    [TestCase("xs:date", "xs:date", "<doc" + Xsi + "><e>2008-11-03</e><f/><e>2008-11-04</e></doc>", "Xsd11", "Valid")]
    [TestCase("xs:integer", "xs:positiveInteger", "<doc" + Xsi + "><e>-12</e><f/><e>12</e></doc>", "Xsd11", "Valid")]
    [TestCase("xs:integer", "xs:decimal", "<doc" + Xsi + "><e>-12</e><f/><e>9.5</e></doc>", "Xsd11", "Invalid")]
    [TestCase("xs:integer", "xs:decimal", "<doc" + Xsi + "><e>-12</e><f/><e xsi:type='xs:int'>93</e></doc>", "Xsd11", "Valid")]
    public void AWildcardElementWithTheNameOfADeclaredOne_NeedsASubstitutableType(string localType, string globalType, string instance, string version, string expected)
    {
        Assert.That(Validate(localType, globalType, instance, version), Is.EqualTo(expected));
    }

    [Test]
    public void ALaxWildcardElementWithAnXsiTypeAndNoDeclaration_IsCheckedToo()
    {
        const string instance = "<doc" + Xsi + "><e>2008-11-03</e><f/><f xsi:type='xs:time'>12:20:02</f></doc>";

        Assert.That(Validate("xs:date", "xs:date", instance, "Xsd11"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AWildcardElementWithANewName_IsNotChecked()
    {
        const string instance = "<doc" + Xsi + "><e>2008-11-03</e><f/><g>anything</g></doc>";

        Assert.That(Validate("xs:date", "xs:date", instance, "Xsd11"), Is.EqualTo("Valid"));
    }

    private static bool CompilesWithAlternatives(string localElement, string globalElement, string wildcardAttributes)
    {
        string body = "<xs:complexType name='zing'><xs:sequence>" + localElement + "<xs:any " + wildcardAttributes + "/></xs:sequence></xs:complexType>"
            + "<xs:element name='root' type='zing'/>" + globalElement;

        return Check(body, "Xsd11").Schema is not null;
    }

    [TestCase("<xs:element name='a'/>", "<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "namespace='##local' processContents='strict'", false)]
    [TestCase("<xs:element name='a'/>", "<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "namespace='##local' processContents='lax'", false)]
    [TestCase("<xs:element name='a'/>", "<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "namespace='##local' processContents='skip'", true)]
    [TestCase("<xs:element name='a'/>", "<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "namespace='urn:other' processContents='strict'", true)]
    [TestCase("<xs:element name='a'><xs:alternative test='0 = 1' type='xs:integer'/><xs:alternative type='xs:date'/></xs:element>", "<xs:element name='a' type='xs:date'/>", "namespace='##local'", false)]
    [TestCase("<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "<xs:element name='a'><xs:alternative type='xs:integer'/></xs:element>", "namespace='##local'", true)]
    [TestCase("<xs:element name='a'/>", "<xs:element name='a'/>", "namespace='##local'", true)]
    public void AWildcardThatCouldMatchAGlobalElement_NeedsTheSameTypeTable(string local, string global, string wildcard, bool expected)
    {
        Assert.That(CompilesWithAlternatives(local, global, wildcard), Is.EqualTo(expected));
    }

    [Test]
    public void TheDeclaredTypeMayComeFromABaseTypeOfARestriction()
    {
        const string body =
            "<xs:complexType name='zing'><xs:sequence><xs:element name='e' minOccurs='0'><xs:simpleType><xs:union memberTypes='xs:date xs:time'/></xs:simpleType></xs:element>"
            + "<xs:element name='f' type='xs:integer'/><xs:any namespace='##local' processContents='lax'/></xs:sequence></xs:complexType>"
            + "<xs:complexType name='zang'><xs:complexContent><xs:restriction base='zing'><xs:sequence><xs:element name='f' type='xs:integer'/><xs:any namespace='##local' processContents='lax'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>"
            + "<xs:element name='doc' type='zang'/><xs:element name='e' type='xs:duration'/>";
        SchemaCheckResult check = Check(body, "Xsd11");
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));

        Assert.Multiple(() =>
        {
            Assert.That(InstanceValidator.Validate(check.Schema!, XDocument.Parse("<doc><f>42</f><e>PT12H</e></doc>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Invalid"));
            Assert.That(InstanceValidator.Validate(check.Schema!, XDocument.Parse("<doc><f>42</f><g>PT12H</g></doc>"), XsdVersion.Xsd11).Outcome.ToString(), Is.EqualTo("Valid"));
        });
    }
}
