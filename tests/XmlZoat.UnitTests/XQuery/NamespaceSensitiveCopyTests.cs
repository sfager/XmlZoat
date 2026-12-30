using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>A node whose type needs a namespace binding cannot be copied without it under construction preserve (XQuery 1.0 §3.7.1.3, XQTY0086).</summary>
[TestFixture]
public class NamespaceSensitiveCopyTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='r'>
    <xs:complexType>
      <xs:sequence>
        <xs:element name='w' minOccurs='0'><xs:complexType><xs:sequence><xs:element name='q' type='xs:QName'/></xs:sequence></xs:complexType></xs:element>
      </xs:sequence>
      <xs:attribute name='a' type='xs:QName'/>
    </xs:complexType>
  </xs:element>
</xs:schema>";

    private const string Preserve = "declare construction preserve; ";
    private const string NoPreserve = "declare copy-namespaces no-preserve, inherit; ";
    private const string Nested = "validate { <r xmlns:p='urn:p'><w><q>p:x</q></w></r> }";
    private const string WithAttribute = "validate { <r xmlns:p='urn:p' a='p:x'/> }";

    private static string Run(string prolog, string body)
    {
        var options = new XQueryOptions();
        options.Schemas.Add(SchemaSet.Parse(Schema));
        return XQueryExecutable.Compile("import schema default element namespace ''; " + prolog + body, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase(Preserve + NoPreserve, "<e>{" + Nested + "}</e>")]
    [TestCase(Preserve + NoPreserve, "<e>{" + WithAttribute + "}</e>")]
    [TestCase(Preserve + NoPreserve, "document { " + Nested + " }")]
    [TestCase(Preserve, "<e>{(" + WithAttribute + ")/@a}</e>")]
    public void ACopyThatLosesTheBinding_IsXQTY0086(string prolog, string body)
    {
        // Act
        XmlZoatException error = Assert.Catch<XmlZoatException>(() => Run(prolog, body))!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XQTY0086"));
    }

    [TestCase(Preserve, "<e>{" + Nested + "}</e>")]
    [TestCase(Preserve, "<e>{" + WithAttribute + "}</e>")]
    [TestCase(NoPreserve, "<e>{" + Nested + "}</e>")]
    [TestCase("", "<e>{(" + WithAttribute + ")/@a}</e>")]
    public void ACopyThatKeepsTheBindingOrDropsTheType_Succeeds(string prolog, string body)
    {
        // Act
        string result = Run(prolog, "exists(" + body + ")");

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }
}
