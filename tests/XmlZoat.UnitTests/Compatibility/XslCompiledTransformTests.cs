using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.XPath;
using BclXsltCompileException = System.Xml.Xsl.XsltCompileException;
using BclXsltException = System.Xml.Xsl.XsltException;
using XmlZoat.Compatibility;

namespace XmlZoat.UnitTests.Compatibility;

/// <summary>The <see cref="XslCompiledTransform"/> facade (design.md Section 10, "XslCompiledTransform drop-in facade").</summary>
[TestFixture]
public class XslCompiledTransformTests
{
    private const string Xsl = "http://www.w3.org/1999/XSL/Transform";

    private static string Sheet(string body, string version = "1.0", string output = "<xsl:output method='xml' omit-xml-declaration='yes'/>") =>
        "<xsl:stylesheet version='" + version + "' xmlns:xsl='" + Xsl + "' xmlns:msxsl='urn:schemas-microsoft-com:xslt' xmlns:ext='urn:ext' exclude-result-prefixes='msxsl ext'>" + output + body + "</xsl:stylesheet>";

    private static XslCompiledTransform Load(string stylesheet, XsltSettings? settings = null, CompatibilityProfile profile = CompatibilityProfile.Spec)
    {
        var transform = new XslCompiledTransform(profile);
        using XmlReader reader = XmlReader.Create(new StringReader(stylesheet));
        transform.Load(reader, settings, null);
        return transform;
    }

    private static string ToText(XslCompiledTransform transform, string input, XsltArgumentList? arguments = null)
    {
        var output = new StringWriter();
        using XmlReader reader = XmlReader.Create(new StringReader(input));
        transform.Transform(reader, arguments, output);
        return output.ToString();
    }

