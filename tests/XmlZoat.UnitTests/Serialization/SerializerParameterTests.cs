using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Serialization;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Serialization;

/// <summary>The output methods and parameters of Serialization 1.0, and sequence normalization (§2 to §8).</summary>
[TestFixture]
public class SerializerParameterTests
{
    private static NodeItem Parse(string xml) => NodeItem.Root(XmlReaderParser.Load(xml));

    private static SerializationOptions Options(params string[] pairs)
    {
        var list = new List<KeyValuePair<string, string>>();
        for (int i = 0; i < pairs.Length; i += 2)
        {
            list.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1]));
        }

        return SerializationOptions.FromParameters(list);
    }

    private static string Xml(string xml, params string[] options) => Serializer.ToString(Parse(xml), Options(options));

    private static string ErrorOf(System.Action action) =>
        Assert.Throws<XmlZoat.XmlZoatSerializationException>(() => action())!.ErrorCode.LocalName;

    [TestCase("<a><b/></a>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><a><b/></a>")]
    [TestCase("<a>x &amp; y &lt; z</a>", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><a>x &amp; y &lt; z</a>")]
    public void Xml_Default(string input, string expected) => Assert.That(Xml(input), Is.EqualTo(expected));

    [Test]
    public void Xml_OmitDeclaration() => Assert.That(Xml("<a/>", "omit-xml-declaration", "yes"), Is.EqualTo("<a/>"));

    [Test]
    public void Xml_Standalone() =>
        Assert.That(Xml("<a/>", "standalone", "yes"), Is.EqualTo("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><a/>"));

    [Test]
    public void Xml_DoctypeSystem() =>
        Assert.That(Xml("<a/>", "omit-xml-declaration", "yes", "doctype-system", "a.dtd"), Is.EqualTo("<!DOCTYPE a SYSTEM \"a.dtd\"><a/>"));

    [Test]
    public void Xml_DoctypePublicAndSystem() =>
        Assert.That(Xml("<a/>", "omit-xml-declaration", "yes", "doctype-public", "-//X//EN", "doctype-system", "a.dtd"), Is.EqualTo("<!DOCTYPE a PUBLIC \"-//X//EN\" \"a.dtd\"><a/>"));

    [Test]
    public void Xml_Indent() =>
        Assert.That(Xml("<a><b><c/></b><d/></a>", "omit-xml-declaration", "yes", "indent", "yes"), Is.EqualTo("<a>\n  <b>\n    <c/>\n  </b>\n  <d/>\n</a>"));

    [Test]
    public void Xml_Indent_LeavesMixedContent() =>
        Assert.That(Xml("<a>text<b/>more</a>", "omit-xml-declaration", "yes", "indent", "yes"), Is.EqualTo("<a>text<b/>more</a>"));

    [Test]
    public void Xml_CdataSectionElements() =>
        Assert.That(Xml("<a><b>x &lt; y</b><c>x &lt; y</c></a>", "omit-xml-declaration", "yes", "cdata-section-elements", "b"), Is.EqualTo("<a><b><![CDATA[x < y]]></b><c>x &lt; y</c></a>"));

    [Test]
    public void Xml_CdataSplitsAtTerminator() =>
        Assert.That(Xml("<a>a]]&gt;b</a>", "omit-xml-declaration", "yes", "cdata-section-elements", "a"), Is.EqualTo("<a><![CDATA[a]]]]><![CDATA[>b]]></a>"));

    [Test]
    public void Xml_NamespaceFixup() =>
        Assert.That(Xml("<p:a xmlns:p='urn:p'><p:b/></p:a>", "omit-xml-declaration", "yes"), Is.EqualTo("<p:a xmlns:p=\"urn:p\"><p:b/></p:a>"));

    [Test]
    public void Xml_EscapesAttributeWhitespace() =>
        Assert.That(Xml("<a b='x&#9;y&#10;z&quot;'/>", "omit-xml-declaration", "yes"), Is.EqualTo("<a b=\"x&#x9;y&#xA;z&quot;\"/>"));

    [Test]
    public void Xml_EscapesNelAndLineSeparator() =>
        Assert.That(Xml("<a>&#x85;&#x2028;</a>", "omit-xml-declaration", "yes"), Is.EqualTo("<a>&#x85;&#x2028;</a>"));

    [Test]
    public void Xml_CharactersOutsideTheEncodingBecomeReferences() =>
        Assert.That(Xml("<a b='é€'>é€</a>", "omit-xml-declaration", "yes", "encoding", "us-ascii"), Is.EqualTo("<a b=\"&#xE9;&#x20AC;\">&#xE9;&#x20AC;</a>"));

    [Test]
    public void Xml_CharactersOutsideTheEncodingInCommentsFail() =>
        Assert.That(ErrorOf(() => Xml("<a><!--é--></a>", "encoding", "us-ascii")), Is.EqualTo("SERE0008"));

    [Test]
    public void Xml_NormalizationForm() =>
        Assert.That(Xml("<a>é</a>", "omit-xml-declaration", "yes", "normalization-form", "NFC"), Is.EqualTo("<a>é</a>"));

    [Test]
    public void Xml_StandaloneNeedsOneRoot()
    {
        NodeItem a = Parse("<a/>"), b = Parse("<b/>");
        Assert.That(ErrorOf(() => Serializer.ToString(new Item[] { a, b }, Options("standalone", "yes"))), Is.EqualTo("SEPM0004"));
    }

    [Test]
    public void Html_VoidElementsAndBooleanAttributes() =>
        Assert.That(Xml("<p><br/><input selected='selected' name='n'/><i/></p>", "method", "html"), Is.EqualTo("<p><br><input selected name=\"n\"><i></i></p>"));

    [Test]
    public void Html_ScriptIsNotEscaped() =>
        Assert.That(Xml("<script>if (a &lt; b &amp;&amp; c) {}</script>", "method", "html"), Is.EqualTo("<script>if (a < b && c) {}</script>"));

    [Test]
    public void Html_EscapesUriAttributes() =>
        Assert.That(Xml("<a href='é.html'/>", "method", "html"), Is.EqualTo("<a href=\"%C3%A9.html\"></a>"));

    [Test]
    public void Html_UriEscapingCanBeTurnedOff() =>
        Assert.That(Xml("<a href='é.html'/>", "method", "html", "escape-uri-attributes", "no"), Is.EqualTo("<a href=\"é.html\"></a>"));

    [Test]
    public void Html_AmpersandBeforeBraceInAttribute() =>
        Assert.That(Xml("<a href='x&amp;{y}&amp;z'/>", "method", "html"), Is.EqualTo("<a href=\"x&{y}&amp;z\"></a>"));

    [Test]
    public void Html_ContentTypeMeta() =>
        Assert.That(Xml("<html><head><title>t</title></head></html>", "method", "html"), Is.EqualTo("<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=UTF-8\"><title>t</title></head></html>"));

    [Test]
    public void Html_ContentTypeMetaCanBeLeftOut() =>
        Assert.That(Xml("<html><head/></html>", "method", "html", "include-content-type", "no"), Is.EqualTo("<html><head></head></html>"));

    [Test]
    public void Html_Doctype() =>
        Assert.That(Xml("<html/>", "method", "html", "doctype-public", "-//W3C//DTD HTML 4.01//EN", "doctype-system", "http://www.w3.org/TR/html4/strict.dtd"), Is.EqualTo("<!DOCTYPE html PUBLIC \"-//W3C//DTD HTML 4.01//EN\" \"http://www.w3.org/TR/html4/strict.dtd\"><html></html>"));

    [Test]
    public void Html_ProcessingInstructionEndsWithGreaterThan() =>
        Assert.That(Xml("<a><?t d?></a>", "method", "html"), Is.EqualTo("<a><?t d></a>"));

    [Test]
    public void Xhtml_EmptyElements() =>
        Assert.That(Xml("<p xmlns='http://www.w3.org/1999/xhtml'><br/><i/></p>", "method", "xhtml", "omit-xml-declaration", "yes"), Is.EqualTo("<p xmlns=\"http://www.w3.org/1999/xhtml\"><br /><i></i></p>"));

    [Test]
    public void Xhtml_ElementsOutsideTheNamespaceAreXml() =>
        Assert.That(Xml("<p><br/><i/></p>", "method", "xhtml", "omit-xml-declaration", "yes"), Is.EqualTo("<p><br/><i/></p>"));

    [Test]
    public void Text_StringValueOfTextNodes() =>
        Assert.That(Xml("<a>x<b>y</b><!--c--></a>", "method", "text"), Is.EqualTo("xy"));

    [Test]
    public void Text_CharacterNotInEncodingFails() =>
        Assert.That(ErrorOf(() => Xml("<a>é</a>", "method", "text", "encoding", "us-ascii")), Is.EqualTo("SERE0008"));

    [Test]
    public void Sequence_AtomicValuesAreSeparatedBySpaces()
    {
        Item[] items = { new StringValue("a", BuiltInTypes.String), new StringValue("b", BuiltInTypes.String), Parse("<c/>"), new StringValue("d", BuiltInTypes.String) };
        Assert.That(Serializer.ToString(items, Options("omit-xml-declaration", "yes")), Is.EqualTo("a b<c/>d"));
    }

    [Test]
    public void Sequence_DocumentNodesAreReplacedByTheirChildren() =>
        Assert.That(Serializer.ToString(new Item[] { Parse("<a/>"), Parse("<b/>") }, Options("omit-xml-declaration", "yes")), Is.EqualTo("<a/><b/>"));

    [Test]
    public void Sequence_Empty() => Assert.That(Serializer.ToString(System.Array.Empty<Item>(), Options()), Is.EqualTo(string.Empty));

    [Test]
    public void Sequence_AttributeIsAnError()
    {
        NodeItem attribute = NodeAxes.Select(NodeAxes.Select(Parse("<a b='1'/>"), Axis.Child).First(), Axis.Attribute).First();
        Assert.That(ErrorOf(() => Serializer.ToString(new Item[] { attribute }, Options())), Is.EqualTo("SENR0001"));
    }

    [Test]
    public void Stream_WritesTheEncodingAndByteOrderMark()
    {
        using var stream = new MemoryStream();
        Serializer.Write(new Item[] { Parse("<a>x</a>") }, stream, Options("omit-xml-declaration", "yes", "byte-order-mark", "yes"));
        Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'<', (byte)'a', (byte)'>', (byte)'x', (byte)'<', (byte)'/', (byte)'a', (byte)'>' }));
    }

    [TestCase("indent", "maybe")]
    [TestCase("omit-xml-declaration", "true")]
    [TestCase("standalone", "perhaps")]
    [TestCase("method", "json")]
    [TestCase("normalization-form", "N F X")]
    public void Parameters_Invalid(string name, string value) =>
        Assert.That(ErrorOf(() => Options(name, value)), Is.EqualTo("SEPM0016"));

    [Test]
    public void Parameters_UnsupportedEncoding() => Assert.That(ErrorOf(() => Options("encoding", "no-such-encoding")), Is.EqualTo("SESU0007"));

    [Test]
    public void Parameters_FullyNormalizedIsNotSupported() => Assert.That(ErrorOf(() => Options("normalization-form", "fully-normalized")), Is.EqualTo("SESU0011"));

    [Test]
    public void Parameters_UnknownNormalizationFormNameIsNotSupported() => Assert.That(ErrorOf(() => Options("normalization-form", "NFX")), Is.EqualTo("SESU0011"));

    [Test]
    public void Parameters_UndeclarePrefixesNeedsXml11() => Assert.That(ErrorOf(() => Options("undeclare-prefixes", "yes")), Is.EqualTo("SEPM0010"));
}
