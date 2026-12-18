using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Validation of an element of simple type (XSD 1.1 Part 1 §3.3.4; Part 2 §4.3).</summary>
[TestFixture]
public class SimpleTypeValidationTests
{
    private static ValidationOutcome Validate(string typeBody, string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        string schemaText = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:element name='e' type='t'/><xs:simpleType name='t'>" + typeBody + "</xs:simpleType></xs:schema>";
        SchemaCheckResult checkedSchema = SchemaChecker.Check(XDocument.Parse(schemaText, LoadOptions.SetLineInfo), version);
        Assert.That(checkedSchema.Schema, Is.Not.Null, string.Join("; ", checkedSchema.Errors));
        return InstanceValidator.Validate(checkedSchema.Schema!, XDocument.Parse(instance), version).Outcome;
    }

    [TestCase("<xs:restriction base='xs:int'><xs:maxInclusive value='9'/></xs:restriction>", "<e>9</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:int'><xs:maxInclusive value='9'/></xs:restriction>", "<e>10</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:int'/>", "<e>abc</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:string'><xs:pattern value='a|ab'/></xs:restriction>", "<e>ab</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:string'><xs:pattern value='a'/></xs:restriction>", "<e>ab</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:string'><xs:length value='2'/></xs:restriction>", "<e>\U0001F600\U0001F600</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:token'><xs:enumeration value='a'/><xs:enumeration value='b'/></xs:restriction>", "<e>  b </e>", "Valid")]
    [TestCase("<xs:restriction base='xs:decimal'><xs:totalDigits value='3'/><xs:fractionDigits value='1'/></xs:restriction>", "<e>12.5</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:decimal'><xs:totalDigits value='3'/><xs:fractionDigits value='1'/></xs:restriction>", "<e>1.25</e>", "Invalid")]
    [TestCase("<xs:list itemType='xs:int'/>", "<e>1 2 3</e>", "Valid")]
    [TestCase("<xs:restriction><xs:simpleType><xs:list itemType='xs:int'/></xs:simpleType><xs:maxLength value='2'/></xs:restriction>", "<e>1 2 3</e>", "Invalid")]
    [TestCase("<xs:union memberTypes='xs:int xs:boolean'/>", "<e>true</e>", "Valid")]
    [TestCase("<xs:union memberTypes='xs:int xs:boolean'/>", "<e>x</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:gYear'><xs:minInclusive value='2000'/></xs:restriction>", "<e>1999</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:duration'><xs:maxInclusive value='P1Y'/></xs:restriction>", "<e>P11M</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:duration'><xs:maxInclusive value='P1M'/></xs:restriction>", "<e>P30D</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:dateTime'><xs:explicitTimezone value='required'/></xs:restriction>", "<e>2000-01-01T00:00:00</e>", "Invalid")]
    [TestCase("<xs:restriction base='xs:QName'/>", "<e xmlns:p='urn:p'>p:x</e>", "Valid")]
    [TestCase("<xs:restriction base='xs:QName'/>", "<e>p:x</e>", "Invalid")]
    public void Element_IsValidatedAgainstItsSimpleType(string typeBody, string instance, string expected)
    {
        ValidationOutcome actual = Validate(typeBody, instance);

        Assert.That(actual.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void ElementChildren_AreInvalidForSimpleType()
    {
        Assert.That(Validate("<xs:restriction base='xs:string'/>", "<e><x/></e>"), Is.EqualTo(ValidationOutcome.Invalid));
    }

    [Test]
    public void UndeclaredRoot_IsInvalid()
    {
        Assert.That(Validate("<xs:restriction base='xs:string'/>", "<other>a</other>"), Is.EqualTo(ValidationOutcome.Invalid));
    }

    [Test]
    public void XsiType_NamingAnUnknownType_IsUndecidedWhenALocationHintMayDeclareIt()
    {
        const string Instance = "<e xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:type='absent' xsi:schemaLocation='urn:x x.xsd'>a</e>";

        Assert.That(Validate("<xs:restriction base='xs:string'/>", Instance), Is.EqualTo(ValidationOutcome.Unknown));
    }

    [Test]
    public void PositiveInfinity_IsAFloatInXsd11Only()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Validate("<xs:restriction base='xs:float'/>", "<e>+INF</e>", XsdVersion.Xsd11), Is.EqualTo(ValidationOutcome.Valid));
            Assert.That(Validate("<xs:restriction base='xs:float'/>", "<e>+INF</e>", XsdVersion.Xsd10), Is.EqualTo(ValidationOutcome.Invalid));
        });
    }
}
