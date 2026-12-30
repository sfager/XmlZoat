using System;
using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>import schema</c> and <c>validate</c> (XQuery 1.0 §3.13 and §4.10), with the schemas a host supplies.</summary>
[TestFixture]
public class SchemaImportTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Percent'><xs:restriction base='xs:integer'><xs:minInclusive value='0'/><xs:maxInclusive value='100'/></xs:restriction></xs:simpleType>
  <xs:element name='order'><xs:complexType><xs:sequence><xs:element name='qty' type='t:Percent'/></xs:sequence></xs:complexType></xs:element>
  <xs:element name='maybe' type='xs:string' nillable='true'/>
</xs:schema>";

    private static XQueryOptions Options()
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return options;
    }

    private static string Run(string query, XQueryOptions? options = null) =>
        XQueryExecutable.Compile(query, options ?? Options()).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

    private static XmlZoatException Fails(string query, XQueryOptions? options = null) =>
        Assert.Catch<XmlZoatException>(() => Run(query, options))!;

    private const string Prolog = "import schema namespace t = 'urn:t'; ";

    [Test]
    public void AValidatedElement_AtomizesToTheTypedValueOfItsType()
    {
        // Arrange
        const string query = Prolog + "let $o := validate { <t:order><t:qty>40</t:qty></t:order> } return ($o/t:qty + 1, data($o/t:qty) instance of xs:integer)";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("41 true"));
    }

    [Test]
    public void AnElementThatIsNotValid_RaisesXQDY0027()
    {
        // Arrange
        const string query = Prolog + "validate { <t:order><t:qty>400</t:qty></t:order> }";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQDY0027"));
    }

    [Test]
    public void StrictValidation_OfAnElementThatHasNoDeclaration_RaisesXQDY0084()
    {
        // Arrange
        const string query = Prolog + "validate strict { <t:unknown/> }";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQDY0084"));
    }

    [Test]
    public void LaxValidation_OfAnElementThatHasNoDeclaration_GivesACopy()
    {
        // Arrange
        const string query = Prolog + "validate lax { <t:unknown>x</t:unknown> }";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Does.Contain("unknown").And.Contain("x"));
    }

    [Test]
    public void ADocumentWithTwoElements_RaisesXQDY0061()
    {
        // Arrange
        const string query = Prolog + "validate { document { <t:a/>, <t:b/> } }";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQDY0061"));
    }

    [Test]
    public void ANodeThatIsNotAnElementOrDocument_RaisesXQTY0030()
    {
        // Arrange
        const string query = Prolog + "validate { <!-- c --> }";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQTY0030"));
    }

    [Test]
    public void ANilledElement_MatchesAnElementTestOnlyWhenTheTypeNameEndsWithAQuestionMark()
    {
        // Arrange
        const string query = Prolog + "let $m := validate { <t:maybe xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/> } "
            + "return ($m instance of element(t:maybe, xs:string), $m instance of element(t:maybe, xs:string?))";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("false true"));
    }

    [Test]
    public void ASchemaImport_WithoutHostSchemas_RaisesXQST0009()
    {
        // Arrange
        const string query = Prolog + "1";

        // Act
        XmlZoatException error = Fails(query, new XQueryOptions());

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQST0009"));
    }

    [Test]
    public void ASchemaImport_OfANamespaceNoSchemaServes_RaisesXQST0059()
    {
        // Arrange
        const string query = "import schema namespace u = 'urn:unknown'; 1";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQST0059"));
    }

    [Test]
    public void TwoImportsOfTheSameNamespace_RaiseXQST0058()
    {
        // Arrange
        const string query = "import schema namespace a = 'urn:t'; import schema namespace b = 'urn:t'; 1";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQST0058"));
    }

    [Test]
    public void APrefixBoundToTheEmptyNamespace_RaisesXQST0057()
    {
        // Arrange
        const string query = "import schema namespace a = ''; 1";

        // Act
        XmlZoatException error = Fails(query);

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQST0057"));
    }

    [Test]
    public void AnImportOfTheDefaultElementNamespace_BindsIt()
    {
        // Arrange
        const string query = "import schema default element namespace 'urn:t'; (validate { <order><qty>5</qty></order> })/qty + 1";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("6"));
    }
}
