using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A reference to a component no schema document declares is an error only where it is used (XSD 1.0 Part 1 §5.3).</summary>
[TestFixture]
public class MissingComponentTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:o='other'>";

    private static XsdVersion Version(string text) => (XsdVersion)Enum.Parse(typeof(XsdVersion), text);

    private static string Check(string body, string version) =>
        SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), Version(version)).Outcome.ToString();

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = SchemaChecker.Check(XDocument.Parse(Header + body + "</xs:schema>", LoadOptions.SetLineInfo), XsdVersion.Xsd10);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd10).Outcome.ToString();
    }

    private const string MissingType = "<xs:element name='good' type='xs:integer'/><xs:element name='bad' type='absent'/>";

    private const string MissingHead = "<xs:element name='good' type='xs:integer'/><xs:element name='bad' substitutionGroup='absent'/>";

    [TestCase("Xsd10", "Valid")]
    [TestCase("Xsd11", "Invalid")]
    public void MissingType_IsAnErrorOnlyInXsd11(string version, string expected)
    {
        Assert.That(Check(MissingType, version), Is.EqualTo(expected));
    }

    [TestCase("<good>3</good>", "Valid")]
    [TestCase("<good>x</good>", "Invalid")]
    [TestCase("<bad>3</bad>", "Invalid")]
    public void MissingType_MakesOnlyItsOwnElementInvalid(string instance, string expected)
    {
        Assert.That(Validate(MissingType, instance), Is.EqualTo(expected));
    }

    [TestCase("<good>3</good>", "Valid")]
    [TestCase("<bad>3</bad>", "Valid")]
    [TestCase("<bad><x/></bad>", "Valid")]
    public void MissingHead_LeavesTheMemberStandingOnItsOwn(string instance, string expected)
    {
        Assert.That(Validate(MissingHead, instance), Is.EqualTo(expected));
    }

    [Test]
    public void TypeInANamespaceThatIsNotImported_IsStillAnError()
    {
        Assert.That(Check("<xs:element name='bad' type='o:absent'/>", "Xsd10"), Is.EqualTo("Invalid"));
    }

    [Test]
    public void MissingType_InALocalElement_IsValidInXsd10()
    {
        const string body = "<xs:element name='r'><xs:complexType><xs:sequence><xs:element name='a' type='absent'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Check(body, "Xsd10"), Is.EqualTo("Valid"));
    }
}