    private static string ToXml(XslCompiledTransform transform, string input, XsltArgumentList? arguments = null)
    {
        var output = new StringWriter();
        using (XmlWriter writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment }))
        using (XmlReader reader = XmlReader.Create(new StringReader(input)))
        {
            transform.Transform(reader, arguments, writer);
        }

        return output.ToString();
    }

    public sealed class Ext
    {
        public string Greeting { get; set; } = "hello ";

        public string Hello(string name) => Greeting + name;
    }

    [Test]
    public void Transform_ToTextWriter_Serializes() =>
        Assert.That(ToText(Load(Sheet("<xsl:template match='/'><out><xsl:value-of select='count(//i)'/></out></xsl:template>")), "<a><i/><i/></a>"), Is.EqualTo("<out>2</out>"));

    [Test]
    public void Transform_ToXmlWriter_WritesElementsAttributesAndNamespaces() =>
        Assert.That(
            ToXml(Load(Sheet("<xsl:template match='/'><p:out xmlns:p='urn:p' a='1'><xsl:comment>c</xsl:comment><xsl:processing-instruction name='pi'>x</xsl:processing-instruction>t</p:out></xsl:template>")), "<a/>"),
            Is.EqualTo("<p:out a=\"1\" xmlns:p=\"urn:p\"><!--c--><?pi x?>t</p:out>"));

    [Test]
    public void Transform_ToStream_UsesTheOutputEncoding()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><out>é</out></xsl:template>", output: "<xsl:output method='xml' encoding='ISO-8859-1' omit-xml-declaration='yes'/>"));
        var stream = new MemoryStream();
        using (XmlReader reader = XmlReader.Create(new StringReader("<a/>")))
        {
            transform.Transform(reader, null, stream);
        }

        Assert.That(stream.ToArray(), Is.EqualTo(Encoding.GetEncoding("ISO-8859-1").GetBytes("<out>é</out>")));
    }

    [Test]
    public void Transform_FromAnXPathDocument_Works()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><xsl:value-of select='/a/@n'/></xsl:template>", output: "<xsl:output method='text'/>"));
        var document = new XmlDocument { XmlResolver = null };
        using (XmlReader source = XmlReader.Create(new StringReader("<a n='7'/>")))
        {
            document.Load(source);
        }

        var output = new StringWriter();
        transform.Transform(document, null, output);
        Assert.That(output.ToString(), Is.EqualTo("7"));
    }

    [Test]
    public void Parameters_OfEachKind_AreBound()
    {
        XslCompiledTransform transform = Load(Sheet(
            "<xsl:param name='s'/><xsl:param name='n'/><xsl:param name='b'/><xsl:param name='ns' xmlns:x='x'/><xsl:template match='/'><xsl:value-of select=\"concat($s, '|', $n + 1, '|', $b)\"/></xsl:template>",
            output: "<xsl:output method='text'/>"));
        var arguments = new XsltArgumentList();
        arguments.AddParam("s", string.Empty, "text");
        arguments.AddParam("n", string.Empty, 41.0);
        arguments.AddParam("b", string.Empty, true);
        Assert.That(ToText(transform, "<a/>", arguments), Is.EqualTo("text|42|true"));
    }

    [Test]
    public void ExtensionObject_IsCalledByNamespace()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><xsl:value-of select=\"ext:Hello('x')\"/></xsl:template>", output: "<xsl:output method='text'/>"));
        var arguments = new XsltArgumentList();
        arguments.AddExtensionObject("urn:ext", new Ext());
        Assert.That(ToText(transform, "<a/>", arguments), Is.EqualTo("hello x"));
    }

    [Test]
    public void Messages_RaiseTheEvent()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><xsl:message>note</xsl:message>done</xsl:template>", output: "<xsl:output method='text'/>"));
        var arguments = new XsltArgumentList();
        string? seen = null;
        arguments.XsltMessageEncountered += (_, e) => seen = e.Message;
        ToText(transform, "<a/>", arguments);
        Assert.That(seen, Is.EqualTo("note"));
    }

    [Test]
    public void MsxslNodeSet_Works()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><xsl:variable name='f'><i/><i/></xsl:variable><xsl:value-of select='count(msxsl:node-set($f)/i)'/></xsl:template>", output: "<xsl:output method='text'/>"));
        Assert.That(ToText(transform, "<a/>"), Is.EqualTo("2"));
    }

    [Test]
    public void Stylesheet20_AlsoRuns() =>
        Assert.That(ToText(Load(Sheet("<xsl:template match='/'><xsl:sequence select='(1 to 3)'/></xsl:template>", "2.0", "<xsl:output method='text'/>")), "<a/>"), Is.EqualTo("1 2 3"));

    [Test]
    public void OutputSettings_FollowXslOutput()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'/>", output: "<xsl:output method='xml' indent='yes' omit-xml-declaration='yes' encoding='ISO-8859-1'/>"));
        Assert.That(transform.OutputSettings!.Indent, Is.True);
        Assert.That(transform.OutputSettings.OmitXmlDeclaration, Is.True);
        Assert.That(transform.OutputSettings.Encoding.WebName, Is.EqualTo("iso-8859-1"));
    }

    [Test]
    public void Load_WithAStaticError_ThrowsXsltCompileException()
    {
        BclXsltCompileException ex = Assert.Throws<BclXsltCompileException>(() => Load(Sheet("<xsl:template match='/'><xsl:value-of select='1 +'/></xsl:template>")))!;
        Assert.That(ex, Is.InstanceOf<BclXsltException>());
    }

    [Test]
    public void Transform_WithADynamicError_ThrowsXsltException()
    {
        XslCompiledTransform transform = Load(Sheet("<xsl:template match='/'><xsl:message terminate='yes'>stop</xsl:message></xsl:template>"));
        Assert.Catch<BclXsltException>(() => ToText(transform, "<a/>"));
    }

    [Test]
    public void Transform_BeforeLoad_IsInvalidOperation() =>
        Assert.Throws<InvalidOperationException>(() => ToText(new XslCompiledTransform(), "<a/>"));

    [Test]
    public void Script_Disabled_IsAnXsltException() =>
        Assert.Catch<BclXsltException>(() => Load(Sheet("<msxsl:script language='C#' implements-prefix='ext'>public string F() { return \"\"; }</msxsl:script>")));

    [Test]
    public void Script_Enabled_IsNotSupported() =>
        Assert.Throws<NotSupportedException>(() => Load(Sheet("<msxsl:script language='C#' implements-prefix='ext'>x</msxsl:script>"), XsltSettings.TrustedXslt));

    [Test]
    public void LoadType_IsNotSupported() =>
        Assert.Throws<NotSupportedException>(() => new XslCompiledTransform().Load(typeof(object)));

    [Test]
    public void DocumentFunction_Disabled_ReadsNothing()
    {
        string path = Path.Combine(Path.GetTempPath(), "xmlzoat-doc-" + Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(path, "<d>data</d>");
        try
        {
            string body = "<xsl:template match='/'><xsl:value-of select=\"document('" + new Uri(path).AbsoluteUri + "')/d\"/></xsl:template>";
            XslCompiledTransform off = Load(Sheet(body, output: "<xsl:output method='text'/>"));
            XslCompiledTransform on = Load(Sheet(body, output: "<xsl:output method='text'/>"), new XsltSettings(true, false));
            Assert.That(ToText(on, "<a/>"), Is.EqualTo("data"));
            Assert.Catch<BclXsltException>(() => ToText(off, "<a/>"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Transform_FromUriToFile_Works()
    {
        string dir = Path.Combine(Path.GetTempPath(), "xmlzoat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "s.xsl"), Sheet("<xsl:template match='/'><o><xsl:value-of select='/a'/></o></xsl:template>"));
            File.WriteAllText(Path.Combine(dir, "in.xml"), "<a>v</a>");
            var transform = new XslCompiledTransform();
            transform.Load(Path.Combine(dir, "s.xsl"));
            transform.Transform(Path.Combine(dir, "in.xml"), Path.Combine(dir, "out.xml"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "out.xml")), Is.EqualTo("<o>v</o>"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public void MatchBcl_RaisesTheRecoverableErrors()
    {
        const string Body = "<xsl:template match='/'><e>text<xsl:attribute name='a'>v</xsl:attribute></e></xsl:template>";
        Assert.That(ToText(Load(Sheet(Body)), "<a/>"), Is.EqualTo("<e>text</e>"));
        Assert.Catch<BclXsltException>(() => ToText(Load(Sheet(Body), null, CompatibilityProfile.MatchBcl), "<a/>"));
    }
}
