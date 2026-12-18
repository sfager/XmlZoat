using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Serialization;
using XmlZoat.XQuery;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xml;

/// <summary>XInclude 1.0 (W3C Recommendation, 2nd edition): inclusion, text, fallback, loops and the fatal errors of §3 and §4.</summary>
[TestFixture]
public class XIncludeProcessorTests
{
    private const string Xi = "xmlns:xi='http://www.w3.org/2001/XInclude'";

    private sealed class MemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, byte[]> _files = new();

        public List<ResourceRequest> Requests { get; } = new();

        public MemoryResolver Add(string uri, string content) => Add(uri, Encoding.UTF8.GetBytes(content));

        public MemoryResolver Add(string uri, byte[] content)
        {
            _files["file:///d/" + uri] = content;
            return this;
        }

        public Stream? Open(ResourceRequest request)
        {
            Requests.Add(request);
            return _files.TryGetValue(request.AbsoluteUri, out byte[]? bytes) ? new MemoryStream(bytes) : null;
        }
    }

    private static string Expand(string source, MemoryResolver? resolver = null) =>
        Serializer.ToString(
            XIncludeProcessor.Process(XdmDocument.Parse(source, "file:///d/main.xml"), new XIncludeOptions { Resolver = resolver ?? new MemoryResolver(), FixupBaseUri = false, FixupLanguage = false }).Node,
            new SerializationOptions { OmitXmlDeclaration = true });

    private static string CodeOf(string source, MemoryResolver? resolver = null) =>
        Assert.Catch<XmlZoatException>(() => Expand(source, resolver))!.ErrorCode.LocalName;

    [Test]
    public void Include_Xml_ReplacesTheElementWithTheDocumentElement()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a><b/></a>");

        string result = Expand("<r " + Xi + "><xi:include href='a.xml'/></r>", resolver);

        Assert.That(result, Is.EqualTo("<r xmlns:xi=\"http://www.w3.org/2001/XInclude\"><a><b/></a></r>"));
    }

    [Test]
    public void Include_Xml_KeepsCommentsAndProcessingInstructionsOfTheIncludedDocument()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<!--c--><?p d?><a/>");

        string result = Expand("<r " + Xi + "><xi:include href='a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<!--c--><?p d?><a/>"));
    }

    [Test]
    public void Include_Text_InsertsEscapedCharacters()
    {
        MemoryResolver resolver = new MemoryResolver().Add("t.txt", "a < b & c");

        string result = Expand("<r " + Xi + "><xi:include href='t.txt' parse='text'/></r>", resolver);

        Assert.That(result, Does.Contain("a &lt; b &amp; c"));
    }

    [Test]
    public void Include_Text_UsesTheEncodingAttribute()
    {
        MemoryResolver resolver = new MemoryResolver().Add("t.txt", new byte[] { 0xE9 });

        string result = Expand("<r " + Xi + "><xi:include href='t.txt' parse='text' encoding='iso-8859-1'/></r>", resolver);

        Assert.That(result, Does.Contain("é"));
    }

    [Test]
    public void Include_Text_DropsTheByteOrderMarkOfDetectedEncodingButKeepsItForNamedUtf16Le()
    {
        byte[] bytes = { 0xFF, 0xFE, 0x41, 0x00 };
        MemoryResolver resolver = new MemoryResolver().Add("t.txt", bytes);

        string detected = Expand("<r " + Xi + "><xi:include href='t.txt' parse='text'/></r>", resolver);
        string named = Expand("<r " + Xi + "><xi:include href='t.txt' parse='text' encoding='UTF-16LE'/></r>", resolver);

        Assert.Multiple(() =>
        {
            Assert.That(detected, Does.Contain(">A<"));
            Assert.That(named, Does.Contain("﻿A"));
        });
    }

    [Test]
    public void Include_Text_DetectsUtf16WithoutAByteOrderMark()
    {
        MemoryResolver resolver = new MemoryResolver().Add("t.txt", Encoding.BigEndianUnicode.GetBytes("<?xml version=\"1.0\"?>"));

        string result = Expand("<r " + Xi + "><xi:include href='t.txt' parse='text'/></r>", resolver);

        Assert.That(result, Does.Contain("&lt;?xml"));
    }

    [Test]
    public void Include_Text_WithACharacterXmlForbids_IsFatal() =>
        Assert.That(CodeOf("<r " + Xi + "><xi:include href='t.txt' parse='text'/></r>", new MemoryResolver().Add("t.txt", "a\u0001b")), Is.EqualTo("FatalError"));

    [Test]
    public void MissingResource_UsesTheFallback()
    {
        string result = Expand("<r " + Xi + "><xi:include href='none.xml'><xi:fallback><f/></xi:fallback></xi:include></r>");

        Assert.That(result, Does.Contain("<f/>"));
    }

    [Test]
    public void MissingResource_WithoutFallback_IsAResourceError() =>
        Assert.That(CodeOf("<r " + Xi + "><xi:include href='none.xml'/></r>"), Is.EqualTo("ResourceError"));

    [Test]
    public void MalformedResource_IsAResourceErrorThatTheFallbackRecovers()
    {
        MemoryResolver resolver = new MemoryResolver().Add("bad.xml", "<a>");

        string result = Expand("<r " + Xi + "><xi:include href='bad.xml'><xi:fallback>ok</xi:fallback></xi:include></r>", resolver);

        Assert.That(result, Does.Contain(">ok<"));
    }

    [Test]
    public void Fallback_CanContainAnInclude()
    {
        MemoryResolver resolver = new MemoryResolver().Add("b.xml", "<b/>");

        string result = Expand("<r " + Xi + "><xi:include href='none.xml'><xi:fallback><xi:include href='b.xml'/></xi:fallback></xi:include></r>", resolver);

        Assert.That(result, Does.Contain("<b/>"));
    }

    [Test]
    public void UnusedFallback_IsNotChecked()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        string result = Expand("<r " + Xi + "><xi:include href='a.xml'><xi:fallback><xi:fallback/></xi:fallback></xi:include></r>", resolver);

        Assert.That(result, Does.Contain("<a/>"));
    }

    [Test]
    public void BrokenFallback_IsFatalWhenItIsNeeded() =>
        Assert.That(CodeOf("<r " + Xi + "><xi:include href='none.xml'><xi:fallback><xi:fallback/></xi:fallback></xi:include></r>"), Is.EqualTo("FatalError"));

    [Test]
    public void Include_ContentOtherThanFallback_IsIgnored()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        string result = Expand("<r " + Xi + "><xi:include href='a.xml'><junk/>text</xi:include></r>", resolver);

        Assert.That(result, Does.Contain("<a/>").And.Not.Contain("junk"));
    }

    [TestCase("<xi:include/>", TestName = "NoHref")]
    [TestCase("<xi:include href='a.xml#x'/>", TestName = "FragmentInHref")]
    [TestCase("<xi:include href='a.xml' parse='other'/>", TestName = "UnknownParse")]
    [TestCase("<xi:include href='a.xml' parse='text' xpointer='x'/>", TestName = "XPointerWithText")]
    [TestCase("<xi:include href='a.xml'><xi:include href='a.xml'/></xi:include>", TestName = "IncludeInInclude")]
    [TestCase("<xi:include href='a.xml'><xi:fallback/><xi:fallback/></xi:include>", TestName = "TwoFallbacks")]
    [TestCase("<xi:fallback/>", TestName = "OrphanFallback")]
    [TestCase("<xi:include href='a.xml%5'/>", TestName = "BadEscape")]
    [TestCase("<xi:include href='a.xml' accept='café'/>", TestName = "NonAsciiAccept")]
    public void Malformed_IsFatal(string element)
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        Assert.That(CodeOf("<r " + Xi + ">" + element + "</r>", resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void Loop_IsFatal()
    {
        MemoryResolver resolver = new MemoryResolver()
            .Add("a.xml", "<a xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='b.xml'/></a>")
            .Add("b.xml", "<b xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='a.xml'/></b>");

        Assert.That(CodeOf("<r " + Xi + "><xi:include href='a.xml'/></r>", resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void IncludingTheDocumentItself_IsFatal() =>
        Assert.That(CodeOf("<r " + Xi + "><xi:include href='main.xml'/></r>", new MemoryResolver().Add("main.xml", "<r/>")), Is.EqualTo("FatalError"));

    [Test]
    public void SameResourceTwice_IsNotALoop()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        string result = Expand("<r " + Xi + "><xi:include href='a.xml'/><xi:include href='a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a/><a/>"));
    }

    [Test]
    public void LongChainOfDistinctResources_HitsTheDepthGuard()
    {
        var resolver = new MemoryResolver();
        for (int i = 0; i < 200; i++)
        {
            resolver.Add("c" + i + ".xml", "<c xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='c" + (i + 1) + ".xml'/></c>");
        }

        Assert.That(CodeOf("<r " + Xi + "><xi:include href='c0.xml'/></r>", resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void Href_IsResolvedAgainstXmlBase()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<a/>");

        string result = Expand("<r " + Xi + " xml:base='sub/'><xi:include href='a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a/>"));
    }

    [Test]
    public void Href_InAnIncludedDocument_IsResolvedAgainstThatDocument()
    {
        MemoryResolver resolver = new MemoryResolver()
            .Add("sub/a.xml", "<a xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='b.xml'/></a>")
            .Add("sub/b.xml", "<b/>");

        string result = Expand("<r " + Xi + "><xi:include href='sub/a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a><b/></a>"));
    }

    [Test]
    public void AcceptAttributes_ArePassedToTheResolver()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        Expand("<r " + Xi + "><xi:include href='a.xml' accept='text/x-special' accept-language='fr'/></r>", resolver);

        Assert.Multiple(() =>
        {
            Assert.That(resolver.Requests[0].Accept, Is.EqualTo("text/x-special"));
            Assert.That(resolver.Requests[0].AcceptLanguage, Is.EqualTo("fr"));
        });
    }

    [Test]
    public void DocumentElementReplacedByTwoElements_IsFatal()
    {
        MemoryResolver resolver = new MemoryResolver().Add("t.txt", "text");

        Assert.That(CodeOf("<xi:include " + Xi + " href='t.txt' parse='text'/>", resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void DocumentElementReplacedByAnElement_IsAllowed()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        Assert.That(Expand("<xi:include " + Xi + " href='a.xml'/>", resolver), Is.EqualTo("<a/>"));
    }

    [Test]
    public void Process_DoesNotChangeTheInput()
    {
        XdmNode input = XdmDocument.Parse("<r " + Xi + "><xi:include href='a.xml'/></r>", "file:///d/main.xml");

        XIncludeProcessor.Process(input, new XIncludeOptions { Resolver = new MemoryResolver().Add("a.xml", "<a/>") });

        Assert.That(Serializer.ToString(input.Node, new SerializationOptions { OmitXmlDeclaration = true }), Does.Contain("xi:include"));
    }

    [Test]
    public void Load_WithoutAResolver_IsAResourceError() =>
        Assert.That(Assert.Catch<XmlZoatException>(() => XIncludeProcessor.Load("file:///d/main.xml"))!.ErrorCode.LocalName, Is.EqualTo("ResourceError"));

    [Test]
    public void Load_ReadsAndExpands()
    {
        MemoryResolver resolver = new MemoryResolver().Add("main.xml", "<r xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='a.xml'/></r>").Add("a.xml", "<a/>");

        XdmNode result = XIncludeProcessor.Load("file:///d/main.xml", new XIncludeOptions { Resolver = resolver });

        Assert.That(Serializer.ToString(result.Node, new SerializationOptions { OmitXmlDeclaration = true }), Does.Contain("<a xml:base=\"a.xml\"/>"));
    }

    private const string Book = "<!DOCTYPE b [<!ATTLIST p id ID #IMPLIED>]><b><p id='one'>1</p><x:p xmlns:x='urn:x' xml:id='two'>2</x:p><q><r/><r k='v'/></q></b>";

    private static string Pointer(string pointer, string document = Book, string? source = null) =>
        Expand(
            source ?? "<r " + Xi + "><xi:include href='b.xml' xpointer=\"" + pointer + "\"/></r>",
            new MemoryResolver().Add("b.xml", document));

    [Test]
    public void XPointer_Shorthand_SelectsTheElementWithThatId() =>
        Assert.That(Pointer("two"), Does.Contain("<x:p").And.Contain(">2<").And.Not.Contain(">1<"));

    [Test]
    public void XPointer_ElementScheme_ChildSequence() =>
        Assert.That(Pointer("element(/1/3/2)"), Does.Contain("<r k=\"v\"/>"));

    [Test]
    public void XPointer_ElementScheme_IdThenChildSequence() =>
        Assert.That(Pointer("element(one/1)", "<!DOCTYPE b [<!ATTLIST p id ID #IMPLIED>]><b><p id='one'><s/></p></b>"), Does.Contain("<s/>"));

    [Test]
    public void XPointer_XPointerScheme_RunsXPath() =>
        Assert.That(Pointer("xpointer(//r[@k])"), Does.Contain("<r k=\"v\"/>").And.Not.Contain("<r/>"));

    [Test]
    public void XPointer_XPointerScheme_SelectsSeveralNodesInOrder() =>
        Assert.That(Pointer("xpointer(/b/q/r)"), Does.Contain("<r/><r k=\"v\"/>"));

    [Test]
    public void XPointer_XmlnsScheme_BindsPrefixesForLaterParts() =>
        Assert.That(Pointer("xmlns(y=urn:x) xpointer(//y:p)"), Does.Contain("<x:p").And.Contain(">2<"));

    [Test]
    public void XPointer_FirstPartThatSelectsSomethingWins() =>
        Assert.That(Pointer("element(/1/9) xpointer(//q) element(/1/1)"), Does.Contain("<q>"));

    [Test]
    public void XPointer_UnknownSchemeIsSkipped() =>
        Assert.That(Pointer("other(x) element(/1/1)"), Does.Contain(">1<"));

    [Test]
    public void XPointer_EscapedParenthesesInSchemeData() =>
        Assert.That(Pointer("xpointer(//r[@k='v'])"), Does.Contain("k=\"v\""));

    [TestCase("nonesuch", TestName = "NoSuchId")]
    [TestCase("element(/1/9)", TestName = "ChildSequenceBeyondTheEnd")]
    [TestCase("element(/1/0)", TestName = "ZeroInChildSequence")]
    [TestCase("xpointer(//zzz)", TestName = "XPathSelectsNothing")]
    [TestCase("xpointer(//r/@k)", TestName = "XPathSelectsAnAttribute")]
    [TestCase("xpointer(count(//r))", TestName = "XPathNotANodeSet")]
    [TestCase("element(/1", TestName = "UnbalancedParenthesis")]
    [TestCase("element(^x)", TestName = "BadEscape")]
    [TestCase("", TestName = "Empty")]
    public void XPointer_ThatIdentifiesNothingOrIsInvalid_IsAResourceErrorWithoutFallback(string value) =>
        Assert.That(CodeOf("<r " + Xi + "><xi:include href='b.xml' xpointer=\"" + value + "\"/></r>", new MemoryResolver().Add("b.xml", Book)), Is.EqualTo("ResourceError"));

    [Test]
    public void XPointer_ResourceError_IsRecoveredByTheFallback()
    {
        string result = Expand("<r " + Xi + "><xi:include href='b.xml' xpointer='element(/1/9'><xi:fallback>fb</xi:fallback></xi:include></r>", new MemoryResolver().Add("b.xml", Book));

        Assert.That(result, Does.Contain(">fb<"));
    }

    [Test]
    public void XPointer_IsResolvedAgainstTheAcquiredInfoset()
    {
        MemoryResolver resolver = new MemoryResolver()
            .Add("b.xml", "<b xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='c.xml'/></b>")
            .Add("c.xml", "<c/>");

        string result = Expand("<r " + Xi + "><xi:include href='b.xml' xpointer='element(/1/1)'/></r>", resolver);

        Assert.That(result, Does.Contain("<c/>"));
    }

    [Test]
    public void XPointer_EmptyHref_AddressesTheCurrentDocument()
    {
        string result = Expand("<r " + Xi + "><a id='x'/><xi:include xpointer='element(/1/1)'/></r>");

        Assert.That(result, Does.Contain("<a id=\"x\"/><a id=\"x\"/>"));
    }

    [Test]
    public void XPointer_IncludingAPartOfADocumentThatIncludesTheDocument_IsALoop()
    {
        MemoryResolver resolver = new MemoryResolver()
            .Add("a.xml", "<a xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='b.xml' xpointer='element(/1)'/></a>")
            .Add("b.xml", "<b xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='a.xml' xpointer='element(/1)'/></b>");

        Assert.That(CodeOf("<r " + Xi + "><xi:include href='a.xml' xpointer='element(/1)'/></r>", resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void XPointer_SelectedNodeInsideASelectedNode_IsIncludedOnce() =>
        Assert.That(Pointer("xpointer(//q | //r)"), Does.Contain("<q><r/><r k=\"v\"/></q></r>"));

    private static string ExpandFixed(string source, MemoryResolver? resolver = null) => ExpandWith(source, resolver ?? new MemoryResolver(), new XIncludeOptions());

    private static string ExpandWith(string source, MemoryResolver resolver, XIncludeOptions options) =>
        Serializer.ToString(
            XIncludeProcessor.Process(
                XdmDocument.Parse(source, "file:///d/main.xml"),
                new XIncludeOptions { Resolver = resolver, FixupBaseUri = options.FixupBaseUri, FixupLanguage = options.FixupLanguage }).Node,
            new SerializationOptions { OmitXmlDeclaration = true });

    [Test]
    public void BaseFixup_AddsARelativeXmlBaseToTheIncludedElement()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<a/>");

        string result = ExpandFixed("<r " + Xi + "><xi:include href='sub/a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a xml:base=\"sub/a.xml\"/>"));
    }

    [Test]
    public void BaseFixup_ReplacesTheXmlBaseThatTheIncludedElementHad()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<a xml:base='http://example.com/x/'/>");

        string result = ExpandFixed("<r " + Xi + "><xi:include href='sub/a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a xml:base=\"http://example.com/x/\"/>"));
    }

    [Test]
    public void BaseFixup_IsRelativeToTheBaseOfTheIncludingPosition_NotTheIncludeElementsOwnXmlBase()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<a/>");

        string result = ExpandFixed("<r " + Xi + "><xi:include href='a.xml' xml:base='sub/'/></r>", resolver);

        Assert.That(result, Does.Contain("<a xml:base=\"sub/a.xml\"/>"));
    }

    [Test]
    public void BaseFixup_NotNeededForTheSameDocument() =>
        Assert.That(ExpandFixed("<r " + Xi + "><a/><xi:include xpointer='element(/1/1)'/></r>"), Does.Contain("<a/><a/>"));

    [Test]
    public void BaseFixup_CanBeSwitchedOff()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<a/>");

        string result = ExpandWith("<r " + Xi + "><xi:include href='sub/a.xml'/></r>", resolver, new XIncludeOptions { FixupBaseUri = false });

        Assert.That(result, Does.Contain("<a/>").And.Not.Contain("xml:base"));
    }

    [Test]
    public void BaseFixup_DoesNotApplyToFallbackContent()
    {
        string result = ExpandFixed("<r " + Xi + "><xi:include href='none.xml'><xi:fallback><f/></xi:fallback></xi:include></r>");

        Assert.That(result, Does.Contain("<f/>"));
    }

    [Test]
    public void LangFixup_AddsTheLanguageWhenItDiffers()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a xml:lang='fr'/>").Add("b.xml", "<b/>");

        string result = ExpandFixed("<r " + Xi + " xml:lang='en'><xi:include href='a.xml'/><xi:include href='b.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("xml:lang=\"fr\"").And.Contain("<b xml:base=\"b.xml\" xml:lang=\"\"/>"));
    }

    [Test]
    public void LangFixup_KeepsAnXmlLangThatMatchesTheIncludingLanguage()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a xml:lang='en'/>");

        string result = ExpandFixed("<r " + Xi + " xml:lang='en'><xi:include href='a.xml'/></r>", resolver);

        Assert.That(result, Does.Contain("<a xml:lang=\"en\" xml:base=\"a.xml\"/>").Or.Contain("<a xml:base=\"a.xml\" xml:lang=\"en\"/>"));
    }

    [Test]
    public void LangFixup_UsesTheLanguageInheritedFromTheIncludedDocument()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<d xml:lang='de'><p/></d>");

        string result = ExpandFixed("<r " + Xi + "><xi:include href='a.xml' xpointer='element(/1/1)'/></r>", resolver);

        Assert.That(result, Does.Contain("<p xml:base=\"a.xml\" xml:lang=\"de\"/>"));
    }

    [Test]
    public void LangFixup_CanBeSwitchedOff()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<a/>");

        string result = ExpandWith("<r " + Xi + " xml:lang='en'><xi:include href='a.xml'/></r>", resolver, new XIncludeOptions { FixupLanguage = false });

        Assert.That(result, Does.Not.Contain("xml:lang=\"\""));
    }

    private const string DocWithInclude = "<r xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='a.xml'/></r>";

    [Test]
    public void XQueryDoc_ExpandsInclusionsWhenTheOptionIsSet()
    {
        MemoryResolver resolver = new MemoryResolver().Add("main.xml", DocWithInclude).Add("a.xml", "<a/>");

        string result = XQueryExecutable.Compile("count(doc('file:///d/main.xml')//a)", new XQueryOptions { Resolver = resolver, XInclude = new XIncludeOptions() })
            .CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

        Assert.That(result, Is.EqualTo("1"));
    }

    [Test]
    public void XQueryDoc_LeavesInclusionsAloneByDefault()
    {
        MemoryResolver resolver = new MemoryResolver().Add("main.xml", DocWithInclude).Add("a.xml", "<a/>");

        string result = XQueryExecutable.Compile("count(doc('file:///d/main.xml')//a)", new XQueryOptions { Resolver = resolver })
            .CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

        Assert.That(result, Is.EqualTo("0"));
    }

    [Test]
    public void XQueryDoc_FatalInclusionError_IsRaised()
    {
        MemoryResolver resolver = new MemoryResolver().Add("main.xml", "<r xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include/></r>");

        XQueryEvaluator evaluator = XQueryExecutable.Compile("doc('file:///d/main.xml')", new XQueryOptions { Resolver = resolver, XInclude = new XIncludeOptions() }).CreateEvaluator();

        Assert.That(Assert.Catch<XmlZoatException>(() => evaluator.Evaluate())!.ErrorCode.LocalName, Is.EqualTo("FatalError"));
    }

    [Test]
    public void XsltDocument_ExpandsInclusionsWhenTheOptionIsSet()
    {
        MemoryResolver resolver = new MemoryResolver().Add("main.xml", DocWithInclude).Add("a.xml", "<a/>");
        const string Sheet = "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:template match='/'><xsl:value-of select=\"count(document('file:///d/main.xml')//a)\"/></xsl:template></xsl:stylesheet>";

        string expanded = XsltExecutable.Compile(Sheet, new XsltOptions { Resolver = resolver, XInclude = new XIncludeOptions() }).CreateTransformer().TransformToString(XdmDocument.Parse("<x/>"));
        string plain = XsltExecutable.Compile(Sheet, new XsltOptions { Resolver = resolver }).CreateTransformer().TransformToString(XdmDocument.Parse("<x/>"));

        Assert.Multiple(() =>
        {
            Assert.That(expanded, Is.EqualTo("1"));
            Assert.That(plain, Is.EqualTo("0"));
        });
    }

    [Test]
    public void Parse_ExpandsFromAString()
    {
        XdmNode result = XIncludeProcessor.Parse(DocWithInclude, "file:///d/main.xml", new XIncludeOptions { Resolver = new MemoryResolver().Add("a.xml", "<a/>"), FixupBaseUri = false });

        Assert.That(result.ToXml(), Does.Contain("<a/>"));
    }

    [Test]
    public void Load_FromAStream_ExpandsAgainstTheBaseUri()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(DocWithInclude));

        XdmNode result = XIncludeProcessor.Load(stream, "file:///d/main.xml", new XIncludeOptions { Resolver = new MemoryResolver().Add("a.xml", "<a/>") });

        Assert.That(result.ToXml(), Does.Contain("<a xml:base=\"a.xml\"/>"));
    }

    private static string Unparsed(string entity, string notation = "<!NOTATION n SYSTEM 'viewer'>") =>
        "<!DOCTYPE r [" + notation + "<!ENTITY " + entity + ">]><r xmlns:xi='http://www.w3.org/2001/XInclude'><xi:include href='a.xml'/></r>";

    [Test]
    public void UnparsedEntity_OfTheIncludedDocument_JoinsTheResult()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<!DOCTYPE a [<!NOTATION m SYSTEM 'player'><!ENTITY clip SYSTEM 'c.mpg' NDATA m>]><a/>");

        XdmNode result = XIncludeProcessor.Parse(Unparsed("pic SYSTEM 'p.gif' NDATA n"), "file:///d/main.xml", new XIncludeOptions { Resolver = resolver });

        var dtd = ((NodeItem)result.Node).Tree.Dtd!;
        Assert.Multiple(() =>
        {
            Assert.That(dtd.UnparsedEntities.Keys, Is.EquivalentTo(new[] { "pic", "clip" }));
            Assert.That(dtd.Notations.Keys, Is.EquivalentTo(new[] { "n", "m" }));
        });
    }

    [Test]
    public void UnparsedEntity_DeclaredTheSameInBothDocuments_IsNotAConflict()
    {
        MemoryResolver resolver = new MemoryResolver().Add("sub/a.xml", "<!DOCTYPE a [<!NOTATION n SYSTEM 'viewer'><!ENTITY pic SYSTEM 'p.gif' NDATA n>]><a/>");

        Assert.DoesNotThrow(() => XIncludeProcessor.Parse(Unparsed("pic SYSTEM 'p.gif' NDATA n").Replace("href='a.xml'", "href='sub/a.xml'"), "file:///d/main.xml", new XIncludeOptions { Resolver = resolver }));
    }

    [TestCase("pic SYSTEM 'other.gif' NDATA n", TestName = "DifferentSystemId")]
    [TestCase("pic PUBLIC 'pub' 'p.gif' NDATA n", TestName = "DifferentPublicId")]
    [TestCase("pic SYSTEM 'p.gif' NDATA m", TestName = "DifferentNotation")]
    public void UnparsedEntity_DeclaredDifferently_IsFatal(string includer)
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<!DOCTYPE a [<!NOTATION n SYSTEM 'viewer'><!NOTATION m SYSTEM 'viewer'><!ENTITY pic SYSTEM 'p.gif' NDATA n>]><a/>");

        Assert.That(CodeOf(Unparsed(includer, "<!NOTATION n SYSTEM 'viewer'><!NOTATION m SYSTEM 'viewer'>"), resolver), Is.EqualTo("FatalError"));
    }

    [Test]
    public void Notation_DeclaredDifferently_IsFatal()
    {
        MemoryResolver resolver = new MemoryResolver().Add("a.xml", "<!DOCTYPE a [<!NOTATION n SYSTEM 'another'>]><a/>");

        Assert.That(CodeOf(Unparsed("pic SYSTEM 'p.gif' NDATA n"), resolver), Is.EqualTo("FatalError"));
    }
}
