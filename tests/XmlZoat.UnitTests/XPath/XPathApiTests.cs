using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using XmlZoat.XPath;

namespace XmlZoat.UnitTests.XPath;

/// <summary>The public XPath 2.0 API: compile once, evaluate many times, with and without schemas.</summary>
[TestFixture]
public class XPathApiTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:o' xmlns='urn:o' elementFormDefault='qualified'>
  <xs:simpleType name='small'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
  <xs:element name='order'><xs:complexType><xs:sequence><xs:element name='qty' type='small' maxOccurs='unbounded'/></xs:sequence>
    <xs:attribute ref='placed'/></xs:complexType></xs:element>
  <xs:attribute name='placed' type='xs:date'/>
</xs:schema>";

    private const string Order = "<order xmlns='urn:o' xmlns:o='urn:o' o:placed='2026-01-31'><qty>3</qty><qty>5</qty></order>";

    private static readonly SchemaSet Compiled = SchemaSet.Parse(Schema);

    private sealed class OneDocument : IResourceResolver
    {
        public Stream? Open(ResourceRequest request) =>
            request.AbsoluteUri == "http://example.test/d.xml" ? new MemoryStream(Encoding.UTF8.GetBytes("<d>7</d>")) : null;
    }

    private static XPathOptions WithSchema()
    {
        var options = new XPathOptions();
        options.Namespaces["o"] = "urn:o";
        options.Schemas.Add(Compiled);
        return options;
    }

    private static XdmNode Typed() => Compiled.Validate(Order).Document!;

    private static string Single(XdmValue value) => value.Count == 1 && value[0] is XdmAtomicValue atomic ? atomic.AsString() : "count " + value.Count;

    [Test]
    public void Evaluate_WithoutOptions_IsXPath20()
    {
        // Arrange
        XPathExecutable xpath = XPathExecutable.Compile("for $i in 1 to 3 return $i * 2");

        // Act
        XdmValue result = xpath.CreateEvaluator().Evaluate();

        // Assert
        Assert.That(result.Count, Is.EqualTo(3));
        Assert.That(((XdmAtomicValue)result[2]).AsInt64(), Is.EqualTo(6));
    }

    [Test]
    public void ContextItemAndVariables_AreSuppliedPerEvaluator()
    {
        // Arrange
        var name = new XdmQName(string.Empty, "min");
        var options = new XPathOptions();
        options.Variables.Add(name);
        XPathExecutable xpath = XPathExecutable.Compile("count(//q[. >= $min])", options);
        XdmNode document = XdmDocument.Parse("<r><q>1</q><q>5</q><q>9</q></r>");
        XdmValue five = XPathExecutable.Compile("5").CreateEvaluator().Evaluate();
        XdmValue nine = XPathExecutable.Compile("9").CreateEvaluator().Evaluate();

        // Act
        XdmValue first = xpath.CreateEvaluator().WithContextItem(document).WithVariable(name, five).Evaluate();
        XdmValue second = xpath.CreateEvaluator().WithContextItem(document).WithVariable(name, nine).Evaluate();

        // Assert
        Assert.That(((XdmAtomicValue)first[0]).AsInt64(), Is.EqualTo(2));
        Assert.That(((XdmAtomicValue)second[0]).AsInt64(), Is.EqualTo(1));
    }

    [TestCase("data(/o:order/o:qty[1]) instance of o:small")]
    [TestCase("data(/o:order/o:qty[1]) instance of xs:integer")]
    [TestCase("sum(/o:order/o:qty) eq 8")]
    [TestCase("/o:order instance of schema-element(o:order)")]
    [TestCase("/o:order/@o:placed instance of schema-attribute(o:placed)")]
    [TestCase("data(/o:order/@o:placed) instance of xs:date")]
    [TestCase("/o:order/o:qty[1] instance of element(*, o:small)")]
    [TestCase("('4' cast as o:small) instance of o:small")]
    [TestCase("o:small('4') instance of o:small")]
    public void TypedInput_IsSeenWithItsSchemaTypes(string expression)
    {
        // Arrange
        XPathExecutable xpath = XPathExecutable.Compile(expression, WithSchema());

        // Act
        XdmValue result = xpath.CreateEvaluator().WithContextItem(Typed()).Evaluate();

        // Assert
        Assert.That(Single(result), Is.EqualTo("true"));
    }

    [Test]
    public void TheSchemas_DoNotValidateTheContextItem()
    {
        // Arrange
        XPathExecutable xpath = XPathExecutable.Compile("/o:order instance of schema-element(o:order)", WithSchema());

        // Act
        XdmValue result = xpath.CreateEvaluator().WithContextItem(XdmDocument.Parse(Order)).Evaluate();

        // Assert
        Assert.That(Single(result), Is.EqualTo("false"));
    }

    [Test]
    public void DefaultElementNamespace_AppliesToElementAndTypeNames()
    {
        // Arrange
        XPathOptions options = WithSchema();
        options.DefaultElementNamespace = "urn:o";
        XPathExecutable xpath = XPathExecutable.Compile("sum(/order/qty) + ('1' cast as small)", options);

        // Act
        XdmValue result = xpath.CreateEvaluator().WithContextItem(Typed()).Evaluate();

        // Assert
        Assert.That(((XdmAtomicValue)result[0]).AsInt64(), Is.EqualTo(9));
    }

    [TestCase("1 +", "XPST0003")]
    [TestCase("'4' cast as o:small", "XPST0051")]
    [TestCase("1 instance of schema-element(o:order)", "XPST0008")]
    [TestCase("$undeclared", "XPST0008")]
    [TestCase("validate { 1 }", "XPST0003")]
    public void AStaticError_IsRaisedByCompile(string expression, string code)
    {
        // Arrange
        var options = new XPathOptions();
        options.Namespaces["o"] = "urn:o";

        // Act
        XmlZoatStaticException error = Assert.Throws<XmlZoatStaticException>(() => XPathExecutable.Compile(expression, options))!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [TestCase(".", "XPDY0002")]
    [TestCase("$v", "XPDY0002")]
    [TestCase("'12' cast as o:small", "FORG0001")]
    [TestCase("doc('http://example.test/d.xml')", "FODC0002")]
    public void ADynamicError_IsRaisedByEvaluate(string expression, string code)
    {
        // Arrange
        XPathOptions options = WithSchema();
        options.Variables.Add(new XdmQName(string.Empty, "v"));
        XPathExecutable xpath = XPathExecutable.Compile(expression, options);
        XPathEvaluator evaluator = xpath.CreateEvaluator();
        if (expression != "$v")
        {
            evaluator.WithVariable(new XdmQName(string.Empty, "v"), XPathExecutable.Compile("1").CreateEvaluator().Evaluate());
        }

        // Act
        XmlZoatException error = Assert.Catch<XmlZoatException>(() => evaluator.Evaluate())!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Doc_ReadsThroughTheResolver()
    {
        // Arrange
        var options = new XPathOptions { Resolver = new OneDocument(), BaseUri = "http://example.test/" };
        XPathExecutable xpath = XPathExecutable.Compile("string(doc('d.xml'))", options);

        // Act
        XdmValue result = xpath.CreateEvaluator().Evaluate();

        // Assert
        Assert.That(Single(result), Is.EqualTo("7"));
    }

    [Test]
    public void Misuse_IsAnArgumentError()
    {
        // Arrange
        var emptyPrefix = new XPathOptions();
        emptyPrefix.Namespaces[string.Empty] = "urn:o";
        XPathEvaluator evaluator = XPathExecutable.Compile("1").CreateEvaluator();
        XdmValue value = evaluator.Evaluate();

        // Act
        TestDelegate compile = () => XPathExecutable.Compile("1", emptyPrefix);
        TestDelegate supply = () => evaluator.WithVariable(new XdmQName(string.Empty, "n"), value);

        // Assert
        Assert.Throws<ArgumentException>(compile);
        Assert.Throws<ArgumentException>(supply);
    }

    [Test]
    public void Evaluate_Cancelled_Throws()
    {
        // Arrange
        XPathEvaluator evaluator = XPathExecutable.Compile("1").CreateEvaluator();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        // Act
        TestDelegate act = () => evaluator.Evaluate(cancelled.Token);

        // Assert
        Assert.Throws<OperationCanceledException>(act);
    }
}
