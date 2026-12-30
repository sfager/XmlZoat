using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>validate</c> and extension expressions are value expressions, not path steps (XQuery 1.0 A.1, <c>ValueExpr</c>).</summary>
[TestFixture]
public class ValueExpressionGrammarTests
{
    private static string Run(string query) =>
        XQueryExecutable.Compile(query).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

    [TestCase("validate lax { <a/> }/b")]
    [TestCase("validate lax { <a/> }[1]")]
    [TestCase("<a/>/validate lax { . }")]
    [TestCase("(# Q:p #) { <a/> }/b")]
    [TestCase("<a/>/(# Q:p #) { . }")]
    public void APathOrPredicateAroundOne_IsASyntaxError(string query)
    {
        // Act
        TestDelegate act = () => Run("declare namespace Q = 'urn:q'; " + query);

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>().With.Property("ErrorCode").Property("LocalName").EqualTo("XPST0003"));
    }

    [TestCase("(validate lax { <a><b/></a> })/b", "<b/>")]
    [TestCase("- (# Q:p #) { 2 }", "-2")]
    [TestCase("<r><validate/></r>/validate", "<validate/>")]
    public void TheFormsTheGrammarAllows_StillParse(string query, string expected)
    {
        // Act
        string result = Run("declare namespace Q = 'urn:q'; " + query);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
