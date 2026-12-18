using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using BclTransform = System.Xml.Xsl.XslCompiledTransform;
using BclXsltException = System.Xml.Xsl.XsltException;
using XmlZoat.Compatibility;

namespace XmlZoat.UnitTests.Differential;

/// <summary>
/// Differential suite for XSLT 1.0 (docs/design.md Section 14): every stylesheet of the corpus runs through
/// <c>System.Xml.Xsl.XslCompiledTransform</c> and through <see cref="XmlZoat.Compatibility.XslCompiledTransform"/>, and the serialized
/// results must be identical, or both must fail. Known disagreements are listed in <see cref="KnownDifferences"/> with a reason and are
/// recorded in docs/compatibility.md. The suite runs on net8.0 and net48 because System.Xml can differ between them.
/// </summary>
[TestFixture]
[Category("Differential")]
public class XsltDifferentialTests
{
    private const string Library =
        "<lib><book id='b1' year='1999'><title>Alpha</title><price>10.50</price><tag>x</tag><tag>y</tag></book>" +
        "<book id='b2' year='2005'><title>Beta &amp; Co</title><price>7</price><tag>y</tag></book>" +
        "<book id='b3' year='2010'><title>Gamma</title><price>abc</price></book>" +
        "<note>mixed <b>bold</b> text<!-- c --><?pi body?></note><empty/><ws>  a  b  </ws></lib>";

    private const string Head = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:msxsl='urn:schemas-microsoft-com:xslt' xmlns:exsl='http://exslt.org/common' exclude-result-prefixes='msxsl exsl'>";

    private static string Style(string body, string output = "<xsl:output method='xml' omit-xml-declaration='yes'/>") => Head + output + body + "</xsl:stylesheet>";

    private static string Text(string body) => Style(body, "<xsl:output method='text'/>");

    /// <summary>Stylesheets on which the BCL class and the specification disagree; the row asserts the specified output with the reason.</summary>
    private const string EmptyElementForm = "The BCL writes an empty element as '<e />' (with a space); the XML serializer writes '<e/>'. Both are well-formed and equal as XML.";

    private static readonly Dictionary<string, string> SpecDifferences = new()
    {
        ["avt"] = EmptyElementForm,
        ["copy-identity"] = EmptyElementForm,
        ["rtf-copy"] = EmptyElementForm,
        ["attribute-sets"] = EmptyElementForm,
        ["namespace-literal"] = EmptyElementForm,
        ["avt-number"] = EmptyElementForm,
        ["attribute-instruction-number"] = EmptyElementForm,
        ["whitespace-in-stylesheet"] = EmptyElementForm,
        ["doctype"] = EmptyElementForm,
        ["xml-declaration"] = EmptyElementForm + " Written to a TextWriter, the BCL declares encoding='utf-16'; the serializer declares the encoding of xsl:output.",
        ["indent"] = EmptyElementForm + " The BCL indents with the platform newline; the serializer uses a line feed.",
        ["html-output"] = "The BCL indents html output with the platform newline, and writes a Content-Type meta element in upper case; the serializer indents with a line feed (XSLT 1.0 §16.2: indent defaults to yes for html).",
        ["html-method"] = "The BCL adds a Content-Type meta element in upper case with charset utf-16 and writes META; the serializer writes meta with the output encoding.",
        ["copy-of"] = "XSLT 1.0 §7.1.3: adding an attribute after other content is an error a processor may recover from; the BCL raises it, Spec ignores it.",
        ["error-attribute-after-child"] = "XSLT 1.0 §7.1.3: as above.",
    };

    private static readonly Dictionary<string, (string Expected, string Reason)> KnownDifferences = new()
    {
        ["sort-case-order"] = ("Alpha;Beta & Co;Gamma;", "The BCL class throws for case-order='upper-first' (IndexOutOfRangeException on Windows, PlatformNotSupportedException on Linux); XmlZoat sorts as XSLT 1.0 §10 describes."),
        ["text-escaping"] = ("XsltNotImplementedException", "xsl:text and xsl:value-of with disable-output-escaping are not implemented; the BCL class writes the text unescaped (docs/conformance.md)."),
    };

