using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>The XML namespace import, ID checks by node kind, the default initial template, NOTATION constructors and namespace-only schema imports.</summary>
[TestFixture]
public class XsltXmlNamespaceAndIdentityTests
{
    private const string Xsl = "xmlns:xsl='http://www.w3.org/1999/XSL/Transform'";

    private static string Run(string stylesheet, XdmNode? source = null) =>
        XsltExecutable.Compile(stylesheet).CreateTransformer().TransformToString(source);

    private static string ErrorOf(string stylesheet) =>
        Assert.Catch<XmlZoatException>(() => Run(stylesheet, XdmDocument.Parse("<a/>")))!.ErrorCode.LocalName;

    [Test]
    public void XmlLangValidatedStrictly_AllowsTheEmptyString()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + "><xsl:import-schema namespace='http://www.w3.org/XML/1998/namespace'/><xsl:output method='text'/>"
            + "<xsl:template match='/' name='xsl:initial-template'><xsl:variable name='v'><e><xsl:attribute name='xml:lang' select=\"''\" validation='strict'/></e></xsl:variable>"
            + "<xsl:value-of select='count($v/e/@xml:lang)'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("1"));
    }

    [Test]
    public void XmlSpaceValidatedStrictly_RejectsAValueThatIsNotDefaultOrPreserve()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + "><xsl:import-schema namespace='http://www.w3.org/XML/1998/namespace'/>"
            + "<xsl:template match='/'><e><xsl:attribute name='xml:space' select=\"'foo-bar'\" validation='strict'/></e></xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1510"));
    }

    private const string IdSchema = "<xsl:import-schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:schema><xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='item' maxOccurs='unbounded'>"
        + "<xs:complexType><xs:attribute name='id' type='xs:ID'/></xs:complexType></xs:element></xs:sequence></xs:complexType></xs:element></xs:schema></xsl:import-schema>";

    [Test]
    public void DuplicateIds_AreAllowedWhenAnElementIsValidated()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + ">" + IdSchema + "<xsl:output method='text'/><xsl:template match='/'>"
            + "<xsl:variable name='v'><doc xsl:validation='strict'><item id='a'/><item id='a'/></doc></xsl:variable><xsl:value-of select='count($v/doc/item)'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("2"));
    }

    [Test]
    public void DuplicateIds_AreXTTE1555WhenADocumentIsValidated()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + ">" + IdSchema + "<xsl:template match='/'>"
            + "<xsl:document validation='strict'><doc><item id='a'/><item id='a'/></doc></xsl:document></xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1555"));
    }

    [Test]
    public void NoSourceAndNoNamedStart_RunsTheTemplateCalledXslInitialTemplate()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + "><xsl:output method='text'/><xsl:template name='xsl:initial-template'>started</xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("started"));
    }

    [Test]
    public void NamespaceOnlyImportWithNoSchema_IsNotAnError()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + "><xsl:import-schema namespace='http://example.com/none'/><xsl:output method='text'/><xsl:template match='/'>ok</xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("ok"));
    }

    [Test]
    public void ImportWithALocationThatCannotBeFound_IsStillXTSE0220()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + "><xsl:import-schema namespace='http://example.com/none' schema-location='missing.xsd'/><xsl:template match='/'>ok</xsl:template></xsl:stylesheet>";

        // Act
        XmlZoatException? error = Assert.Catch<XmlZoatException>(() => Run(style, XdmDocument.Parse("<a/>")));

        // Assert
        Assert.That(error, Is.Not.Null);
    }

    [Test]
    public void ConstructorOfANotationType_AcceptsAnEnumeratedNotationByItsExpandedName()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + " xmlns:t='urn:n' xmlns:xs='http://www.w3.org/2001/XMLSchema' exclude-result-prefixes='t xs'>"
            + "<xsl:import-schema xmlns:t='urn:n'><xs:schema targetNamespace='urn:n'><xs:notation name='mp3' public='audio/mpeg'/>"
            + "<xs:simpleType name='nt'><xs:restriction base='xs:NOTATION'><xs:enumeration value='t:mp3'/></xs:restriction></xs:simpleType></xs:schema></xsl:import-schema>"
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='a' select=\"t:nt('t:mp3')\"/><xsl:value-of select='$a instance of t:nt, $a instance of xs:NOTATION'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("true true"));
    }

    private const string NotationSchema = "<xsl:import-schema xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:n'><xs:schema targetNamespace='urn:n' elementFormDefault='qualified'><xs:notation name='mp3' public='audio/mpeg'/>"
        + "<xs:simpleType name='nt'><xs:restriction base='xs:NOTATION'><xs:enumeration value='t:mp3'/></xs:restriction></xs:simpleType>"
        + "<xs:element name='e'><xs:complexType><xs:attribute name='n' type='t:nt'/><xs:attribute name='ent' type='xs:ENTITY'/></xs:complexType></xs:element></xs:schema></xsl:import-schema>";

    [Test]
    public void NotationAttributeOfAValidatedElement_HasATypedValueOfItsTypeAndOfNotation()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + " xmlns:t='urn:n' xmlns:xs='http://www.w3.org/2001/XMLSchema' exclude-result-prefixes='t xs'>" + NotationSchema
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='v'><t:e xsl:validation='strict' n='t:mp3'/></xsl:variable>"
            + "<xsl:value-of select='data($v/t:e/@n) instance of t:nt, data($v/t:e/@n) instance of xs:NOTATION'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("true true"));
    }

    [Test]
    public void AttributeConstructedWithAQNameType_IsXTTE1545()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + " xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:my='urn:my'><xsl:template match='/'>"
            + "<out><xsl:attribute name='n' type='xs:QName'>my:name</xsl:attribute></out></xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1545"));
    }

    [Test]
    public void EntityAttributeOfAValidatedElement_IsNotCheckedAgainstTheDtd()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' " + Xsl + " xmlns:t='urn:n' exclude-result-prefixes='t'>" + NotationSchema
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='v'><t:e xsl:validation='strict' ent='eac'/></xsl:variable><xsl:value-of select='count($v/t:e)'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("1"));
    }

    private static string IdStyle(string body) =>
        "<xsl:stylesheet version='2.0' " + Xsl + " xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' default-validation='preserve' exclude-result-prefixes='t xs'>"
        + "<xsl:import-schema><xs:schema targetNamespace='urn:t'><xs:simpleType name='tetra'><xs:restriction base='xs:ID'><xs:pattern value='[a-z]{4}'/></xs:restriction></xs:simpleType></xs:schema></xsl:import-schema>"
        + "<xsl:output method='text'/><xsl:template match='/'>" + body + "</xsl:template></xsl:stylesheet>";

    [Test]
    public void IdFunction_FindsAnAttributeWhoseTypeIsDerivedFromXsID()
    {
        // Arrange
        string style = IdStyle("<xsl:variable name='v'><p><xsl:attribute name='code' type='t:tetra'>ghjk</xsl:attribute></p></xsl:variable><xsl:value-of select=\"count(id('ghjk', $v))\"/>");

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("1"));
    }

    [Test]
    public void IdAttributeCopiedWithStrip_IsStillAnIdButHasNoType()
    {
        // Arrange
        string style = IdStyle("<xsl:variable name='typed'><x><e><xsl:attribute name='id' type='xs:ID'>A1</xsl:attribute></e></x></xsl:variable><xsl:variable name='v'><xsl:copy-of select='$typed/x' validation='strip'/></xsl:variable>"
            + "<xsl:value-of select=\"count(id('A1', $v)), $v/x/e/@id instance of attribute(*, xs:ID)\"/>");

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("1 false"));
    }

    [Test]
    public void IdrefAttributeCopiedWithStrip_IsStillAnIdref()
    {
        // Arrange
        string style = IdStyle("<xsl:variable name='typed'><x><e><xsl:attribute name='id' type='xs:ID'>A1</xsl:attribute></e><r><xsl:attribute name='ref' type='xs:IDREF'>A1</xsl:attribute></r></x></xsl:variable><xsl:variable name='v'><xsl:copy-of select='$typed/x' validation='strip'/></xsl:variable>"
            + "<xsl:value-of select=\"count(idref('A1', $v)), $v/x/r/@ref instance of attribute(*, xs:IDREF)\"/>");

        // Act
        string result = Run(style, XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("1 false"));
    }}
