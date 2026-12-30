using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>A validated node keeps the base URI of the operand, which the Infoset carries (XDM 1.0 §6.1.5, §6.2.5) and construction from the PSVI gives back (§6.1.4, §6.2.4), and has no document URI.</summary>
[TestFixture]
public class ValidatedBaseUriTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='r'><xs:complexType><xs:sequence><xs:element ref='e' minOccurs='0'/></xs:sequence><xs:anyAttribute processContents='skip'/></xs:complexType></xs:element>
  <xs:element name='e' type='xs:string'/>
</xs:schema>";

    private static string Run(string query)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        string prolog = "declare base-uri 'http://example.org/q/'; import schema default element namespace ''; ";
        return XQueryExecutable.Compile(prolog + query, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("validate { document { <r/> } }")]
    [TestCase("validate lax { document { <u/> } }")]
    public void AValidatedDocument_KeepsTheBaseUriAndHasNoDocumentUri(string expression)
    {
        // Act
        string result = Run("let $d := " + expression + " return (base-uri($d), base-uri($d/*), empty(document-uri($d)))");

        // Assert
        Assert.That(result, Is.EqualTo("http://example.org/q/ http://example.org/q/ true"));
    }

    [TestCase("validate { <r/> }", "http://example.org/q/")]
    [TestCase("validate { <r xml:base='sub/'/> }", "http://example.org/q/sub/")]
    [TestCase("validate { <r xml:base='sub/'><e/></r>/e }", "http://example.org/q/sub/")]
    [TestCase("validate lax { <u xml:base='sub/'/> }", "http://example.org/q/sub/")]
    public void AValidatedElement_KeepsTheBaseUriOfTheOperand(string expression, string expected)
    {
        // Act
        string result = Run("base-uri(" + expression + ")");

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
