using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>notNamespace</c> and <c>notQName</c> on wildcards (XSD 1.1 Part 1 §3.10).</summary>
[TestFixture]
public class WildcardNamesTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:x='urn:x'>";

    private static SchemaCheckResult Check(string body) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd11);

    private static string Validate(string any, string instance)
    {
        SchemaCheckResult result = Check("<xs:element name='root'><xs:complexType><xs:sequence>" + any + "</xs:sequence></xs:complexType></xs:element>");
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    [TestCase("<root><a/></root>", "Valid")]
    [TestCase("<root><b/></root>", "Invalid")]
    [TestCase("<root xmlns:x='urn:x'><x:b/></root>", "Valid")]
    public void NotQName_KeepsListedNamesOut(string instance, string expected)
    {
        Assert.That(Validate("<xs:any processContents='skip' notQName='b'/>", instance), Is.EqualTo(expected));
    }

    [TestCase("<root xmlns:x='urn:x'><x:a/></root>", "Invalid")]
    [TestCase("<root xmlns:y='urn:y'><y:a/></root>", "Valid")]
    [TestCase("<root><a/></root>", "Valid")]
    public void NotNamespace_KeepsNamespacesOut(string instance, string expected)
    {
        Assert.That(Validate("<xs:any processContents='skip' notNamespace='urn:x'/>", instance), Is.EqualTo(expected));
    }

    [Test]
    public void NamespaceAndNotNamespace_TogetherAreInvalid()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:sequence><xs:any namespace='##any' notNamespace='urn:x'/></xs:sequence></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ANotQNameThatWouldNotBeAllowedAnyway_IsInvalid()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:sequence><xs:any namespace='##local' notQName='x:b'/></xs:sequence></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void ARestrictionMustDisallowWhatTheBaseDisallows()
    {
        const string Base = "<xs:complexType name='b'><xs:sequence><xs:any namespace='##local' notQName='a' processContents='skip'/></xs:sequence></xs:complexType>";
        string Derived(string notQName) => "<xs:complexType name='d'><xs:complexContent><xs:restriction base='b'><xs:sequence><xs:any namespace='##local' notQName='" + notQName + "' processContents='skip'/></xs:sequence></xs:restriction></xs:complexContent></xs:complexType>";

        Assert.Multiple(() =>
        {
            Assert.That(Check(Base + Derived("a c")).Outcome, Is.EqualTo(SchemaCheckOutcome.Valid));
            Assert.That(Check(Base + Derived("c")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
        });
    }

    [Test]
    public void NotQNameDefined_IsNotSupportedYet()
    {
        Assert.That(Check("<xs:complexType name='t'><xs:sequence><xs:any notQName='##defined'/></xs:sequence></xs:complexType>").Outcome, Is.EqualTo(SchemaCheckOutcome.NotSupported));
    }
}
