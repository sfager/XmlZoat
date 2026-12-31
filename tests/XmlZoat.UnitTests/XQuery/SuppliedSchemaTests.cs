using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>The schemas the host supplies are in scope whether or not the query imports them (XQuery 1.0 Appendix C.1).</summary>
[TestFixture]
public class SuppliedSchemaTests
{
    private const string First = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:a' xmlns='urn:a'>
  <xs:element name='n' type='xs:integer'/>
  <xs:simpleType name='small'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
  <xs:complexType name='box'><xs:sequence><xs:element ref='n'/></xs:sequence></xs:complexType>
</xs:schema>";

    private const string Second = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:b'>
  <xs:element name='m' type='xs:boolean'/>
</xs:schema>";

    private static string Run(string query, string? module = null)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(First));
        options.Schemas.Add(SchemaSet.Parse(Second));
        if (module is not null)
        {
            options.ModuleResolver = new OneModule(module);
        }

        return XQueryExecutable.Compile("declare namespace a = 'urn:a'; declare namespace b = 'urn:b'; " + query, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("data(validate { <a:n>7</a:n> }) instance of xs:integer")]
    [TestCase("data(validate lax { <a:n>7</a:n> }) instance of xs:integer")]
    [TestCase("data((validate lax { <r><a:n>7</a:n></r> })/a:n) instance of xs:integer")]
    [TestCase("data((validate lax { <r xmlns:a='urn:a' xsi:type='a:box'><a:n>7</a:n></r> })/a:n) instance of xs:integer")]
    [TestCase("data(validate { <b:m>true</b:m> }) instance of xs:boolean")]
    public void WithoutAnImport_TheSuppliedSchemasApply(string query)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [TestCase("validate lax { <r xmlns:a='urn:a' xsi:type='a:box'><a:n>x</a:n></r> }", "XQDY0027")]
    [TestCase("validate lax { <a:w><r xsi:type='a:box'><a:n>7</a:n></r></a:w>/r }", "XQDY0027")]
    [TestCase("validate { <a:n>x</a:n> }", "XQDY0027")]
    [TestCase("<a:n>7</a:n> instance of schema-element(a:other)", "XPST0008")]
    [TestCase("<a:n>7</a:n> instance of element(*, a:other)", "XPST0008")]
    [TestCase("declare function a:small($x) { $x }; 1", "XQST0034")]
    public void AnInvalidNodeOrATypeName_IsAnError(string query, string code)
    {
        // Act
        XmlZoatException error = Assert.Catch<XmlZoatException>(() => Run(query))!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [TestCase("validate { <a:n>7</a:n> } instance of schema-element(a:n)")]
    [TestCase("validate { <a:n>7</a:n> } instance of element(a:n, xs:integer)")]
    [TestCase("validate lax { <r xmlns:a='urn:a' xsi:type='a:box'><a:n>7</a:n></r> } instance of element(*, a:box)")]
    [TestCase("('5' cast as a:small) instance of a:small")]
    [TestCase("a:small('5') instance of a:small")]
    public void WithoutAnImport_TheTypesAndDeclarationsAreInScope(string query)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void AnImportedSchema_IsNotTriedTwice()
    {
        // Act
        string result = Run("import schema namespace one = 'urn:a'; (data(validate { <one:n>7</one:n> }) instance of xs:integer, data(validate { <b:m>true</b:m> }) instance of xs:boolean)");

        // Assert
        Assert.That(result, Is.EqualTo("true true"));
    }

    [Test]
    public void ALibraryModule_SeesTheSuppliedSchemas()
    {
        // Arrange
        const string module = "module namespace l = 'urn:l'; declare function l:f() { data(validate { <n xmlns='urn:a'>7</n> }) instance of xs:integer };";

        // Act
        string result = Run("import module namespace l = 'urn:l' at 'l.xq'; l:f()", module);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    private sealed class OneModule : IXQueryModuleResolver
    {
        private readonly string _text;

        public OneModule(string text) => _text = text;

        public IReadOnlyList<XQueryModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
            new[] { new XQueryModuleSource(_text, baseUri) };
    }
}
