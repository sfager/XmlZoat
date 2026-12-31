using XmlZoat.XPath;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XPath;

/// <summary>A document validated by one compilation of a schema and queried with another (XPath 2.0 §2.2.5: the definitions need only be equivalent).</summary>
[TestFixture]
public class SeparatelyCompiledSchemaTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:o' xmlns='urn:o' elementFormDefault='qualified'>
  <xs:simpleType name='small'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
  <xs:complexType name='base'><xs:sequence/></xs:complexType>
  <xs:element name='named' type='base'/>
  <xs:element name='inline'><xs:simpleType><xs:restriction base='xs:integer'/></xs:simpleType></xs:element>
  <xs:element name='order'><xs:complexType><xs:sequence>
      <xs:element name='qty' type='small'/><xs:element ref='named'/><xs:element ref='inline'/>
    </xs:sequence><xs:attribute ref='size'/><xs:attribute ref='code'/></xs:complexType></xs:element>
  <xs:attribute name='size' type='small'/>
  <xs:attribute name='code'><xs:simpleType><xs:restriction base='xs:string'/></xs:simpleType></xs:attribute>
</xs:schema>";

    private const string Order = "<order xmlns='urn:o' xmlns:o='urn:o' o:size='2' o:code='a'><qty>3</qty><named/><inline>4</inline></order>";

    private static XdmNode Typed() => SchemaSet.Parse(Schema).Validate(Order).Document!;

    private static string Run(string expression)
    {
        var options = new XPathOptions();
        options.Namespaces["o"] = "urn:o";
        options.Schemas.Add(SchemaSet.Parse(Schema));
        XdmValue result = XPathExecutable.Compile(expression, options).CreateEvaluator().WithContextItem(Typed()).Evaluate();
        return ((XdmAtomicValue)result[0]).AsString();
    }

    [TestCase("data(/o:order/o:qty) instance of o:small")]
    [TestCase("/o:order instance of schema-element(o:order)")]
    [TestCase("/o:order/o:named instance of schema-element(o:named)")]
    [TestCase("/o:order/o:inline instance of schema-element(o:inline)")]
    [TestCase("/o:order/@o:size instance of schema-attribute(o:size)")]
    [TestCase("/o:order/@o:code instance of schema-attribute(o:code)")]
    [TestCase("/o:order/o:qty instance of element(*, o:small)")]
    public void TheTypesOfTheOtherCompilation_Match(string expression)
    {
        // Act
        string result = Run(expression);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [TestCase("data(/o:order/o:inline) instance of o:small")]
    [TestCase("/o:order/o:named instance of element(*, o:small)")]
    [TestCase("data(/o:order/@o:code) instance of o:small")]
    public void AnUnrelatedType_StillDoesNotMatch(string expression)
    {
        // Act
        string result = Run(expression);

        // Assert
        Assert.That(result, Is.EqualTo("false"));
    }

    [Test]
    public void AValueOfTheOtherCompilation_IsAcceptedAsAnArgument()
    {
        // Arrange
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        XQueryExecutable query = XQueryExecutable.Compile(
            "declare namespace o = 'urn:o'; declare function local:f($x as o:small) { $x + 1 }; local:f(data(/o:order/o:qty))", options);

        // Act
        XdmValue result = query.CreateEvaluator().WithContextItem(Typed()).Evaluate();

        // Assert
        Assert.That(((XdmAtomicValue)result[0]).AsInt64(), Is.EqualTo(4));
    }

    [Test]
    public void AValueOfTheOtherCompilation_MayInitializeATypedVariable()
    {
        // Arrange
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        XQueryExecutable query = XQueryExecutable.Compile(
            "declare namespace o = 'urn:o'; declare variable $x as o:small := data(/o:order/o:qty); $x + 1", options);

        // Act
        XdmValue result = query.CreateEvaluator().WithContextItem(Typed()).Evaluate();

        // Assert
        Assert.That(((XdmAtomicValue)result[0]).AsInt64(), Is.EqualTo(4));
    }
}
