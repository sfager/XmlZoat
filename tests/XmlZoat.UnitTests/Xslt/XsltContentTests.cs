using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>
/// The content of a constructed node when instructions produce it (XSLT 2.0 §5.7): the result is the same whether an instruction
/// writes into the node being built or returns nodes and values that are then added to it.
/// </summary>
[TestFixture]
public class XsltContentTests
{
    private const string Head = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>";

    private static readonly Dictionary<string, string> NoDeclaration = new() { ["omit-xml-declaration"] = "yes" };

    private static string Run(string declarations, string source = "<a/>") =>
        XsltExecutable.Compile(Head + declarations + "</xsl:stylesheet>").CreateTransformer().TransformToString(XdmDocument.Parse(source), NoDeclaration);

    private static string Root(string content, string declarations = "", string source = "<a/>") =>
        Run("<xsl:template match='/'><o>" + content + "</o></xsl:template>" + declarations, source);

    // ---- Adjacent atomic values are separated by a space, across instructions (§5.7.2) ----

    [TestCase("<xsl:for-each select='1 to 3'><xsl:sequence select='.'/></xsl:for-each>", "<o>1 2 3</o>")]
    [TestCase("<xsl:sequence select='1'/><xsl:sequence select='2'/>", "<o>1 2</o>")]
    [TestCase("<xsl:if test='true()'><xsl:sequence select='1'/></xsl:if><xsl:sequence select='2'/>", "<o>1 2</o>")]
    [TestCase("<xsl:sequence select='1'/><xsl:value-of select=\"''\"/><xsl:sequence select='2'/>", "<o>1 2</o>")]
    [TestCase("<xsl:sequence select='1'/><xsl:value-of select='9'/><xsl:sequence select='2'/>", "<o>192</o>")]
    [TestCase("<xsl:sequence select='1'/><e/><xsl:sequence select='2'/>", "<o>1<e/>2</o>")]
    [TestCase("<xsl:sequence select='1'/><e><xsl:sequence select='2'/></e><xsl:sequence select='3'/>", "<o>1<e>2</e>3</o>")]
    [TestCase("<xsl:sequence select=\"'a'\"/><xsl:sequence select=\"''\"/><xsl:sequence select=\"'b'\"/>", "<o>a  b</o>")]
    [TestCase("<xsl:call-template name='one'/><xsl:call-template name='one'/>", "<o>1 1</o>")]
    [TestCase("<xsl:apply-templates select='a'/><xsl:apply-templates select='a'/>", "<o>7 7</o>")]
    public void AtomicValues_AreSpacedAsOneSequence(string content, string expected) =>
        Assert.That(
            Root(content, "<xsl:template name='one'><xsl:sequence select='1'/></xsl:template><xsl:template match='a'><xsl:sequence select='7'/></xsl:template>"),
            Is.EqualTo(expected));

    // ---- Attributes ----

    [TestCase("<xsl:call-template name='at'/>")]
    [TestCase("<xsl:apply-templates select='a'/>")]
    [TestCase("<xsl:for-each select='1'><xsl:attribute name='x'>1</xsl:attribute></xsl:for-each>")]
    [TestCase("<xsl:value-of select=\"''\"/><xsl:call-template name='at'/>")]
    public void Attribute_FromAnotherInstruction_IsAddedToTheElement(string content) =>
        Assert.That(
            Root(content, "<xsl:template name='at'><xsl:attribute name='x'>1</xsl:attribute></xsl:template><xsl:template match='a'><xsl:call-template name='at'/></xsl:template>"),
            Is.EqualTo("<o x=\"1\"/>"));

