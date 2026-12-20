using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>notQName</c> with <c>##defined</c> and <c>##definedSibling</c> (XSD 1.1 Part 1 §3.10.1, §3.10.4.1).</summary>
[TestFixture]
public class WildcardDefinedTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static SchemaCheckResult Check(string body) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private static string Root(string content) =>
        "<xs:element name='root'><xs:complexType>" + content + "</xs:complexType></xs:element>";

    [TestCase("<root><g/></root>", "Invalid")]
    [TestCase("<root><other/></root>", "Valid")]
    public void Defined_KeepsTopLevelElementNamesOut(string instance, string expected)
    {
        // Arrange
        string schema = "<xs:element name='g'/>" + Root("<xs:sequence><xs:any processContents='skip' notQName='##defined' minOccurs='0'/></xs:sequence>");

        // Act
        string outcome = Validate(schema, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [TestCase("<root ga='1'/>", "Invalid")]
    [TestCase("<root other='1'/>", "Valid")]
    public void Defined_KeepsTopLevelAttributeNamesOutOfAnAttributeWildcard(string instance, string expected)
    {
        string schema = "<xs:attribute name='ga' type='xs:string'/>" + Root("<xs:anyAttribute processContents='skip' notQName='##defined'/>");

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<root><a/><a/></root>", "Invalid")]
    [TestCase("<root><a/><z/></root>", "Valid")]
    public void DefinedSibling_KeepsTheElementsOfTheContentModelOut(string instance, string expected)
    {
        string schema = Root("<xs:sequence><xs:element name='a'/><xs:any processContents='skip' notQName='##definedSibling'/></xs:sequence>");

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [Test]
    public void DefinedSibling_AlsoCoversSubstitutionGroupMembers()
    {
        string schema = "<xs:element name='A' substitutionGroup='a'/><xs:element name='a'/>"
            + Root("<xs:sequence><xs:element ref='a' minOccurs='0'/><xs:any processContents='skip' notQName='##definedSibling' minOccurs='0'/></xs:sequence>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<root><a/><A/></root>"), Is.EqualTo("Invalid"));
            Assert.That(Validate(schema, "<root><a/><z/></root>"), Is.EqualTo("Valid"));
        });
    }

    [Test]
    public void DefinedSibling_AppliesToTheOpenContentOfTheType()
    {
        string schema = Root("<xs:openContent mode='interleave'><xs:any processContents='skip' notQName='##definedSibling'/></xs:openContent>"
            + "<xs:sequence><xs:element name='b' minOccurs='0'/></xs:sequence>");

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<root><b/><d/></root>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<root><b/><b/></root>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void DefinedSibling_OnAnAttributeWildcard_IsAnError()
    {
        Assert.That(Check(Root("<xs:anyAttribute notQName='##definedSibling'/>")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ARestrictionMustKeepTheDefinedKeywordOfTheBase()
    {
        const string Base = "<xs:complexType name='b'><xs:sequence><xs:any namespace='##local' notQName='##defined' processContents='skip'/></xs:sequence></xs:complexType>";
        string Derived(string notQName) => "<xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:sequence><xs:any namespace='##local'"
            + notQName + " processContents='skip'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(Base + Derived(" notQName='##defined c'")).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
            Assert.That(Check(Base + Derived(" notQName='c'")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void Defined_IsNotAvailableInXsd10()
    {
        var doc = XDocument.Parse(Header + Root("<xs:sequence><xs:any notQName='##defined'/></xs:sequence>") + "</xs:schema>");

        Assert.That(SchemaChecker.Check(doc, XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
