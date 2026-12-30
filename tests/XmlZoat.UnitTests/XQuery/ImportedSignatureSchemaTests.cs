using System;
using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>XQST0036 (XQuery 1.0 §4.11): a module needs the schema components named by the declarations it refers to in a module it imports.</summary>
[TestFixture]
public class ImportedSignatureSchemaTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'>
  <xs:simpleType name='Size'><xs:restriction base='xs:integer'/></xs:simpleType>
  <xs:element name='e' type='xs:string'/>
  <xs:attribute name='a' type='xs:string'/>
</xs:schema>";

    private const string Library = @"module namespace l = 'urn:lib';
import schema namespace t = 'urn:t';
declare variable $l:size as t:Size := 3;
declare variable $l:plain := 1;
declare function l:size($s as t:Size) { $s };
declare function l:element() as schema-element(t:e)? { () };
declare function l:attribute() as schema-attribute(t:a)* { () };";

    private sealed class Modules : IXQueryModuleResolver
    {
        public IReadOnlyList<XQueryModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
            new[] { new XQueryModuleSource(Library, "file:///lib.xq") };
    }

    private static void Compile(string prolog, string body)
    {
        var options = new XQueryOptions { ModuleResolver = new Modules() };
        options.Schemas.Add(SchemaSet.Parse(Schema));
        XQueryExecutable.Compile(prolog + "import module namespace l = 'urn:lib'; " + body, options);
    }

    [TestCase("$l:size")]
    [TestCase("l:size(1)")]
    [TestCase("l:element()")]
    [TestCase("l:attribute()")]
    public void ReferringToADeclarationWhoseComponentsAreNotImported_RaisesXQST0036(string body)
    {
        // Act
        TestDelegate act = () => Compile(string.Empty, body);

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>().With.Property("ErrorCode").Property("LocalName").EqualTo("XQST0036"));
    }

    [TestCase("", "$l:plain")]
    [TestCase("", "1")]
    [TestCase("import schema namespace t = 'urn:t'; ", "($l:size, l:size($l:size), l:element(), l:attribute())")]
    public void AModuleThatNeedsNothingItLacks_Compiles(string prolog, string body)
    {
        // Act
        TestDelegate act = () => Compile(prolog, body);

        // Assert
        Assert.That(act, Throws.Nothing);
    }
}
