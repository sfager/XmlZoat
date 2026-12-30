using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>The <c>validation</c> and <c>type</c> attributes give the nodes an instruction builds the annotations a schema assigns (XSLT 2.0 §19.2).</summary>
[TestFixture]
public class XsltValidationTests
{
    private const string Schema = @"<xsl:import-schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:schema>
  <xs:simpleType name='nums'><xs:list itemType='xs:integer'/></xs:simpleType>
  <xs:element name='n' type='xs:integer'/>
  <xs:element name='l' type='nums'/>
  <xs:attribute name='count' type='xs:integer'/>
</xs:schema></xsl:import-schema>";

    private static string Style(string attributes, string body) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' exclude-result-prefixes='xs' " + attributes + ">"
        + Schema + "<xsl:output method='text'/><xsl:template match='/'>" + body + "</xsl:template></xsl:stylesheet>";

    private static string Run(string stylesheet) =>
        XsltExecutable.Compile(stylesheet).CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"));

    private static string ErrorOf(string stylesheet) =>
        Assert.Catch<XmlZoatException>(() => Run(stylesheet))!.ErrorCode.LocalName;

    [Test]
    public void AVariableOfASchemaElementType_RejectsAnUnvalidatedElement()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v' as='schema-element(n)'><n>1</n></xsl:variable><xsl:value-of select='$v'/>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE0570"));
    }

    [Test]
    public void AttributeWithAType_IsAnnotatedAndHasATypedValue()
    {
        // Arrange
        string style = Style("default-validation='preserve'", "<xsl:variable name='v'><e><xsl:attribute name='a' type='xs:integer'>5</xsl:attribute></e></xsl:variable>"
            + "<xsl:value-of select='$v/e/@a instance of attribute(*, xs:integer), $v/e/@a + 1'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true 6"));
    }

    [Test]
    public void AttributeWithoutAType_IsUntyped()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v'><e><xsl:attribute name='a'>5</xsl:attribute></e></xsl:variable>"
            + "<xsl:value-of select='$v/e/@a instance of attribute(*, xs:untypedAtomic)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void AttributeWhoseValueIsNotOfItsType_IsXTTE1540()
    {
        // Arrange
        string style = Style(string.Empty, "<e><xsl:attribute name='a' type='xs:integer'>five</xsl:attribute></e>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1540"));
    }

    [Test]
    public void AttributeValidatedStrictly_IsCheckedAgainstItsDeclaration()
    {
        // Arrange
        string style = Style("default-validation='preserve'", "<xsl:variable name='v'><e><xsl:attribute name='count' validation='strict'>3</xsl:attribute></e></xsl:variable>"
            + "<xsl:value-of select='$v/e/@count instance of attribute(*, xs:integer)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void LiteralElementValidatedStrictly_IsAnnotatedWithTheTypeOfItsDeclaration()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v'><n xsl:validation='strict'>5</n></xsl:variable>"
            + "<xsl:value-of select='$v/n instance of element(*, xs:integer), $v/n + 1'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true 6"));
    }

    [Test]
    public void ValidatedChildOfAParentThatStrips_LosesItsAnnotations()
    {
        // Arrange: the parent has the default validation, strip, which removes the annotations of its content too.
        string style = Style(string.Empty, "<xsl:variable name='v'><p><n xsl:validation='strict'>5</n></p></xsl:variable>"
            + "<xsl:value-of select='$v/p/n instance of element(*, xs:untyped)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void ElementThatIsNotValid_IsXTTE1510()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v'><n xsl:validation='strict'>five</n></xsl:variable>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1510"));
    }

    [Test]
    public void ElementWithAType_IsValidatedAgainstThatTypeWithoutADeclaration()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v'><xsl:element name='anything' type='xs:integer'>7</xsl:element></xsl:variable>"
            + "<xsl:value-of select='$v/anything instance of element(*, xs:integer)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void DocumentValidatedStrictly_NeedsExactlyOneElementChild()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v'><xsl:document validation='strict'><n>1</n><n>2</n></xsl:document></xsl:variable>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1550"));
    }

    [Test]
    public void ValidatedElementWithAListType_HasTheStringValueForStringLengthWithoutAnArgument()
    {
        // Arrange: string-length() uses the string value of the context node, not its typed value of three integers.
        string style = Style(string.Empty, "<xsl:variable name='v'><l xsl:validation='strict'>1 2 3</l></xsl:variable>"
            + "<xsl:for-each select='$v/l'><xsl:value-of select='string-length(), count(data(.))'/></xsl:for-each>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("5 3"));
    }

    [Test]
    public void DefaultValidationPreserve_KeepsTheAnnotationsOfCopiedNodes()
    {
        // Arrange
        string body = "<xsl:variable name='v'><n xsl:validation='strict'>5</n></xsl:variable>"
            + "<xsl:variable name='w'><xsl:copy-of select='$v/n'/></xsl:variable>"
            + "<xsl:value-of select='$w/n instance of element(*, xs:integer)'/>";

        // Act
        string preserved = Run(Style("default-validation='preserve'", body));
        string stripped = Run(Style(string.Empty, body));

        // Assert
        Assert.That(new[] { preserved, stripped }, Is.EqualTo(new[] { "true", "false" }));
    }

    [Test]
    public void CopyOfWithValidationStrip_RemovesTheAnnotationsOfTheCopy()
    {
        // Arrange
        string style = Style("default-validation='preserve'", "<xsl:variable name='v'><n xsl:validation='strict'>5</n></xsl:variable>"
            + "<xsl:variable name='w'><xsl:copy-of select='$v/n' validation='strip'/></xsl:variable>"
            + "<xsl:value-of select='$w/n instance of element(*, xs:untyped)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void ValidationAndTypeTogether_AreXTSE1505()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:element name='e' validation='strict' type='xs:integer'>1</xsl:element>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE1505"));
    }

    [Test]
    public void TypeThatNoSchemaDefines_IsXTSE1520()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:element name='e' type='xs:nosuchtype'>1</xsl:element>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE1520"));
    }

    [Test]
    public void ElementWithNoDeclarationUnderStrict_IsXTTE1512()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:element name='nodeclaration' validation='strict'>1</xsl:element>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1512"));
    }

    [Test]
    public void ElementThatIsNotValidUnderLax_IsXTTE1515()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:element name='n' validation='lax'>five</xsl:element>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1515"));
    }

    [Test]
    public void TypeWithAPrefixThatIsNotDeclared_IsXTSE1520()
    {
        // Arrange
        string style = Style(string.Empty, "<e xsl:type='nope:t'/>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE1520"));
    }

    [Test]
    public void AttributeWhoseTypeIsAComplexType_IsXTSE1530()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t'>"
            + "<xsl:import-schema><xs:schema targetNamespace='urn:t'><xs:complexType name='c'><xs:sequence><xs:element name='x'/></xs:sequence></xs:complexType></xs:schema></xsl:import-schema>"
            + "<xsl:template match='/'><e><xsl:attribute name='a' type='t:c'>1</xsl:attribute></e></xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE1530"));
    }

    [Test]
    public void InlineSchemaWithAnotherNamespaceThanTheImport_IsXTSE0215()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xsl:import-schema namespace='urn:one'><xs:schema targetNamespace='urn:two'/></xsl:import-schema><xsl:template match='/'>x</xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE0215"));
    }

    [Test]
    public void DefaultValidationStrict_IsXTSE0020()
    {
        // Arrange
        string style = Style("default-validation='strict'", "<e/>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTSE0020"));
    }

    private const string ContentSchema = "<xsl:import-schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:schema xmlns:t='urn:t' targetNamespace='urn:t' elementFormDefault='qualified'>"
        + "<xs:element name='doc'><xs:complexType><xs:sequence><xs:element name='item' maxOccurs='unbounded'/></xs:sequence></xs:complexType></xs:element>"
        + "<xs:complexType name='price'><xs:simpleContent><xs:extension base='xs:decimal'><xs:attribute name='cur' type='xs:string'/></xs:extension></xs:simpleContent></xs:complexType>"
        + "</xs:schema></xsl:import-schema>";

    private static string ContentStyle(string body) =>
        "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' exclude-result-prefixes='t xs'>"
        + ContentSchema + "<xsl:output method='text'/><xsl:template match='/'>" + body + "</xsl:template></xsl:stylesheet>";

    [Test]
    public void WhitespaceBetweenTheChildrenOfElementOnlyContent_IsNotInAValidatedTree()
    {
        // Arrange
        string style = ContentStyle("<xsl:variable name='v'><t:doc xsl:validation='strict'><t:item/><xsl:text> </xsl:text><t:item/></t:doc></xsl:variable><xsl:value-of select='count($v/t:doc/node())'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("2"));
    }

    [Test]
    public void ElementOfAComplexTypeWithSimpleContentExtendingDecimal_IsAnInstanceOfDecimal()
    {
        // Arrange
        string style = ContentStyle("<xsl:variable name='v'><xsl:element name='e' type='t:price'>5</xsl:element></xsl:variable><xsl:value-of select='$v/e instance of element(*, xs:decimal)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void AttributeOfAListType_PassesAllItsAtomsToAFunctionParameterOfASequenceType()
    {
        // Arrange
        string style = Style("default-validation='preserve'", "<xsl:variable name='v'><e><xsl:attribute name='a' type='xs:NMTOKENS' select=\"'red green blue'\"/></e></xsl:variable>"
            + "<xsl:value-of select=\"string-join($v/e/@a, ',')\"/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("red,green,blue"));
    }

    [Test]
    public void AttributeAndElementValidatedAsUntypedAtomic_AreInstancesOfIt()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v' as='node()*'><xsl:attribute name='a' type='xs:untypedAtomic'>abcd</xsl:attribute><z xsl:type='xs:untypedAtomic'>abcd</z></xsl:variable>"
            + "<xsl:value-of select='$v[1] instance of attribute(*, xs:untypedAtomic), $v[2] instance of element(*, xs:untypedAtomic)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true true"));
    }

    [Test]
    public void ElementWithElementContentValidatedAsUntypedAtomic_IsXTTE1540()
    {
        // Arrange
        string style = Style(string.Empty, "<z xsl:type='xs:untypedAtomic'>abcd<a/>wxyz</z>");

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE1540"));
    }

    [Test]
    public void ElementValidatedByASimpleTypeWhoseDeclarationIsComplex_IsAssessedByTheTypeAlone()
    {
        // Arrange
        string style = ContentStyle("<xsl:variable name='v'><xsl:element name='doc' namespace='urn:t' type='xs:integer'>32</xsl:element></xsl:variable><xsl:value-of select='$v/t:doc instance of element(*, xs:integer)'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [Test]
    public void CopyOfAQNameAttributeWithPreserve_IsXTTE0950()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' exclude-result-prefixes='xs'>"
            + "<xsl:import-schema><xs:schema xmlns:t='urn:t' targetNamespace='urn:t'><xs:element name='e'><xs:complexType><xs:attribute name='q' type='xs:QName'/></xs:complexType></xs:element></xs:schema></xsl:import-schema>"
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='x' as='element()'><t:e q='t:value' xsl:validation='strict'/></xsl:variable>"
            + "<out><xsl:copy-of select='$x/@q' validation='preserve'/></out></xsl:template></xsl:stylesheet>";

        // Act
        string code = ErrorOf(style);

        // Assert
        Assert.That(code, Is.EqualTo("XTTE0950"));
    }

    [Test]
    public void TypeAvailable_SeesTheTypesOfAnImportedSchema()
    {
        // Arrange
        string style = ContentStyle("<xsl:value-of select=\"type-available('t:price'), type-available('t:absent'), type-available('xs:integer')\"/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("true false true"));
    }

    [Test]
    public void FunctionNamedLikeTheConstructorOfAnImportedType_IsXTSE0770()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' exclude-result-prefixes='xs t'>"
            + "<xsl:import-schema><xs:schema targetNamespace='urn:t'><xs:simpleType name='code'><xs:restriction base='xs:string'/></xs:simpleType></xs:schema></xsl:import-schema>"
            + "<xsl:function name='t:code' as='xs:string'><xsl:param name='in' as='xs:string'/><xsl:sequence select='$in'/></xsl:function>"
            + "<xsl:template match='/'/></xsl:stylesheet>";

        // Act
        string code = Assert.Catch<XmlZoatException>(() => XsltExecutable.Compile(style))!.ErrorCode.LocalName;

        // Assert
        Assert.That(code, Is.EqualTo("XTSE0770"));
    }

    [Test]
    public void PatternStartingAtTheRoot_DoesNotMatchAnElementWithNoDocumentNode()
    {
        // Arrange
        string style = Style(string.Empty, "<xsl:variable name='v' as='element()'><x>text</x></xsl:variable><xsl:apply-templates select='$v'/>")
            .Replace("</xsl:stylesheet>", "<xsl:template match='//x'>MATCHED</xsl:template></xsl:stylesheet>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("text"));
    }

    [Test]
    public void ValueOfSelect_MergesAdjacentTextNodesAndDropsEmptyOnes()
    {
        // Arrange: a function with no "as" returns its text nodes as they are.
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:f='urn:f' exclude-result-prefixes='f'>"
            + "<xsl:function name='f:t'><xsl:value-of select=\"'a'\"/><xsl:value-of select=\"''\"/><xsl:value-of select=\"'b'\"/></xsl:function>"
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:value-of select='f:t(), 1, 2'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("ab 1 2"));
    }

    [Test]
    public void ElementsBuiltUnderPreserve_AreOfTypeAnyType()
    {
        // Arrange
        string style = Style("default-validation='preserve'", "<xsl:variable name='v'><a/><xsl:element name='b'/><xsl:for-each select='a'><xsl:copy/></xsl:for-each></xsl:variable>"
            + "<xsl:value-of select='for $e in $v/* return ($e instance of element(*, xs:untyped))'/>");

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("false false false"));
    }

    [Test]
    public void Validation_AddsAbsentAttributesThatHaveADefault()
    {
        // Arrange
        string style = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' xmlns:t='urn:t' exclude-result-prefixes='xs t'>"
            + "<xsl:import-schema><xs:schema xmlns:t='urn:t' targetNamespace='urn:t'><xs:attribute name='g' type='xs:string' default='global'/>"
            + "<xs:element name='e'><xs:complexType><xs:attribute name='n' type='xs:integer' default='7'/><xs:attribute ref='t:g'/></xs:complexType></xs:element></xs:schema></xsl:import-schema>"
            + "<xsl:output method='text'/><xsl:template match='/'><xsl:variable name='v'><t:e xsl:validation='strict'/></xsl:variable>"
            + "<xsl:value-of select='$v/t:e/@n + 1, $v/t:e/@t:g'/></xsl:template></xsl:stylesheet>";

        // Act
        string result = Run(style);

        // Assert
        Assert.That(result, Is.EqualTo("8 global"));
    }
}