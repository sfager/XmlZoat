using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>validate lax</c> of an element that has neither a declaration nor <c>xsi:type</c> assesses its content (XQuery 1.0 §3.13).</summary>
[TestFixture]
public class LaxContentAssessmentTests
{
    private const string First = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:a' xmlns='urn:a'>
  <xs:element name='n' type='Small'/>
  <xs:attribute name='q' type='xs:integer'/>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType>
</xs:schema>";

    private const string Second = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:b' xmlns='urn:b'>
  <xs:element name='m' type='Flag'/>
  <xs:simpleType name='Flag'><xs:restriction base='xs:boolean'/></xs:simpleType>
</xs:schema>";

    private const string Prolog = "import schema namespace a = 'urn:a'; import schema namespace b = 'urn:b'; ";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(First));
        options.Schemas.Add(SchemaSet.Parse(Second));
        return XQueryExecutable.Compile(Prolog + body, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("let $v := validate lax { <r><a:n>7</a:n></r> } return data($v/a:n) instance of a:Small", "true")]
    [TestCase("let $v := validate lax { <r><x><a:n>7</a:n></x></r> } return data($v/x/a:n) instance of a:Small", "true")]
    [TestCase("let $v := validate lax { <r><a:n>70</a:n></r> } return ($v/a:n instance of element(*, xs:anyType), data($v/a:n) instance of a:Small)", "true false")]
    [TestCase("let $v := validate lax { <r/> } return ($v instance of element(*, xs:anyType), $v instance of element(*, xs:untyped))", "true false")]
    [TestCase("let $v := validate lax { <r a:q='5' p='5'/> } return (data($v/@a:q) instance of xs:integer, data($v/@p) instance of xs:untypedAtomic)", "true true")]
    [TestCase("let $v := validate lax { <r><e xsi:type='a:Small' xmlns:a='urn:a'>3</e></r> } return data($v/e) instance of a:Small", "true")]
    [TestCase("let $v := validate lax { document { <!--c-->, <r><a:n>7</a:n></r> } } return (data($v/r/a:n) instance of a:Small, count($v/comment()))", "true 1")]
    // A tree takes its user types from one schema set: the first that supplies them, whichever that is.
    [TestCase("let $v := validate lax { <r><a:n>7</a:n><b:m>true</b:m></r> } return (data($v/a:n) instance of a:Small, $v/b:m instance of element(*, xs:anyType), data($v/b:m) instance of b:Flag)", "true true false")]
    [TestCase("let $v := validate lax { <r><b:m>true</b:m><a:n>7</a:n></r> } return (data($v/b:m) instance of b:Flag, $v/a:n instance of element(*, xs:anyType), data($v/a:n) instance of a:Small)", "true true false")]
    [TestCase("validate lax { <r k='1'>x<y/><?p q?></r> }", "<r k=\"1\">x<y/><?p q?></r>")]
    public void TheContentIsAssessedWhereADeclarationCoversIt(string body, string expected)
    {
        // Act
        string result = Run(body);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
