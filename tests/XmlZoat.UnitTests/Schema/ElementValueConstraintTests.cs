using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A default or fixed value on an element: not on an ID in XSD 1.0, and checked against the type xsi:type selects (sunData ElemDecl valueconstraint01001m, 00501m, 01101m).</summary>
[TestFixture]
public class ElementValueConstraintTests
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";

    private static SchemaCheckResult Check(string body, string version)
    {
        string schema = "<xs:schema xmlns:xs='" + Xs + "'>" + body + "</xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version));
    }

    [TestCase("Xsd10", "type='xs:ID' fixed='alpha'", false)]
    [TestCase("Xsd10", "type='xs:ID' default='alpha'", false)]
    [TestCase("Xsd10", "type='derived' default='alpha'", false)]
    [TestCase("Xsd11", "type='xs:ID' fixed='alpha'", true)]
    [TestCase("Xsd11", "type='derived' default='alpha'", true)]
    [TestCase("Xsd10", "type='xs:string' fixed='alpha'", true)]
    [TestCase("Xsd10", "type='xs:ID'", true)]
    public void AValueConstraintOnAnIdElement_IsAnErrorOnlyInXsd10(string version, string attributes, bool compiles)
    {
        string body = "<xs:simpleType name='derived'><xs:restriction base='xs:ID'/></xs:simpleType><xs:element name='e' " + attributes + "/>";
        Assert.That(Check(body, version).Schema is not null, Is.EqualTo(compiles));
    }

    private static string Validate(string instance, string version)
    {
        const string body = "<xs:simpleType name='wide'><xs:restriction base='xs:integer'/></xs:simpleType>"
            + "<xs:simpleType name='positive'><xs:restriction base='wide'><xs:minInclusive value='0'/></xs:restriction></xs:simpleType>"
            + "<xs:element name='e' type='wide' default='-1'/>";
        SchemaCheckResult check = Check(body, version);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Outcome.ToString();
    }

    private const string XsiType = " xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'";

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEmptyElementTakesTheDefault_AndTheDefaultMustSuitTheXsiType(string version)
    {
        Assert.That(Validate("<e" + XsiType + " xsi:type='positive'/>", version), Is.EqualTo("Invalid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AnEmptyElementTakesTheDefault_WhenTheXsiTypeAcceptsIt(string version)
    {
        Assert.That(Validate("<e" + XsiType + " xsi:type='wide'/>", version), Is.EqualTo("Valid"));
        Assert.That(Validate("<e/>", version), Is.EqualTo("Valid"));
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ANonEmptyElement_IsNotCheckedAgainstTheDefault(string version)
    {
        Assert.That(Validate("<e" + XsiType + " xsi:type='positive'>5</e>", version), Is.EqualTo("Valid"));
    }
}