    public static IEnumerable<TestCaseData> Corpus()
    {
        // ---- Templates, modes, priorities (XSLT 1.0 §5) ----
        yield return Case("literal-copy", Style("<xsl:template match='/'><out a='1'><xsl:value-of select='count(//book)'/></out></xsl:template>"));
        yield return Case("builtin-rules", Text("<xsl:template match='price'>[<xsl:value-of select='.'/>]</xsl:template>"));
        yield return Case("priority", Text("<xsl:template match='book'>B</xsl:template><xsl:template match='book[@id=\"b2\"]'>X</xsl:template><xsl:template match='*' priority='-5'>*</xsl:template><xsl:template match='/'><xsl:apply-templates select='//book'/></xsl:template>"));
        yield return Case("modes", Text("<xsl:template match='/'><xsl:apply-templates select='//title'/>|<xsl:apply-templates select='//title' mode='u'/></xsl:template><xsl:template match='title'><xsl:value-of select='.'/></xsl:template><xsl:template match='title' mode='u'><xsl:value-of select='translate(., \"abcdefghijklmnopqrstuvwxyz\", \"ABCDEFGHIJKLMNOPQRSTUVWXYZ\")'/></xsl:template>"));
        yield return Case("import-precedence", Text("<xsl:template match='/'><xsl:apply-templates select='//tag[1]'/></xsl:template><xsl:template match='tag'>T</xsl:template>"));
        yield return Case("named-template-params", Text("<xsl:template name='t'><xsl:param name='a' select='1'/><xsl:param name='b'>two</xsl:param><xsl:value-of select='$a'/>-<xsl:value-of select='$b'/></xsl:template><xsl:template match='/'><xsl:call-template name='t'/>|<xsl:call-template name='t'><xsl:with-param name='a' select='5'/></xsl:call-template></xsl:template>"));
        yield return Case("recursion", Text("<xsl:template name='f'><xsl:param name='n'/><xsl:param name='acc' select='1'/><xsl:choose><xsl:when test='$n &lt;= 1'><xsl:value-of select='$acc'/></xsl:when><xsl:otherwise><xsl:call-template name='f'><xsl:with-param name='n' select='$n - 1'/><xsl:with-param name='acc' select='$acc * $n'/></xsl:call-template></xsl:otherwise></xsl:choose></xsl:template><xsl:template match='/'><xsl:call-template name='f'><xsl:with-param name='n' select='10'/></xsl:call-template></xsl:template>"));

        // ---- Instructions (§7, §8, §9) ----
        yield return Case("for-each-sort", Text("<xsl:template match='/'><xsl:for-each select='//book'><xsl:sort select='title' order='descending'/><xsl:value-of select='@id'/>,</xsl:for-each></xsl:template>"));
        yield return Case("sort-number", Text("<xsl:template match='/'><xsl:for-each select='//price'><xsl:sort select='.' data-type='number'/><xsl:value-of select='.'/>;</xsl:for-each></xsl:template>"));
        yield return Case("if-choose", Text("<xsl:template match='/'><xsl:for-each select='//book'><xsl:choose><xsl:when test='price &gt; 8'>hi</xsl:when><xsl:when test='price = 7'>seven</xsl:when><xsl:otherwise>?</xsl:otherwise></xsl:choose><xsl:if test='position() != last()'>,</xsl:if></xsl:for-each></xsl:template>"));
        yield return Case("element-attribute", Style("<xsl:template match='/'><xsl:element name='e{1+1}'><xsl:attribute name='a'>v<xsl:value-of select='1'/></xsl:attribute><xsl:text>t</xsl:text></xsl:element></xsl:template>"));
        yield return Case("avt", Style("<xsl:template match='/'><xsl:for-each select='//book'><i id='{@id}' y='{@year + 1}' lit='{{x}}'/></xsl:for-each></xsl:template>"));
        yield return Case("comment-pi", Style("<xsl:template match='/'><o><xsl:comment>c</xsl:comment><xsl:processing-instruction name='p'>d</xsl:processing-instruction></o></xsl:template>"));
        yield return Case("copy-identity", Style("<xsl:template match='@*|node()'><xsl:copy><xsl:apply-templates select='@*|node()'/></xsl:copy></xsl:template>"));
        yield return Case("copy-of", Style("<xsl:template match='/'><o><xsl:copy-of select='//book[1]'/><xsl:copy-of select='//book[2]/@id'/><xsl:copy-of select='1+1'/></o></xsl:template>"));
        yield return Case("variables-scope", Text("<xsl:variable name='g' select='\"G\"'/><xsl:template match='/'><xsl:variable name='l' select='count(//book)'/><xsl:value-of select='concat($g, $l)'/></xsl:template>"));
        yield return Case("rtf-string", Text("<xsl:template match='/'><xsl:variable name='f'><a>1</a><b>2</b></xsl:variable><xsl:value-of select='$f'/>|<xsl:value-of select='string-length($f)'/></xsl:template>"));
        yield return Case("rtf-copy", Style("<xsl:template match='/'><o><xsl:variable name='f'><a>1</a><b/></xsl:variable><xsl:copy-of select='$f'/></o></xsl:template>"));
        yield return Case("node-set-ext", Text("<xsl:template match='/'><xsl:variable name='f'><i>1</i><i>2</i><i>3</i></xsl:variable><xsl:value-of select='sum(msxsl:node-set($f)/i)'/></xsl:template>"));
        yield return Case("exsl-node-set", Text("<xsl:template match='/'><xsl:variable name='f'><i>4</i><i>5</i></xsl:variable><xsl:value-of select='count(exsl:node-set($f)/i)'/></xsl:template>"));
        yield return Case("attribute-sets", Style("<xsl:attribute-set name='s'><xsl:attribute name='x'>1</xsl:attribute></xsl:attribute-set><xsl:template match='/'><o xsl:use-attribute-sets='s'/></xsl:template>"));
        yield return Case("message-continues", Text("<xsl:template match='/'>a<xsl:message>m</xsl:message>b</xsl:template>"));

        // ---- Keys, numbering, formatting (§12, §7.7) ----
        yield return Case("key", Text("<xsl:key name='k' match='book' use='@year'/><xsl:template match='/'><xsl:value-of select='key(\"k\", \"2005\")/title'/></xsl:template>"));
        yield return Case("key-multi", Text("<xsl:key name='t' match='book' use='tag'/><xsl:template match='/'><xsl:value-of select='count(key(\"t\", \"y\"))'/></xsl:template>"));
        yield return Case("number-single", Text("<xsl:template match='book'><xsl:number/>.</xsl:template><xsl:template match='text()'/>"));
        yield return Case("number-format", Text("<xsl:template match='/'><xsl:for-each select='//book'><xsl:number value='position()' format='i'/><xsl:number value='position()' format='A'/><xsl:number value='position() * 1000' format='1' grouping-separator=',' grouping-size='3'/>;</xsl:for-each></xsl:template>"));
        yield return Case("number-level-any", Text("<xsl:template match='tag'><xsl:number level='any' count='tag'/>,</xsl:template><xsl:template match='text()'/>"));
        yield return Case("format-number", Text("<xsl:template match='/'><xsl:value-of select='format-number(1234.567, \"#,##0.00\")'/>|<xsl:value-of select='format-number(-5, \"0.0;(0.0)\")'/>|<xsl:value-of select='format-number(0.25, \"0%\")'/></xsl:template>"));
        yield return Case("decimal-format", Text("<xsl:decimal-format name='eu' decimal-separator=',' grouping-separator='.'/><xsl:template match='/'><xsl:value-of select='format-number(1234.5, \"#.##0,00\", \"eu\")'/></xsl:template>"));

        // ---- Whitespace and output (§3.4, §16) ----
        yield return Case("strip-space", Style("<xsl:strip-space elements='*'/><xsl:template match='/'><o><xsl:copy-of select='//ws'/></o></xsl:template>"));
        yield return Case("preserve-space", Style("<xsl:strip-space elements='*'/><xsl:preserve-space elements='ws'/><xsl:template match='/'><o><xsl:copy-of select='//ws'/></o></xsl:template>"));
        yield return Case("text-escaping", Style("<xsl:template match='/'><o>&lt;&amp;<xsl:value-of select='//book[2]/title'/><xsl:text disable-output-escaping='yes'>&amp;lt;</xsl:text></o></xsl:template>"));
        yield return Case("html-output", Style("<xsl:template match='/'><html><body><br/><p class='x'>t</p><script>if (1 &lt; 2) {}</script></body></html></xsl:template>", "<xsl:output method='html'/>"));
        yield return Case("xml-declaration", Style("<xsl:template match='/'><o/></xsl:template>", "<xsl:output method='xml' encoding='UTF-8'/>"));
        yield return Case("indent", Style("<xsl:template match='/'><o><a><b/></a><c>t</c></o></xsl:template>", "<xsl:output method='xml' indent='yes' omit-xml-declaration='yes'/>"));
        yield return Case("doctype", Style("<xsl:template match='/'><o/></xsl:template>", "<xsl:output method='xml' doctype-system='o.dtd' omit-xml-declaration='yes'/>"));
        yield return Case("cdata", Style("<xsl:template match='/'><o><c>a&lt;b</c></o></xsl:template>", "<xsl:output method='xml' omit-xml-declaration='yes' cdata-section-elements='c'/>"));
        yield return Case("namespace-literal", Style("<xsl:template match='/'><p:o xmlns:p='urn:p' xmlns:q='urn:q'><p:i/><q:i/></p:o></xsl:template>"));
        yield return Case("namespace-alias", Style("<xsl:namespace-alias stylesheet-prefix='a' result-prefix='b'/><xsl:template match='/'><a:o xmlns:a='urn:a' xmlns:b='urn:b'/></xsl:template>"));

        // ---- Functions (XPath 1.0 §4 and XSLT §12) ----
        yield return Case("string-functions", Text("<xsl:template match='/'><xsl:value-of select='concat(substring(\"abcdef\", 2, 3), \"|\", substring-before(\"a-b\", \"-\"), \"|\", substring-after(\"a-b\", \"-\"), \"|\", normalize-space(\"  a   b \"), \"|\", translate(\"abc\", \"ab\", \"X\"), \"|\", starts-with(\"abc\", \"ab\"), contains(\"abc\", \"d\"))'/></xsl:template>"));
        yield return Case("number-functions", Text("<xsl:template match='/'><xsl:value-of select='concat(round(2.5), \"|\", round(-2.5), \"|\", floor(-1.5), \"|\", ceiling(1.2), \"|\", 7 mod 3, \"|\", -7 mod 3, \"|\", 1 div 0, \"|\", number(\"x\"), \"|\", sum(//price))'/></xsl:template>"));
        yield return Case("boolean-conversions", Text("<xsl:template match='/'><xsl:value-of select='concat(boolean(//nothing), boolean(//book), boolean(\"\"), boolean(0), boolean(\"false\"), not(1))'/></xsl:template>"));
        yield return Case("node-set-compare", Text("<xsl:template match='/'><xsl:value-of select='concat(//price = 7, \"|\", //price &lt; 8, \"|\", //tag = \"y\", \"|\", //nothing = //nothing)'/></xsl:template>"));
        yield return Case("position-last", Text("<xsl:template match='/'><xsl:for-each select='//book[position() &gt; 1]'><xsl:value-of select='concat(position(), \"/\", last(), \" \")'/></xsl:for-each></xsl:template>"));
        yield return Case("axes", Text("<xsl:template match='/'><xsl:value-of select='concat(count(//tag/ancestor::*), \"|\", count(//book[1]/following-sibling::*), \"|\", count(//tag[1]/preceding::*), \"|\", name(//price/parent::*))'/></xsl:template>"));
        yield return Case("id-name-functions", Text("<xsl:template match='/'><xsl:value-of select='concat(name(/*), local-name(//book[1]/@id), namespace-uri(/*), count(//comment()), count(//processing-instruction()))'/></xsl:template>"));
        yield return Case("system-property", Text("<xsl:template match='/'><xsl:value-of select='system-property(\"xsl:version\")'/>|<xsl:value-of select='system-property(\"xsl:vendor\") != \"\"'/>|<xsl:value-of select='function-available(\"key\")'/>|<xsl:value-of select='element-available(\"xsl:number\")'/></xsl:template>"));
        yield return Case("msxsl-functions", Text("<xsl:template match='/'><xsl:value-of select='msxsl:string-compare(\"a\", \"b\")'/>|<xsl:value-of select='msxsl:number(\" 4 \")'/>|<xsl:value-of select='msxsl:local-name(\"p:x\")'/>|<xsl:value-of select='msxsl:format-date(\"2020-03-04\", \"yyyy/MM/dd\")'/></xsl:template>"));
        yield return Case("current-function", Text("<xsl:template match='/'><xsl:for-each select='//book'><xsl:value-of select='count(//book[@year &lt; current()/@year])'/>,</xsl:for-each></xsl:template>"));

        // ---- Conversions and output of numbers (XPath 1.0 §4) ----
        yield return Case("value-of-first-node-only", Text("<xsl:template match='/'><xsl:value-of select='//title'/></xsl:template>"));
        yield return Case("number-to-string", Text("<xsl:template match='/'><xsl:value-of select='1000000 * 1000'/>|<xsl:value-of select='0.000001'/>|<xsl:value-of select='1 div 3'/>|<xsl:value-of select='-0.5 * 0'/>|<xsl:value-of select='123456789012345678'/>|<xsl:value-of select='2 div 0'/>|<xsl:value-of select='-1 div 0'/>|<xsl:value-of select='0 div 0'/></xsl:template>"));
        yield return Case("avt-number", Style("<xsl:template match='/'><o a='{10000000 * 10}' b='{1 div 4}' c='{true()}' d='{//book[1]/price}'/></xsl:template>"));
        yield return Case("attribute-instruction-number", Style("<xsl:template match='/'><o><xsl:attribute name='n'><xsl:value-of select='5000000 + 0.5'/></xsl:attribute></o></xsl:template>"));
        yield return Case("sort-two-keys", Text("<xsl:template match='/'><xsl:for-each select='//book'><xsl:sort select='count(tag)' order='descending'/><xsl:sort select='title'/><xsl:value-of select='@id'/> </xsl:for-each></xsl:template>"));
        yield return Case("sort-case-order", Text("<xsl:template match='/'><xsl:for-each select='//title'><xsl:sort select='.' case-order='upper-first'/><xsl:value-of select='.'/>;</xsl:for-each></xsl:template>"));
        yield return Case("apply-templates-params", Text("<xsl:template match='/'><xsl:apply-templates select='//book[1]'><xsl:with-param name='p' select='\"Z\"'/></xsl:apply-templates></xsl:template><xsl:template match='book'><xsl:param name='p' select='\"d\"'/><xsl:value-of select='concat(@id, $p)'/></xsl:template>"));
        yield return Case("nested-apply", Text("<xsl:template match='note'>N[<xsl:apply-templates/>]</xsl:template><xsl:template match='b'><xsl:apply-templates/>!</xsl:template><xsl:template match='/'><xsl:apply-templates select='//note'/></xsl:template>"));
        yield return Case("whitespace-in-stylesheet", Style("<xsl:template match='/'>\n   <o>\n  <xsl:text> </xsl:text>\n  <i/>\n </o>\n</xsl:template>"));
        yield return Case("fallback-forwards", Style("<xsl:template match='/'><o><xsl:future><xsl:fallback>fb</xsl:fallback></xsl:future></o></xsl:template>").Replace("version='1.0'", "version='1.1'"));
        yield return Case("generate-id-stable", Text("<xsl:template match='/'><xsl:value-of select='generate-id(//book[1]) = generate-id(//book[1])'/>|<xsl:value-of select='generate-id(//book[1]) = generate-id(//book[2])'/></xsl:template>"));
        yield return Case("union-document-order", Text("<xsl:template match='/'><xsl:for-each select='//price | //title'><xsl:value-of select='name()'/>,</xsl:for-each></xsl:template>"));
        yield return Case("predicates-nested", Text("<xsl:template match='/'><xsl:value-of select='count(//book[tag[. = \"y\"]][price &gt; 5])'/></xsl:template>"));
        yield return Case("text-nodes-mixed", Text("<xsl:template match='note'><xsl:value-of select='.'/>|<xsl:value-of select='count(text())'/></xsl:template><xsl:template match='/'><xsl:apply-templates select='//note'/></xsl:template>"));
        yield return Case("xsl-copy-attributes", Style("<xsl:template match='book'><xsl:copy><xsl:copy-of select='@*'/><xsl:value-of select='title'/></xsl:copy></xsl:template><xsl:template match='/'><o><xsl:apply-templates select='//book'/></o></xsl:template>"));
        yield return Case("choose-number-compare", Text("<xsl:template match='/'><xsl:for-each select='//price'><xsl:choose><xsl:when test='. = .'>eq</xsl:when><xsl:otherwise>NaN</xsl:otherwise></xsl:choose>,</xsl:for-each></xsl:template>"));
        yield return Case("global-param-default", Text("<xsl:param name='p' select='\"def\"'/><xsl:template match='/'><xsl:value-of select='$p'/></xsl:template>"));
        yield return Case("keys-in-apply", Text("<xsl:key name='b' match='book' use='@id'/><xsl:template match='/'><xsl:apply-templates select='key(\"b\", \"b3\")'/></xsl:template><xsl:template match='book'><xsl:value-of select='title'/></xsl:template>"));
        yield return Case("number-from-count", Text("<xsl:template match='/'><xsl:for-each select='//tag'><xsl:number count='tag' from='book' level='single' format='a'/>,</xsl:for-each></xsl:template>"));
        yield return Case("html-method", Style("<xsl:template match='/'><html><head><title>t</title></head><body><p>a<br/>b</p><input type='checkbox' checked='checked'/></body></html></xsl:template>", "<xsl:output method='html' indent='no'/>"));

        // ---- Errors that both processors report ----
        yield return Case("error-undeclared-variable", Text("<xsl:template match='/'><xsl:value-of select='$nope'/></xsl:template>"));
        yield return Case("error-bad-xpath", Text("<xsl:template match='/'><xsl:value-of select='1 +'/></xsl:template>"));
        yield return Case("error-terminate", Text("<xsl:template match='/'><xsl:message terminate='yes'>stop</xsl:message></xsl:template>"));
        yield return Case("error-unknown-instruction", Text("<xsl:template match='/'><xsl:nothing/></xsl:template>"));
        yield return Case("error-attribute-after-child", Style("<xsl:template match='/'><o>t<xsl:attribute name='a'>1</xsl:attribute></o></xsl:template>"));
        yield return Case("error-rtf-as-node-set", Text("<xsl:template match='/'><xsl:variable name='f'><i/></xsl:variable><xsl:value-of select='count($f/i)'/></xsl:template>"));
    }

