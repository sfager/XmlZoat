using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:schema/@defaultAttributes</c> and <c>xs:complexType/@defaultAttributesApply</c> (XSD 1.1 Part 1 §3.4.2.4, §3.4.2.5).</summary>
[TestFixture]
public class DefaultAttributesTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' targetNamespace='urn:t' defaultAttributes='t:g'>";

    private const string Group = "<xs:attributeGroup name='g'><xs:attribute name='a' type='xs:string' use='required'/></xs:attributeGroup>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private static string Root(string typeAttributes, string content = "") =>
        "<xs:element name='root'><xs:complexType" + typeAttributes + ">" + content + "</xs:complexType></xs:element>";

    [TestCase("<root xmlns='urn:t'/>", "Invalid")]
    [TestCase("<root xmlns='urn:t' a='x'/>", "Valid")]
    public void TheDefaultGroup_IsAddedToAComplexType(string instance, string expected)
    {
        // Arrange
        string schema = Group + Root(string.Empty);

        // Act
        string outcome = Validate(schema, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [TestCase("<root xmlns='urn:t'/>", "Valid")]
    [TestCase("<root xmlns='urn:t' a='x'/>", "Invalid")]
    public void DefaultAttributesApplyFalse_LeavesTheGroupOut(string instance, string expected)
    {
        string schema = Group + Root(" defaultAttributesApply='false'");

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<root xmlns='urn:t' a='x'/>", "Invalid")]
    [TestCase("<root xmlns='urn:t' a='x' b='y'/>", "Valid")]
    [TestCase("<root xmlns='urn:t' b='y'/>", "Invalid")]
    public void TheDefaultGroup_JoinsTheAttributesOfAnExtensionsBase(string instance, string expected)
    {
        string schema = Group
            + "<xs:complexType name='base' defaultAttributesApply='false'><xs:attribute name='b' type='xs:string' use='required'/></xs:complexType>"
            + "<xs:element name='root'><xs:complexType><xs:complexContent><xs:extension base='t:base'/></xs:complexContent></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [Test]
    public void TheDefaultGroup_AppliesToSimpleContentToo()
    {
        string schema = Group + "<xs:element name='root'><xs:complexType><xs:simpleContent><xs:extension base='xs:string'/></xs:simpleContent></xs:complexType></xs:element>";

        Assert.Multiple(() =>
        {
            Assert.That(Validate(schema, "<root xmlns='urn:t' a='x'>text</root>"), Is.EqualTo("Valid"));
            Assert.That(Validate(schema, "<root xmlns='urn:t'>text</root>"), Is.EqualTo("Invalid"));
        });
    }

    [Test]
    public void TheWildcardOfTheDefaultGroup_IsTheTypesAttributeWildcard()
    {
        string schema = "<xs:attributeGroup name='g'><xs:anyAttribute processContents='skip'/></xs:attributeGroup>" + Root(string.Empty);

        Assert.That(Validate(schema, "<root xmlns='urn:t' anything='x'/>"), Is.EqualTo("Valid"));
    }

    [Test]
    public void ADefaultAttributesNameThatIsNotAnAttributeGroup_IsAnErrorOnceATypeUsesIt()
    {
        Assert.That(Check(Root(string.Empty)).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void DefaultAttributesApply_MustBeABoolean()
    {
        Assert.That(Check(Group + Root(" defaultAttributesApply='maybe'")).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }

    [Test]
    public void DefaultAttributes_IsNotAvailableInXsd10()
    {
        Assert.That(Check(Group + Root(string.Empty), XsdVersion.Xsd10).Outcome, Is.EqualTo(SchemaCheckOutcome.Invalid));
    }
}
