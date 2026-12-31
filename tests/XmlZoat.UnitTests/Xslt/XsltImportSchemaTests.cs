using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary><c>xsl:import-schema</c> puts the types and declarations of a schema in scope for the whole stylesheet.</summary>
[TestFixture]
public class XsltImportSchemaTests
{
    private const string SchemaText = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:minInclusive value='1'/><xs:maxInclusive value='10'/></xs:restriction></xs:simpleType>
  <xs:element name='box' type='t:Small'/>
</xs:schema>";

    private static string Style(string import, string body) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' exclude-result-prefixes='t xs'>"
        + import + "<xsl:output method='text'/><xsl:template match='/'>" + body + "</xsl:template></xsl:stylesheet>";

    private static string Run(string stylesheet, XsltOptions? options = null) =>
        XsltExecutable.Compile(stylesheet, options).CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"));

    private static string ErrorOf(string stylesheet, XsltOptions? options = null) =>
        Assert.Catch<XmlZoatException>(() => Run(stylesheet, options))!.ErrorCode.LocalName;

    [TestCase("'50' castable as t:Size", "false")]
    [TestCase("'5' castable as t:Size", "true")]
    public void TwoImportsOfOneNamespace_UseTheOneOfHigherPrecedence(string select, string expected)
    {
        // Arrange
        var options = TwoModules();
        string style = Style("<xsl:import href='low.xsl'/><xsl:import-schema namespace='urn:t' schema-location='high.xsd'/>", "<xsl:value-of select=\"" + select + "\"/>");

        // Act
        string result = Run(style, options);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void AComponentOfADeclarationOfLowerPrecedence_IsNotInScope()
    {
        // Arrange
        var options = TwoModules();
        string style = Style("<xsl:import href='low.xsl'/><xsl:import-schema namespace='urn:t' schema-location='high.xsd'/>", "<xsl:value-of select=\"'x' castable as t:OnlyLow\"/>");

        // Act and Assert
        Assert.That(ErrorOf(style, options), Is.EqualTo("XPST0051"));
    }

    [Test]
    public void ADeclarationLeftUnused_IsStillChecked()
    {
        // Arrange
        var options = TwoModules("<xsl:import-schema namespace='urn:t' schema-location='low.xsd'><xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'/></xsl:import-schema>");
        string style = Style("<xsl:import href='low.xsl'/><xsl:import-schema namespace='urn:t' schema-location='high.xsd'/>", "x");

        // Act and Assert
        Assert.That(ErrorOf(style, options), Is.EqualTo("XTSE0215"));
    }

    [Test]
    public void DeclarationsWithOnlyALocation_AreBothUsed()
    {
        // Arrange
        var options = TwoModules("<xsl:import-schema schema-location='other.xsd'/>");
        string style = Style("<xsl:import href='low.xsl'/><xsl:import-schema schema-location='high.xsd'/>", "<xsl:value-of xmlns:o='urn:o' select=\"'5' castable as t:Size and 'x' castable as o:Name\"/>");

        // Act
        string result = Run(style, options);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [TestCase("http://example.org/s/main.xsd")]
    [TestCase("main.xsd")]
    public void ALocationThatIsNotAFile_IsReadThroughTheResolver(string location)
    {
        // Arrange
        var resolver = new MapResolver();
        resolver.Documents["http://example.org/s/main.xsd"] = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:include schemaLocation='part.xsd'/></xs:schema>";
        resolver.Documents["http://example.org/s/part.xsd"] = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'><xs:simpleType name='Part'><xs:restriction base='xs:integer'/></xs:simpleType></xs:schema>";
        var options = new XsltOptions { Resolver = resolver, BaseUri = "http://example.org/s/main.xsl" };
        options.Schemas.Add(SchemaSet.Parse(SchemaText.Replace("urn:t", "urn:other")));
        string style = Style("<xsl:import-schema namespace='urn:t' schema-location='" + location + "'/>", "<xsl:value-of select=\"'5' castable as t:Part\"/>");

        // Act
        string result = Run(style, options);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void ALocationTheResolverCannotOpen_IsXtse0220()
    {
        // Arrange
        var options = new XsltOptions { Resolver = new MapResolver() };
        string style = Style("<xsl:import-schema namespace='urn:t' schema-location='http://example.org/missing.xsd'/>", "x");

        // Act and Assert
        Assert.That(ErrorOf(style, options), Is.EqualTo("XTSE0220"));
    }

    [Test]
    public void ARemoteDocumentThatIsNotWellFormed_IsXtse0220()
    {
        // Arrange
        var resolver = new MapResolver();
        resolver.Documents["http://example.org/bad.xsd"] = "<html><body>not found";
        string style = Style("<xsl:import-schema namespace='urn:t' schema-location='http://example.org/bad.xsd'/>", "x");

        // Act and Assert
        Assert.That(ErrorOf(style, new XsltOptions { Resolver = resolver }), Is.EqualTo("XTSE0220"));
    }

    private static XsltOptions TwoModules(string low = "<xsl:import-schema namespace='urn:t' schema-location='low.xsd'/>")
    {
        const string Open = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t'>";
        var resolver = new MapResolver();
        var main = new Uri(Path.Combine(Path.GetTempPath(), "xzprecedence", "main.xsl"));
        string At(string name) => new Uri(main, name).AbsoluteUri;
        resolver.Documents[At("low.xsl")] = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>"
            + low + "</xsl:stylesheet>";
        resolver.Documents[At("other.xsd")] = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:o'><xs:simpleType name='Name'><xs:restriction base='xs:string'/></xs:simpleType></xs:schema>";
        resolver.Documents[At("high.xsd")] = Open
            + "<xs:simpleType name='Size'><xs:restriction base='xs:integer'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType></xs:schema>";
        resolver.Documents[At("low.xsd")] = Open
            + "<xs:simpleType name='Size'><xs:restriction base='xs:integer'><xs:maxInclusive value='99'/></xs:restriction></xs:simpleType>"
            + "<xs:simpleType name='OnlyLow'><xs:restriction base='xs:string'/></xs:simpleType></xs:schema>";
        return new XsltOptions { Resolver = resolver, BaseUri = main.AbsoluteUri };
    }

    private sealed class MapResolver : IResourceResolver
    {
        public Dictionary<string, string> Documents { get; } = new();

        public Stream? Open(ResourceRequest request) =>
            Documents.TryGetValue(request.AbsoluteUri, out string? text) ? new MemoryStream(Encoding.UTF8.GetBytes(text)) : null;
    }

    [Test]
    public void AnInlineSchema_PutsItsTypesInScope()
    {
        // Arrange
        string style = Style("<xsl:import-schema namespace='urn:t'>" + SchemaText + "</xsl:import-schema>", "<xsl:value-of select='(5 cast as t:Small) instance of t:Small'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void AFacetOfAnImportedType_IsCheckedByACast()
    {
        // Arrange
        string style = Style("<xsl:import-schema>" + SchemaText + "</xsl:import-schema>", "<xsl:value-of select='500 cast as t:Small'/>");

        // Act and Assert
        Assert.That(ErrorOf(style), Is.EqualTo("FORG0001"));
    }

    [Test]
    public void AHostSchema_IsFoundByNamespace()
    {
        // Arrange
        var options = new XsltOptions();
        options.Schemas.Add(SchemaSet.Parse(SchemaText));
        string style = Style("<xsl:import-schema namespace='urn:t'/>", "<xsl:variable name='v' as='t:Small' select='t:Small(\"7\")'/><xsl:value-of select='$v + 1'/>");

        // Act
        string result = Run(style, options);

        // Assert
        Assert.That(result, Is.EqualTo("8"));
    }

    [Test]
    public void ADeclarationWithALocationNoSchemaServes_IsXtse0220()
    {
        // Arrange
        string style = Style("<xsl:import-schema namespace='urn:missing' schema-location='missing.xsd'/>", "x");

        // Act and Assert
        Assert.That(ErrorOf(style), Is.EqualTo("XTSE0220"));
    }

    [Test]
    public void AChildWithSchemaLocation_IsXtse0215()
    {
        // Arrange
        string style = Style("<xsl:import-schema schema-location='s.xsd'>" + SchemaText + "</xsl:import-schema>", "x");

        // Act and Assert
        Assert.That(ErrorOf(style), Is.EqualTo("XTSE0215"));
    }

    [Test]
    public void ATypeOfASchemaThatWasNotImported_IsStillAnError()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:value-of select='5 cast as t:Small'/>");

        // Act and Assert
        Assert.That(ErrorOf(style), Is.EqualTo("XPST0051"));
    }
}