    private static TestCaseData Case(string name, string stylesheet) => new TestCaseData(stylesheet).SetName(name);

    private static string Bcl(string stylesheet, string input, out bool failed)
    {
        failed = false;
        try
        {
            var transform = new BclTransform();
            using (XmlReader style = XmlReader.Create(new StringReader(stylesheet)))
            {
                transform.Load(style);
            }

            var output = new StringWriter();
            using XmlReader source = XmlReader.Create(new StringReader(input));
            transform.Transform(source, null, output);
            return output.ToString();
        }
        catch (Exception ex) when (ex is BclXsltException or XmlException or InvalidOperationException or IndexOutOfRangeException or PlatformNotSupportedException)
        {
            failed = true;
            return ex.GetType().Name;
        }
    }

    private static string Zoat(string stylesheet, string input, CompatibilityProfile profile, out bool failed)
    {
        failed = false;
        try
        {
            var transform = new XslCompiledTransform(profile);
            using (XmlReader style = XmlReader.Create(new StringReader(stylesheet)))
            {
                transform.Load(style);
            }

            var output = new StringWriter();
            using XmlReader source = XmlReader.Create(new StringReader(input));
            transform.Transform(source, null, output);
            return output.ToString();
        }
        catch (Exception ex) when (ex is BclXsltException or XmlException or InvalidOperationException or NotSupportedException)
        {
            failed = true;
            return ex.GetType().Name;
        }
    }

