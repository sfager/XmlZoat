using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Wildcards, <c>xs:anyType</c> and attribute wildcards (XSD 1.1 Part 1 §3.10, §3.4.7).</summary>
[TestFixture]
public class WildcardTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t' elementFormDefault='qualified'>";

    private static string Validate(string body, string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        SchemaCheckResult result = SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), version).Outcome.ToString();
    }

    private static SchemaCheckOutcome Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version).Outcome;

    private static string Root(string any) =>
        "<xs:element name='r'><xs:complexType><xs:sequence>" + any + "</xs:sequence></xs:complexType></xs:element>"
        + "<xs:element name='known' type='xs:int'/>";

    [TestCase("<xs:any processContents='skip'/>", "<r xmlns='urn:t'><other>x</other></r>", "Valid")]
    [TestCase("<xs:any namespace='##other' processContents='skip'/>", "<r xmlns='urn:t'><o:x xmlns:o='urn:o'/></r>", "Valid")]
    [TestCase("<xs:any namespace='##other' processContents='skip'/>", "<r xmlns='urn:t'><x/></r>", "Invalid")]
    [TestCase("<xs:any namespace='##local' processContents='skip'/>", "<r xmlns='urn:t'><x xmlns=''/></r>", "Valid")]
    [TestCase("<xs:any namespace='##targetNamespace' processContents='skip'/>", "<r xmlns='urn:t'><x/></r>", "Valid")]
    [TestCase("<xs:any processContents='strict'/>", "<r xmlns='urn:t'><known>5</known></r>", "Valid")]
    [TestCase("<xs:any processContents='strict'/>", "<r xmlns='urn:t'><known>five</known></r>", "Invalid")]
    [TestCase("<xs:any processContents='strict'/>", "<r xmlns='urn:t'><unknown/></r>", "Invalid")]
    [TestCase("<xs:any processContents='lax'/>", "<r xmlns='urn:t'><unknown/></r>", "Valid")]
    [TestCase("<xs:any processContents='lax'/>", "<r xmlns='urn:t'><known>five</known></r>", "Invalid")]
    [TestCase("<xs:any minOccurs='2' maxOccurs='2' processContents='skip'/>", "<r xmlns='urn:t'><a/></r>", "Invalid")]
    public void ElementWildcard_ChoosesByNamespaceAndProcessContents(string any, string instance, string expected)
    {
        Assert.That(Validate(Root(any), instance), Is.EqualTo(expected));
    }

    [TestCase("<r xmlns='urn:t' a='1' b='x'/>", "Valid")]
    [TestCase("<r xmlns='urn:t' a='x'/>", "Invalid")]
    [TestCase("<r xmlns='urn:t' xmlns:o='urn:o' o:z='1'/>", "Valid")]
    [TestCase("<r xmlns='urn:t' z='1'/>", "Valid")]
    public void AttributeWildcard_AllowsUndeclaredAttributes(string instance, string expected)
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:attribute name='a' type='xs:int'/>"
            + "<xs:anyAttribute processContents='skip'/></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [Test]
    public void AttributeWildcard_InAGroup_IsIntersectedWithTheLocalOne()
    {
        const string schema =
            "<xs:attributeGroup name='g'><xs:anyAttribute namespace='urn:o urn:p' processContents='skip'/></xs:attributeGroup>"
            + "<xs:element name='r'><xs:complexType><xs:attributeGroup ref='t:g'/>"
            + "<xs:anyAttribute namespace='urn:p urn:q' processContents='skip'/></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<r xmlns='urn:t' xmlns:p='urn:p' p:a='1'/>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<r xmlns='urn:t' xmlns:o='urn:o' o:a='1'/>"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, "<r xmlns='urn:t' xmlns:q='urn:q' q:a='1'/>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void ElementWithoutType_IsAnyType()
    {
        const string schema = "<xs:element name='r'/>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<r xmlns='urn:t'>text<a><b/></a>more</r>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<r xmlns='urn:t' any='attribute'/>"), Is.EqualTo("Valid"));
        });
    }

    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any namespace='##targetNamespace' minOccurs='0'/><xs:element name='a'/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any namespace='##other'/><xs:element name='a'/></xs:sequence></xs:complexType>", "Valid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any namespace='urn:a'/><xs:any namespace='urn:b'/></xs:sequence></xs:complexType>", "Valid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any minOccurs='0'/><xs:any/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any namespace='##any ##other'/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:any processContents='sometimes'/></xs:sequence></xs:complexType>", "Invalid")]
    public void SchemaChecks_Wildcards(string schema, string expected)
    {
        SchemaCheckOutcome outcome = Check(schema, XsdVersion.Xsd10);

        Assert.That(outcome == SchemaCheckOutcome.Valid ? "Valid" : "Invalid", Is.EqualTo(expected));
    }

    [Test]
    public void Xsd11_AllowsAnElementAndAWildcardToCompeteAndFollowsEveryPath()
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:sequence>"
            + "<xs:element name='a' type='xs:string' minOccurs='0'/><xs:any namespace='##targetNamespace' processContents='skip'/></xs:sequence></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<r xmlns='urn:t'><a/></r>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<r xmlns='urn:t'><a/><a/></r>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<r xmlns='urn:t'><a/><a/><a/></r>"), Is.EqualTo("Invalid"));
            Assert.That(Check(schema, XsdVersion.Xsd10), Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void Xsd11_StillRejectsTwoElementsThatCompeteForOneName()
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:sequence>"
            + "<xs:element name='a' type='xs:string' minOccurs='0'/><xs:element name='a' type='xs:string'/></xs:sequence></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(schema, XsdVersion.Xsd11), Is.EqualTo(SchemaCheckOutcome.Invalid));
            Assert.That(Check(schema, XsdVersion.Xsd10), Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [TestCase("##other", "urn:o", true)]
    [TestCase("##other", "", false)]
    [TestCase("##other", "urn:t", false)]
    [TestCase("urn:a urn:b", "urn:b", true)]
    [TestCase("urn:a urn:b", "urn:c", false)]
    public void Wildcard_AllowsByNamespaceConstraint(string constraint, string ns, bool expected)
    {
        Wildcard wildcard = constraint == "##other"
            ? new Wildcard(NamespaceConstraintKind.Not, new[] { "urn:t", string.Empty }, ProcessContents.Skip)
            : new Wildcard(NamespaceConstraintKind.Set, constraint.Split(' '), ProcessContents.Skip);

        Assert.That(wildcard.Allows(ns), Is.EqualTo(expected));
    }

    [Test]
    public void Wildcard_UnionAndIntersectionStayExact()
    {
        var other = new Wildcard(NamespaceConstraintKind.Not, new[] { "urn:t", string.Empty }, ProcessContents.Lax);
        var set = new Wildcard(NamespaceConstraintKind.Set, new[] { "urn:t", "urn:a" }, ProcessContents.Lax);

        Wildcard union = other.Union(set);
        Wildcard intersection = other.Intersect(set);

        Assert.Multiple(() =>
        {
            Assert.That(union.Allows("urn:t"), Is.True);
            Assert.That(union.Allows(string.Empty), Is.False);
            Assert.That(union.Allows("urn:z"), Is.True);
            Assert.That(intersection.Allows("urn:a"), Is.True);
            Assert.That(intersection.Allows("urn:t"), Is.False);
            Assert.That(intersection.Allows("urn:z"), Is.False);
        });
    }
}
