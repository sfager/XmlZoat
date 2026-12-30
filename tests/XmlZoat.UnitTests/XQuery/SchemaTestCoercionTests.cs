using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>A <c>schema-element</c> or <c>schema-attribute</c> type is checked at run time wherever a value is required to have it (XQuery 1.0 §2.5.4.4, §2.5.4.6).</summary>
[TestFixture]
public class SchemaTestCoercionTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='n' type='xs:integer'/>
  <xs:attribute name='a' type='xs:integer'/>
</xs:schema>";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile("import schema default element namespace ''; " + body, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("declare function local:f() as schema-element(n) { <n>1</n> }; local:f()", "XPTY0004")]
    [TestCase("declare function local:f($e as schema-element(n)) { 1 }; local:f(<n>1</n>)", "XPTY0004")]
    [TestCase("declare variable $v as schema-element(n) := <n>1</n>; $v", "XPTY0004")]
    [TestCase("<n>1</n> treat as schema-element(n)", "XPDY0050")]
    [TestCase("declare function local:f($a as schema-attribute(a)) { 1 }; local:f(attribute a { '1' })", "XPTY0004")]
    public void AnUnvalidatedNode_IsNotAnInstance(string body, string code)
    {
        // Act
        XmlZoatException error = Assert.Catch<XmlZoatException>(() => Run(body))!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [TestCase("declare function local:f() as schema-element(n) { validate { <n>1</n> } }; data(local:f())")]
    [TestCase("declare function local:f($e as schema-element(n)) as schema-element(n) { $e }; data(local:f(validate { <n>1</n> }))")]
    public void AValidatedNode_Passes(string body)
    {
        // Act
        string result = Run(body);

        // Assert
        Assert.That(result, Is.EqualTo("1"));
    }
}
