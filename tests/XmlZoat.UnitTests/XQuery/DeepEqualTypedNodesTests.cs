using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>fn:deep-equal</c> over validated nodes (F&amp;O 1.0 §15.3.1).</summary>
[TestFixture]
public class DeepEqualTypedNodesTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='r'><xs:complexType><xs:choice minOccurs='0' maxOccurs='unbounded'>
    <xs:element name='only'><xs:complexType><xs:sequence><xs:element name='k' minOccurs='0'/></xs:sequence></xs:complexType></xs:element>
    <xs:element name='mixed'><xs:complexType mixed='true'><xs:sequence><xs:element name='k' minOccurs='0'/></xs:sequence></xs:complexType></xs:element>
    <xs:element name='empty'><xs:complexType/></xs:element>
    <xs:element name='text'><xs:complexType><xs:simpleContent><xs:extension base='xs:string'/></xs:simpleContent></xs:complexType></xs:element>
    <xs:element name='int' type='xs:integer'/>
    <xs:element name='list'><xs:simpleType><xs:list itemType='xs:integer'/></xs:simpleType></xs:element>
    <xs:element name='union'><xs:simpleType><xs:union memberTypes='xs:integer xs:string'/></xs:simpleType></xs:element>
    <xs:element name='att'><xs:complexType><xs:attribute name='i' type='xs:integer'/><xs:attribute name='s' type='xs:string'/></xs:complexType></xs:element>
  </xs:choice></xs:complexType></xs:element>
</xs:schema>";

    private static string Run(string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        const string prolog = "import schema default element namespace ''; ";
        return XQueryExecutable.Compile(prolog + body, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    // The elements compared are given one name, so that only their types and values differ.
    private static string Compare(string first, string second) =>
        "let $a := (validate { <r>" + first + "</r> })/*, $b := (validate { <r>" + second + "</r> })/* return deep-equal($a, $b)";

    [TestCase("<int>01</int>", "<int>1</int>", "true")]
    [TestCase("<union>01</union>", "<union>1</union>", "true")]
    [TestCase("<union>a</union>", "<union>b</union>", "false")]
    [TestCase("<list>01 2</list>", "<list>1 02</list>", "true")]
    [TestCase("<att i='01'/>", "<att i='1'/>", "true")]
    [TestCase("<att s='01'/>", "<att s='1'/>", "false")]
    [TestCase("<only>{' '}<k/></only>", "<only><k/></only>", "true")]
    [TestCase("<mixed>{' '}<k/></mixed>", "<mixed><k/></mixed>", "false")]
    [TestCase("<empty/>", "<empty/>", "true")]
    public void ElementsOfOneTypeCompareByTheirTypedContent(string first, string second, string expected)
    {
        // Act
        string result = Run(Compare(first, second));

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("let $a := (validate { <r><int>1</int></r> })/int, $b := <int>1</int> return deep-equal($a, $b)", "false")]
    [TestCase("let $a := <int a='1'> x <k/></int>, $b := <int a='1'> x <k/></int> return deep-equal($a, $b)", "true")]
    public void AnUntypedElement_IsEqualOnlyToAnUntypedOne(string body, string expected)
    {
        // Act
        string result = Run(body);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}
