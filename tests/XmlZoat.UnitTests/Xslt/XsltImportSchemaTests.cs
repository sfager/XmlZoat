using System.Collections.Generic;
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
