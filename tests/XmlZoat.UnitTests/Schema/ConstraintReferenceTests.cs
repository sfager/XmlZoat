using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary><c>xs:unique</c>, <c>xs:key</c> and <c>xs:keyref</c> with a <c>ref</c> to a named constraint (XSD 1.1 Part 1 §3.11.3).</summary>
[TestFixture]
public class ConstraintReferenceTests
{
    private const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' xmlns='urn:t' elementFormDefault='qualified'>";

    private static SchemaCheckResult Check(string body, XsdVersion version = XsdVersion.Xsd11)
        => SchemaChecker.Check(XDocument.Parse(Open + body + "</xs:schema>", LoadOptions.SetLineInfo), version);

    private static string Validate(string body, string instance)
    {
        SchemaCheckResult result = Check(body);
        Assert.That(result.Schema, Is.Not.Null, string.Join("; ", result.Errors));
        return InstanceValidator.Validate(result.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    // "a" declares the key k; "b" reuses it by ref, so its own items must also have distinct ids.
    private const string Reused =
        "<xs:element name='root'><xs:complexType><xs:sequence>"
        + "<xs:element name='a'><xs:complexType><xs:sequence><xs:element name='i' maxOccurs='unbounded'><xs:complexType><xs:attribute name='id' type='xs:string'/></xs:complexType></xs:element></xs:sequence></xs:complexType>"
        + "<xs:key name='k'><xs:selector xpath='t:i'/><xs:field xpath='@id'/></xs:key></xs:element>"
        + "<xs:element name='b'><xs:complexType><xs:sequence><xs:element name='i' maxOccurs='unbounded'><xs:complexType><xs:attribute name='id' type='xs:string'/></xs:complexType></xs:element></xs:sequence></xs:complexType>"
        + "<xs:key ref='t:k'/></xs:element>"
        + "</xs:sequence></xs:complexType></xs:element>";

    [TestCase("<root xmlns='urn:t'><a><i id='1'/><i id='2'/></a><b><i id='1'/><i id='2'/></b></root>", "Valid")]
    [TestCase("<root xmlns='urn:t'><a><i id='1'/><i id='2'/></a><b><i id='1'/><i id='1'/></b></root>", "Invalid")]
    [TestCase("<root xmlns='urn:t'><a><i id='1'/><i id='1'/></a><b><i id='1'/></b></root>", "Invalid")]
    [TestCase("<root xmlns='urn:t'><a><i id='1'/></a><b><i/></b></root>", "Invalid")]
    public void AReferencedConstraint_AppliesToTheReferringElementToo(string instance, string expected)
    {
        // Arrange and Act
        string outcome = Validate(Reused, instance);

        // Assert
        Assert.That(outcome, Is.EqualTo(expected));
    }

    [Test]
    public void AReferenceMayPrecedeTheConstraintItNames()
    {
        string body = "<xs:element name='b'><xs:complexType><xs:sequence><xs:element name='i' maxOccurs='unbounded'><xs:complexType><xs:attribute name='id'/></xs:complexType></xs:element></xs:sequence></xs:complexType><xs:unique ref='t:u'/></xs:element>"
            + "<xs:element name='a'><xs:complexType><xs:sequence><xs:element name='i'/></xs:sequence></xs:complexType><xs:unique name='u'><xs:selector xpath='t:i'/><xs:field xpath='@id'/></xs:unique></xs:element>";

        Assert.That(Check(body).Errors, Is.Empty);
    }

    private const string Named = "<xs:element name='a'><xs:complexType/><xs:key name='k'><xs:selector xpath='.'/><xs:field xpath='@x'/></xs:key><xs:unique name='u'><xs:selector xpath='.'/><xs:field xpath='@x'/></xs:unique></xs:element>";

    [TestCase("<xs:element name='b'><xs:complexType/><xs:key ref='t:missing'/></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:key ref='t:k' name='n'/></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:key ref='t:k'><xs:selector xpath='.'/></xs:key></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:key ref='t:k'><xs:field xpath='@x'/></xs:key></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:keyref ref='t:k' refer='t:k'/></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:key ref='t:u'/></xs:element>")]
    [TestCase("<xs:element name='b'><xs:complexType/><xs:unique ref='t:k'/></xs:element>")]
    public void AnInvalidReference_IsASchemaError(string element)
    {
        // Arrange and Act
        SchemaCheckResult result = Check(Named + element);

        // Assert
        Assert.That(result.Errors, Is.Not.Empty);
    }

    [Test]
    public void InXsd10_RefIsNotAllowed()
    {
        Assert.That(Check(Named + "<xs:element name='b'><xs:complexType/><xs:key ref='t:k'/></xs:element>", XsdVersion.Xsd10).Errors, Is.Not.Empty);
    }
}