    [Test]
    public void Attribute_AfterContentFromATemplate_IsXtde0410() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Root("<xsl:value-of select='1'/><xsl:call-template name='at'/>", "<xsl:template name='at'><xsl:attribute name='x'>1</xsl:attribute></xsl:template>"))!.ErrorCode.LocalName,
            Is.EqualTo("XTDE0410"));

    [Test]
    public void Attribute_AfterContentInXslt10_IsIgnored() =>
        Assert.That(
            XsltExecutable.Compile(
                    "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'>" +
                    "<xsl:template match='/'><o>t<xsl:call-template name='at'/></o></xsl:template>" +
                    "<xsl:template name='at'><xsl:attribute name='x'>1</xsl:attribute></xsl:template></xsl:stylesheet>")
                .CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"), NoDeclaration),
            Is.EqualTo("<o>t</o>"));

    // ---- Type annotations: content takes the treatment of its parent (§19.2) ----

    private const string TypedElement = "<xsl:element name='e' validation='preserve'><xsl:attribute name='a' type='xs:integer' xmlns:xs='http://www.w3.org/2001/XMLSchema'>5</xsl:attribute></xsl:element>";

    private static string IsInteger(string content, string path) =>
        Run(
            "<xsl:template match='/'><xsl:variable name='v'>" + content + "</xsl:variable>" +
            "<o><xsl:value-of select='data($v/" + path + ") instance of xs:integer' xmlns:xs='http://www.w3.org/2001/XMLSchema'/></o></xsl:template>" +
            "<xsl:template name='typed'>" + TypedElement + "</xsl:template>");

    [TestCase("<xsl:for-each select='1'>" + TypedElement + "</xsl:for-each>")]
    [TestCase("<xsl:if test='true()'>" + TypedElement + "</xsl:if>")]
    [TestCase("<xsl:call-template name='typed'/>")]
    public void TypedElement_FromAnInstructionInAStrippingParent_LosesItsTypes(string content) =>
        Assert.That(IsInteger("<p>" + content + "</p>", "p/e/@a"), Is.EqualTo("<o>false</o>"));

    [TestCase("<xsl:for-each select='1'>" + TypedElement + "</xsl:for-each>")]
    [TestCase("<xsl:call-template name='typed'/>")]
    public void TypedElement_FromAnInstructionInAPreservingParent_KeepsItsTypes(string content) =>
        Assert.That(
            IsInteger("<xsl:element name='p' validation='preserve'>" + content + "</xsl:element>", "p/e/@a"),
            Is.EqualTo("<o>true</o>"));

    [Test]
    public void TypedElement_AfterAStrippingSibling_KeepsItsTypes() =>
        Assert.That(
            IsInteger(
                "<xsl:element name='p' validation='preserve'><s><xsl:call-template name='typed'/></s><xsl:call-template name='typed'/></xsl:element>",
                "p/e/@a"),
            Is.EqualTo("<o>true</o>"));

    // ---- Built-in rules and empty values ----

    [TestCase("<xsl:apply-templates select='a/@x'/>")]
    [TestCase("<xsl:apply-templates select='a/@x'/><xsl:attribute name='y'/>")]
    [TestCase("<xsl:variable name='v' as='item()*'><xsl:apply-templates select='a/@x'/></xsl:variable><xsl:sequence select='$v'/>")]
    public void BuiltInRule_ForAnEmptyAttribute_WritesNothing(string content) =>
        Assert.That(Root(content, source: "<a x=''/>"), Does.StartWith("<o").And.EndWith("/>"));

    [Test]
    public void BuiltInRule_ForAnEmptyAttributeInAVariable_GivesAnEmptyTextNode() =>
        Assert.That(
            Run("<xsl:template match='/'><xsl:variable name='v' as='item()*'><xsl:apply-templates select='a/@x'/></xsl:variable><o><xsl:value-of select='count($v[self::text()])'/></o></xsl:template>", "<a x=''/>"),
            Is.EqualTo("<o>1</o>"));

    [Test]
    public void NodeSet_OfAnEmptyString_IsOneTextNode() =>
        Assert.That(
            Run("<xsl:template match='/'><o n='{count(x:node-set(\"\"))}' xmlns:x='urn:schemas-microsoft-com:xslt' xsl:exclude-result-prefixes='x'/></xsl:template>"),
            Is.EqualTo("<o n=\"1\"/>"));

    // ---- Namespaces ----

    [Test]
    public void ElementFromATemplate_KeepsItsNamespacesAndUndeclaresTheDefaultOfItsParent() =>
        Assert.That(
            Run(
                "<xsl:template match='/'><o xmlns='urn:o'><xsl:call-template name='t'/></o></xsl:template>" +
                "<xsl:template name='t'><xsl:element name='e' namespace=''/><p:f xmlns:p='urn:p'/></xsl:template>"),
            Is.EqualTo("<o xmlns=\"urn:o\"><e xmlns=\"\"/><p:f xmlns:p=\"urn:p\"/></o>"));

    [Test]
    public void Copy_ThroughApplyTemplates_KeepsTheNamespacesOfTheSource() =>
        Assert.That(
            Run(
                "<xsl:template match='@*|node()'><xsl:copy><xsl:apply-templates select='@*|node()'/></xsl:copy></xsl:template>",
                "<a xmlns='urn:a' xmlns:p='urn:p'><p:b q='1'><c xmlns=''/></p:b></a>"),
            Is.EqualTo("<a xmlns=\"urn:a\" xmlns:p=\"urn:p\"><p:b q=\"1\"><c xmlns=\"\"/></p:b></a>"));

    [Test]
    public void CopyOf_WithoutNamespaces_InsideAForEach_DropsUnusedOnes() =>
        Assert.That(
            Root("<xsl:for-each select='a/b'><xsl:copy-of select='.' copy-namespaces='no'/></xsl:for-each>", source: "<a xmlns:p='urn:p'><b/></a>"),
            Is.EqualTo("<o><b/></o>"));

    // ---- Recursion ----

    [TestCase("<xsl:template match='/'><xsl:call-template name='t'/></xsl:template><xsl:template name='t'><e><xsl:call-template name='t'/></e></xsl:template>")]
    [TestCase("<xsl:template match='/'><xsl:apply-templates select='a'/></xsl:template><xsl:template match='a'><e><xsl:if test='true()'><xsl:for-each select='.'><xsl:apply-templates select='.'/></xsl:for-each></xsl:if></e></xsl:template>")]
    public void EndlessRecursion_ThroughTheContentOfElements_RaisesTheDepthError(string declarations) =>
        Assert.Catch<XmlZoatDynamicException>(() => Run(declarations));
}
