using System;
using System.Collections.Generic;
using System.IO;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>A source tree that a schema validated keeps its type annotations in a stylesheet, unless <c>input-type-annotations="strip"</c> removes them.</summary>
[TestFixture]
public class XsltTypedSourceTests
{
    private const string SchemaText = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:maxInclusive value='10'/></xs:restriction></xs:simpleType>
  <xs:element name='n' type='t:Small'/>
</xs:schema>";

    private const string Source = "<n xmlns='urn:t'>5</n>";

    private static string Style(string attributes, string import) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' " + attributes + ">"
        + import + "<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select='(t:n instance of element(*, xs:integer)), (t:n instance of element(*, xs:untyped))'/></xsl:template></xsl:stylesheet>";

    private static XdmNode ValidatedSource(SchemaSet set)
    {
        SchemaValidationResult result = set.Validate(Source);
        Assert.That(result.IsValid, Is.True);
        return result.Document!;
    }

    [TestCase("s", "1")]
    [TestCase("c", "1")]
    [TestCase("m", "0")]
    public void StripSpace_LeavesTheWhitespaceOfSimpleContent(string element, string expected)
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(@"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>
  <xs:element name='w'><xs:complexType><xs:sequence>
    <xs:element name='s' type='xs:string'/>
    <xs:element name='c'><xs:complexType><xs:simpleContent><xs:extension base='xs:string'/></xs:simpleContent></xs:complexType></xs:element>
    <xs:element name='m'><xs:complexType mixed='true'/></xs:element>
  </xs:sequence></xs:complexType></xs:element>
</xs:schema>");
        SchemaValidationResult validated = set.Validate("<w><s>  </s><c>  </c><m>  </m></w>");
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:strip-space elements='*'/><xsl:output method='text'/>"
            + "<xsl:template match='/'><xsl:value-of select='count(w/" + element + "/text())'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = XsltExecutable.Compile(style).CreateTransformer().TransformToString(validated.Document!);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void AValidatedSource_KeepsItsTypeAnnotations()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(SchemaText);
        var options = new XsltOptions();
        options.Schemas.Add(set);
        XsltExecutable executable = XsltExecutable.Compile(Style(string.Empty, "<xsl:import-schema namespace='urn:t'/>"), options);

        // Act
        string result = executable.CreateTransformer().TransformToString(ValidatedSource(set));

        // Assert
        Assert.That(result, Is.EqualTo("true false"));
    }

    [Test]
    public void InputTypeAnnotationsStrip_RemovesTheAnnotationsOfTheSource()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(SchemaText);
        var options = new XsltOptions();
        options.Schemas.Add(set);
        XsltExecutable executable = XsltExecutable.Compile(Style("input-type-annotations='strip'", "<xsl:import-schema namespace='urn:t'/>"), options);

        // Act
        string result = executable.CreateTransformer().TransformToString(ValidatedSource(set));

        // Assert
        Assert.That(result, Is.EqualTo("false true"));
    }

    [Test]
    public void AValidatedSource_KeepsItsTypeAnnotationsWhenWhitespaceIsStripped()
    {
        // Arrange: a source with a whitespace-only text node, which strip-space makes the transformer copy.
        SchemaSet set = SchemaSet.Parse(@"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Small'><xs:restriction base='xs:integer'><xs:maxInclusive value='10'/></xs:restriction></xs:simpleType>
  <xs:element name='w'><xs:complexType mixed='true'><xs:sequence><xs:element name='n' type='t:Small'/></xs:sequence></xs:complexType></xs:element>
</xs:schema>");
        SchemaValidationResult validated = set.Validate("<w xmlns='urn:t'> <n>5</n> </w>");
        var options = new XsltOptions();
        options.Schemas.Add(set);
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t'>"
            + "<xsl:import-schema namespace='urn:t'/><xsl:strip-space elements='*'/><xsl:output method='text'/>"
            + "<xsl:template match='/'><xsl:value-of select='t:w/t:n instance of element(*, t:Small)'/></xsl:template></xsl:stylesheet>";
        XsltExecutable executable = XsltExecutable.Compile(style, options);

        // Act
        string result = executable.CreateTransformer().TransformToString(validated.Document!);

        // Assert
        Assert.That(validated.IsValid, Is.True);
        Assert.That(result, Is.EqualTo("true"));
    }
    [Test]
    public void ASchemaLocation_IsServedByAHostSetCompiledFromTheSameDocument()
    {
        // Arrange: the types of the validated source and those of the stylesheet come from one set, so they match.
        string directory = Path.Combine(Path.GetTempPath(), "xmlzoat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "small.xsd");
            File.WriteAllText(path, SchemaText);
            var resolver = new FileSystemResourceResolver(directory);
            SchemaSet set = SchemaSet.Compile(new[] { path }, resolver);
            var options = new XsltOptions { Resolver = resolver, BaseUri = new Uri(Path.Combine(directory, "main.xsl")).AbsoluteUri };
            options.Schemas.Add(set);
            string style = Style(string.Empty, "<xsl:import-schema schema-location='small.xsd'/>").Replace("xs:integer)), (t:n instance of element(*, xs:untyped))", "t:Small)), (t:n instance of element(*, xs:untyped))");
            XsltExecutable executable = XsltExecutable.Compile(style, options);

            // Act
            string result = executable.CreateTransformer().TransformToString(ValidatedSource(set));

            // Assert
            Assert.That(result, Is.EqualTo("true false"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