    [TestCaseSource(nameof(Corpus))]
    public void MatchBcl_ProducesTheSameOutputAsTheBclClass(string stylesheet)
    {
        string expected = Bcl(stylesheet, Library, out bool bclFailed);
        string actual = Zoat(stylesheet, Library, CompatibilityProfile.MatchBcl, out bool zoatFailed);
        string name = TestContext.CurrentContext.Test.Name;
        if (KnownDifferences.TryGetValue(name, out (string Expected, string Reason) known))
        {
            Assert.That(actual, Is.EqualTo(known.Expected), known.Reason);
            return;
        }

        Assert.Multiple(() =>
        {
            Assert.That(zoatFailed, Is.EqualTo(bclFailed), "Both must fail or both succeed. BCL: " + expected + " XmlZoat: " + actual);
            if (!bclFailed)
            {
                Assert.That(actual, Is.EqualTo(expected));
            }
        });
    }

    [TestCaseSource(nameof(Corpus))]
    public void Spec_DiffersFromTheBclClassOnlyWhereListed(string stylesheet)
    {
        string name = TestContext.CurrentContext.Test.Name;
        string expected = Bcl(stylesheet, Library, out bool bclFailed);
        string actual = Zoat(stylesheet, Library, CompatibilityProfile.Spec, out bool zoatFailed);
        bool same = zoatFailed == bclFailed && (bclFailed || actual == expected);
        if (SpecDifferences.TryGetValue(name, out string? reason))
        {
            Assert.That(same, Is.False, "The listed difference no longer exists: " + reason);
            return;
        }

        if (KnownDifferences.ContainsKey(name))
        {
            return;
        }

        Assert.That(same, Is.True, "BCL: " + expected + " XmlZoat: " + actual);
    }
}
