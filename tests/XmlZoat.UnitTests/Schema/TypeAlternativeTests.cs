using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:alternative</c>: conditional type assignment (XSD 1.1 Part 1 §3.12).</summary>
[TestFixture]
public class TypeAlternativeTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, result.Outcome + ": " + string.Join("; ", result.Errors) + string.Join("; ", result.Unsupported));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string Types =
        "<xs:complexType name='base'><xs:simpleContent><xs:extension base='xs:string'><xs:attribute name='kind' type='xs:string'/></xs:extension></xs:simpleContent></xs:complexType>"
        + "<xs:complexType name='numeric'><xs:simpleContent><xs:restriction base='base'><xs:pattern value='[0-9]+'/></xs:restriction></xs:simpleContent></xs:complexType>";

    private static string ByKind(string more = "") =>
        Types + "<xs:element name='v' type='base'><xs:alternative test=\"@kind='num'\" type='numeric'/>" + more + "</xs:element>";

    [TestCase("<v kind='num'>12</v>", "Valid")]
    [TestCase("<v kind='num'>twelve</v>", "Invalid")]
    [TestCase("<v kind='other'>anything</v>", "Valid")]
    [TestCase("<v>anything</v>", "Valid")]
    public void TheFirstAlternativeWhoseTestHolds_ChoosesTheType(string instance, string expected)
    {
        Assert.That(Validate(ByKind(), instance), Is.EqualTo(expected));
    }

    [Test]
    public void ADefaultAlternative_AppliesWhenNoTestHolds()
    {
        string schema = ByKind("<xs:alternative type='numeric'/>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<v kind='other'>7</v>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<v kind='other'>seven</v>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void TheErrorType_MakesTheElementInvalid()
    {
        string schema = ByKind("<xs:alternative type='xs:error'/>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<v kind='num'>7</v>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<v kind='other'>7</v>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void ATestSeesTheAttributes_NotTheChildren()
    {
        string schema = "<xs:element name='e'><xs:alternative test='boolean(*)' type='xs:error'/></xs:element>";

        Assert.That(Validate(schema, "<e><x/></e>"), Is.EqualTo("Valid"));
    }

    [Test]
    public void InheritableAttributes_AreVisibleToTheTestsOfDescendants()
    {
        string schema = Types.Replace("name='kind'", "name='kind2'")
            + "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element ref='chap'/></xs:sequence><xs:attribute name='lang' type='xs:string' inheritable='true'/></xs:complexType></xs:element>"
            + "<xs:element name='chap' type='base'><xs:alternative test=\"@lang='de'\" type='numeric'/></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<doc lang='de'><chap>12</chap></doc>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<doc lang='de'><chap>x</chap></doc>"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, "<doc lang='fr'><chap>x</chap></doc>"), Is.EqualTo("Valid"));
        });
    }

    [Test]
    public void AnAlternative_MustDeriveFromTheDeclaredType()
    {
        string schema = "<xs:element name='e' type='xs:int'><xs:alternative test='true()' type='xs:string'/></xs:element>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ATestThatIsNotXPath_IsInvalid()
    {
        string schema = "<xs:element name='e'><xs:alternative test='@@' type='xs:string'/></xs:element>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void OnlyTheLastAlternative_MayOmitItsTest()
    {
        string schema = "<xs:element name='e'><xs:alternative type='xs:string'/><xs:alternative test='true()' type='xs:string'/></xs:element>";

        Assert.That(Check(schema).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void TypeAlternatives_AreNotXsd10()
    {
        Assert.That(Check("<xs:element name='e'><xs:alternative test='true()' type='xs:string'/></xs:element>", XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
