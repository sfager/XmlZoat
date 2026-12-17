using System;
using System.Collections.Generic;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>The <c>msxsl</c> and EXSLT common functions and .NET extension objects (design.md Section 10, "Extension and compatibility").</summary>
[TestFixture]
public class XsltExtensionTests
{
    private const string Head =
        "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:msxsl='urn:schemas-microsoft-com:xslt' xmlns:exsl='http://exslt.org/common' xmlns:ext='urn:ext'><xsl:output method='text'/>";

    private static string Style(string select) =>
        Head + "<xsl:template match='/'><xsl:variable name='f'><i>1</i><i>2</i><i>3</i></xsl:variable><xsl:value-of select=\"" + select + "\"/></xsl:template></xsl:stylesheet>";

    private static string Run(string stylesheet, XsltOptions? options = null, Action<XsltTransformer>? configure = null)
    {
        XsltTransformer transformer = XsltExecutable.Compile(stylesheet, options).CreateTransformer();
        configure?.Invoke(transformer);
        return transformer.TransformToString(XdmDocument.Parse("<a/>"));
    }

#pragma warning disable CA1822 // Extension methods are called on an instance, as users write them.
    public sealed class Helper
    {
        public string Shout(string s) => s.ToUpperInvariant();

        public double Twice(double d) => d * 2;

        public bool Both(bool a, bool b) => a && b;

        public int Count(XdmNode[] nodes) => nodes.Length;

        public string Join(string a, string b) => a + b;

        public string Join(string a, string b, string c) => a + b + c;

        public void Nothing()
        {
        }

        public string Fail() => throw new InvalidOperationException("boom");
    }
#pragma warning restore CA1822

    [Test]
    public void MsxslNodeSet_MakesAFragmentUsableAsANodeSet() =>
        Assert.That(Run(Style("count(msxsl:node-set($f)/i)")), Is.EqualTo("3"));

    [Test]
    public void ExslNodeSet_MakesAFragmentUsableAsANodeSet() =>
        Assert.That(Run(Style("sum(exsl:node-set($f)/i)")), Is.EqualTo("6"));

    [Test]
    public void NodeSet_OfAString_IsATreeWithTheText() =>
        Assert.That(Run(Style("string(exsl:node-set('abc'))")), Is.EqualTo("abc"));

    [Test]
    public void ObjectType_NamesTheXPathTypes() =>
        Assert.That(Run(Style("concat(exsl:object-type(1), exsl:object-type('s'), exsl:object-type(true()), exsl:object-type($f), exsl:object-type(/*))")), Is.EqualTo("numberstringbooleanRTFnode-set"));

    [Test]
    public void MsxslNumber_ConvertsAString() =>
        Assert.That(Run(Style("msxsl:number('  12.5 ') + 1")), Is.EqualTo("13.5"));

    [Test]
    public void MsxslLocalName_AndNamespaceUri_ParseAQName() =>
        Assert.That(Run(Style("concat(msxsl:local-name('p:x'), '|', msxsl:namespace-uri('msxsl:x'))")), Is.EqualTo("x|urn:schemas-microsoft-com:xslt"));

    [Test]
    public void MsxslStringCompare_ReturnsTheSign() =>
        Assert.That(Run(Style("concat(msxsl:string-compare('a', 'b'), msxsl:string-compare('b', 'a'), msxsl:string-compare('a', 'A', '', 'i'))")), Is.EqualTo("-110"));

    [Test]
    public void MsxslUtc_ConvertsToUtc() =>
        Assert.That(Run(Style("msxsl:utc('2020-01-02T03:04:05+01:00')")), Is.EqualTo("2020-01-02T02:04:05Z"));

    [Test]
    public void MsxslFormatDate_UsesADotNetFormat() =>
        Assert.That(Run(Style("msxsl:format-date('2020-01-02', 'yyyy/MM/dd')")), Is.EqualTo("2020/01/02"));

    [Test]
    public void ExtensionObject_ConvertsStringNumberAndBoolean() =>
        Assert.That(
            Run(Style("concat(ext:Shout('ab'), ext:Twice('21'), ext:Both(1, 'x'), ext:Join('a', 'b'), ext:Join('a', 'b', 'c'), ext:Count(msxsl:node-set($f)/i))"), configure: t => t.WithExtensionObject("urn:ext", new Helper())),
            Is.EqualTo("AB42trueababc3"));

    [Test]
    public void ExtensionObject_FromTheOptions_Works() =>
        Assert.That(Run(Style("ext:Shout('x')"), new XsltOptions { ExtensionObjects = new Dictionary<string, object> { ["urn:ext"] = new Helper() } }), Is.EqualTo("X"));

    [Test]
    public void ExtensionObject_VoidMethod_IsTheEmptySequence() =>
        Assert.That(Run(Style("count(ext:Nothing())"), configure: t => t.WithExtensionObject("urn:ext", new Helper())), Is.EqualTo("0"));

    [Test]
    public void ExtensionObject_NotSupplied_IsXTDE1425WhenEvaluated()
    {
        Assert.That(Run(Head + "<xsl:template match='/'>ok<xsl:if test='false()'><xsl:value-of select='ext:Shout(1)'/></xsl:if></xsl:template></xsl:stylesheet>"), Is.EqualTo("ok"));
        XmlZoatException ex = Assert.Catch<XmlZoatException>(() => Run(Style("ext:Shout('a')")))!;
        Assert.That(ex.ErrorCode.LocalName, Is.EqualTo("XTDE1425"));
    }

    [Test]
    public void ExtensionObject_ThatThrows_IsAnXsltError() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Run(Style("ext:Fail()"), configure: t => t.WithExtensionObject("urn:ext", new Helper())))!.Message,
            Does.Contain("boom"));

    [Test]
    public void ExtensionObject_WithNoFittingMethod_IsXTDE1425() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Run(Style("ext:Shout('a', 'b')"), configure: t => t.WithExtensionObject("urn:ext", new Helper())))!.ErrorCode.LocalName,
            Is.EqualTo("XTDE1425"));
}
