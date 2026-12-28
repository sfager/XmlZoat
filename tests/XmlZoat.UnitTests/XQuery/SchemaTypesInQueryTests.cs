using System;
using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>The types and declarations of an imported schema in a query: casts, constructor functions, <c>element(*, T)</c>, <c>schema-element()</c> and <c>schema-attribute()</c>.</summary>
[TestFixture]
public class SchemaTypesInQueryTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:minInclusive value='1'/><xs:maxInclusive value='10'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='Tiny'><xs:restriction base='t:Small'><xs:maxInclusive value='3'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='Code'><xs:restriction base='xs:string'><xs:pattern value='[A-Z]{2}'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='Smalls'><xs:list itemType='t:Small'/></xs:simpleType>
  <xs:attribute name='size' type='t:Small'/>
  <xs:element name='shape' type='t:Small' nillable='true'/>
  <xs:element name='circle' type='t:Tiny' substitutionGroup='t:shape'/>
  <xs:element name='box'><xs:complexType><xs:sequence/><xs:attribute ref='t:size'/><xs:attribute name='note' type='xs:string'/></xs:complexType></xs:element>
</xs:schema>";

    private const string Prolog = "import schema namespace t = 'urn:t'; ";

    private static string Run(string query)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile(query, options).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    private static string ErrorOf(string query) => Assert.Catch<XmlZoatException>(() => Run(query))!.ErrorCode.LocalName;

    [Test]
    public void ACastToAUserDefinedType_ChecksItsFacets()
    {
        // Arrange and Act
        string good = Run(Prolog + "(5 cast as t:Small) instance of t:Small");
        string error = ErrorOf(Prolog + "500 cast as t:Small");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(good, Is.EqualTo("true"));
            Assert.That(error, Is.EqualTo("FORG0001"));
        });
    }

    [Test]
    public void ACastToADerivedUserDefinedType_ChecksEveryStepOfTheDerivation()
    {
        // Arrange and Act
        string error = ErrorOf(Prolog + "7 cast as t:Tiny");
        string good = Run(Prolog + "2 cast as t:Tiny");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(error, Is.EqualTo("FORG0001"));
            Assert.That(good, Is.EqualTo("2"));
        });
    }

    [Test]
    public void AConstructorFunction_ExistsForAUserDefinedAtomicType()
    {
        // Arrange and Act
        string value = Run(Prolog + "t:Small('7') + 1");
        string pattern = ErrorOf(Prolog + "t:Code('abc')");
        string empty = Run(Prolog + "count(t:Small(()))");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(value, Is.EqualTo("8"));
            Assert.That(pattern, Is.EqualTo("FORG0001"));
            Assert.That(empty, Is.EqualTo("0"));
        });
    }

    [Test]
    public void AValueOfAUserDefinedType_IsAnInstanceOfItsBaseTypes()
    {
        // Arrange and Act
        string result = Run(Prolog + "let $v := t:Tiny('2') return ($v instance of t:Tiny, $v instance of t:Small, $v instance of xs:integer, xs:integer(2) instance of t:Small)");

        // Assert
        Assert.That(result, Is.EqualTo("true true true false"));
    }

    [Test]
    public void ACastToAListType_IsNotAnAtomicTypeError()
    {
        // Arrange and Act
        string error = ErrorOf(Prolog + "'1 2' cast as t:Smalls");

        // Assert
        Assert.That(error, Is.EqualTo("XPST0051"));
    }

    [Test]
    public void AnElementTest_CanNameAUserDefinedType()
    {
        // Arrange
        const string query = Prolog + "let $s := validate { <t:shape>4</t:shape> } return ($s instance of element(*, t:Small), $s instance of element(*, t:Tiny))";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true false"));
    }

    [Test]
    public void SchemaElement_MatchesAMemberOfTheSubstitutionGroup()
    {
        // Arrange
        const string query = Prolog + "let $c := validate { <t:circle>2</t:circle> }, $s := validate { <t:shape>9</t:shape> } "
            + "return ($c instance of schema-element(t:shape), $s instance of schema-element(t:shape), $c instance of schema-element(t:circle), $s instance of schema-element(t:circle))";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true true true false"));
    }

    [Test]
    public void SchemaElement_DoesNotMatchAnElementThatWasNotValidated()
    {
        // Arrange
        const string query = Prolog + "<t:shape>4</t:shape> instance of schema-element(t:shape)";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("false"));
    }

    [Test]
    public void SchemaElement_MatchesANilledElementOnlyIfTheDeclarationIsNillable()
    {
        // Arrange
        const string query = Prolog + "validate { <t:shape xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/> } instance of schema-element(t:shape)";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void SchemaAttribute_MatchesAValidatedAttributeOfTheDeclaredType()
    {
        // Arrange
        const string query = Prolog + "let $b := validate { <t:box t:size='3' note='x'/> } return ($b/@t:size instance of schema-attribute(t:size), $b/@note instance of schema-attribute(t:size))";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true false"));
    }

    [Test]
    public void FnNilled_ReadsTheNilledPropertyOfAValidatedElement()
    {
        // Arrange
        const string query = Prolog + "(nilled(validate { <t:shape xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/> }), nilled(validate { <t:shape>4</t:shape> }), nilled(<a/>))";

        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true false false"));
    }

    [Test]
    public void APatternFacetOnADecimalType_SeesTheCanonicalForm()
    {
        // Arrange: the schema type needs a pattern that only the canonical form 12.0 matches.
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(@"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:d' xmlns:d='urn:d'>
  <xs:simpleType name='Canonical'><xs:restriction base='xs:decimal'><xs:pattern value='[0-9]+\.[0-9]+'/></xs:restriction></xs:simpleType></xs:schema>"));

        // Act
        string result = XQueryExecutable.Compile("import schema namespace d = 'urn:d'; (12 castable as d:Canonical, '12' castable as d:Canonical)", options).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

        // Assert
        Assert.That(result, Is.EqualTo("true true"));
    }

    [Test]
    public void SchemaElement_NamingAnUndeclaredElement_IsStillAStaticError()
    {
        // Arrange and Act
        string error = ErrorOf(Prolog + "() instance of schema-element(t:nothing)");

        // Assert
        Assert.That(error, Is.EqualTo("XPST0008"));
    }
}
