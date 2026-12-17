using System.Collections.Generic;
using System.Linq;
using XmlZoat.Xslt;

namespace XmlZoat.UnitTests.Xslt;

/// <summary>Backwards-compatible and forwards-compatible processing (XSLT 2.0 §3.8, §3.9) and embedded stylesheet modules (§3.11).</summary>
[TestFixture]
public class XsltCompatibilityTests
{
    private static XsltExecutable Compile20(string stylesheet, XsltOptions? options = null)
    {
        options ??= new XsltOptions();
        options.VersionMode = XsltVersionMode.Force20;
        return XsltExecutable.Compile(stylesheet, options);
    }

    private static string Run(string stylesheet, string source = "<a/>") =>
        Compile20(stylesheet).CreateTransformer().TransformToString(XdmDocument.Parse(source));

    private static string Body(string version, string template) =>
        "<xsl:stylesheet version='" + version + "' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' exclude-result-prefixes='xs'>"
        + "<xsl:output method='text'/><xsl:template match='/'>" + template + "</xsl:template></xsl:stylesheet>";

    private sealed class InMemoryResolver : IResourceResolver
    {
        private readonly Dictionary<string, string> _documents;

        public InMemoryResolver(Dictionary<string, string> documents) => _documents = documents;

        public System.IO.Stream? Open(ResourceRequest request) =>
            _documents.TryGetValue(request.AbsoluteUri, out string? text) ? new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null;
    }

    [Test]
    public void ValueOf_InVersion1_UsesOnlyTheFirstItem() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select='1 to 5'/>")), Is.EqualTo("1"));

    [Test]
    public void ValueOf_InVersion2_UsesEveryItem() =>
        Assert.That(Run(Body("2.0", "<xsl:value-of select='1 to 5'/>")), Is.EqualTo("1 2 3 4 5"));

    [Test]
    public void ValueOf_InVersion1WithSeparator_UsesEveryItem() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select='1 to 3' separator=','/>")), Is.EqualTo("1,2,3"));

    [Test]
    public void Arithmetic_InVersion1_IsDoubleAndDividesByZeroToInfinity() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select='(1 div 0, (1 + 1) instance of xs:double)' separator=' '/>")), Is.EqualTo("INF true"));

    [Test]
    public void Arithmetic_InVersion1_ConvertsAStringOperandToNaN() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select=\"'abc' + 1\"/>")), Is.EqualTo("NaN"));

    [Test]
    public void Comparison_InVersion1_ComparesABooleanAsBooleans() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select=\"'' = false()\"/>")), Is.EqualTo("true"));

    [Test]
    public void Comparison_InVersion2_ABooleanAgainstAStringIsATypeError() =>
        Assert.That(Assert.Catch<XmlZoatException>(() => Run(Body("2.0", "<xsl:value-of select=\"'' = false()\"/>")))!.ErrorCode.LocalName, Is.EqualTo("XPTY0004"));

    [Test]
    public void FunctionArguments_InVersion1_TakeTheFirstItemAndConvertIt() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select='string-length((12345, 6))'/>")), Is.EqualTo("5"));

    [Test]
    public void FunctionArguments_InVersion1_AnEmptyNumberIsNaN() =>
        Assert.That(Run(Body("1.0", "<xsl:value-of select='round(())'/>")), Is.EqualTo("NaN"));

    [Test]
    public void Version_OnAnInnerElement_OverridesTheOuterOne() =>
        Assert.That(Run(Body("2.0", "<xsl:value-of select='1 to 3'/>|<xsl:if test='true()' version='1.0'><xsl:value-of select='1 to 3'/></xsl:if>")), Is.EqualTo("1 2 3|1"));

    [Test]
    public void Number_InVersion1_WithAnEmptyValue_WritesNaN() =>
        Assert.That(Run(Body("1.0", "<xsl:number value='()'/>")), Is.EqualTo("NaN"));

    [Test]
    public void Key_InVersion1_FindsANumberByItsString() =>
        Assert.That(
            Run(
                "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:key name='k' match='i' use='.'/><xsl:template match='/'><xsl:value-of select='count(key(\"k\", 1.0))'/></xsl:template></xsl:stylesheet>",
                "<r><i>1</i><i>2</i></r>"),
            Is.EqualTo("1"));

    [Test]
    public void UnknownFunction_InVersion1_IsAnErrorOnlyWhenEvaluated()
    {
        const string Style = "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:u='urn:unknown'><xsl:output method='text'/><xsl:template match='/'><xsl:if test='false()'><xsl:value-of select='u:f()'/></xsl:if>ok</xsl:template></xsl:stylesheet>";
        Assert.That(Run(Style), Is.EqualTo("ok"));
    }

    [Test]
    public void UnknownFunction_InVersion2_IsAStaticError() =>
        Assert.That(
            Assert.Catch<XmlZoatException>(() => Compile20("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:u='urn:unknown'><xsl:template match='/'><xsl:value-of select='u:f()'/></xsl:template></xsl:stylesheet>"))!.ErrorCode.LocalName,
            Is.EqualTo("XPST0017"));

    [Test]
    public void CallTemplate_InVersion1_IgnoresAParameterTheTemplateDoesNotDeclare() =>
        Assert.That(
            Run("<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:template match='/'><xsl:call-template name='t'><xsl:with-param name='x' select='1'/></xsl:call-template></xsl:template><xsl:template name='t'>ok</xsl:template></xsl:stylesheet>"),
            Is.EqualTo("ok"));

    [Test]
    public void ForwardsCompatible_UnknownInstructionRunsItsFallback() =>
        Assert.That(Run(Body("3.0", "<xsl:new-thing><xsl:fallback>fallback</xsl:fallback></xsl:new-thing>")), Is.EqualTo("fallback"));

    [Test]
    public void ForwardsCompatible_UnknownInstructionWithoutFallbackIsAnErrorWhenEvaluated()
    {
        XsltExecutable executable = Compile20(Body("3.0", "<xsl:new-thing/>"));
        Assert.That(Assert.Catch<XmlZoatException>(() => executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>")))!.ErrorCode.LocalName, Is.EqualTo("XTDE1450"));
    }

    [Test]
    public void ForwardsCompatible_UnknownTopLevelElementIsIgnored() =>
        Assert.That(
            Run("<xsl:stylesheet version='3.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:new-declaration/><xsl:template match='/'>ok</xsl:template></xsl:stylesheet>"),
            Is.EqualTo("ok"));

    [Test]
    public void Version2_UnknownInstructionIsAStaticError() =>
        Assert.That(Assert.Catch<XmlZoatException>(() => Compile20(Body("2.0", "<xsl:new-thing/>")))!.ErrorCode.LocalName, Is.EqualTo("XTSE0010"));

    [Test]
    public void ExtensionInstruction_WithFallback_RunsTheFallback() =>
        Assert.That(
            Run("<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:e='urn:ext' extension-element-prefixes='e'><xsl:output method='text'/><xsl:template match='/'><e:go><xsl:fallback>fb</xsl:fallback></e:go></xsl:template></xsl:stylesheet>"),
            Is.EqualTo("fb"));

    [Test]
    public void Include_WithAFragment_LoadsTheEmbeddedModule()
    {
        // Arrange: the module is an xsl:stylesheet element inside another document, named by its id.
        const string Host = "<doc><xsl:stylesheet xmlns:xsl='http://www.w3.org/1999/XSL/Transform' version='2.0' id='m'><xsl:template name='x'>found</xsl:template></xsl:stylesheet></doc>";
        var resolver = new InMemoryResolver(new Dictionary<string, string> { ["urn:test/host.xml"] = Host });
        XsltExecutable executable = Compile20(
            "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='text'/><xsl:include href='host.xml#m'/><xsl:template match='/'><xsl:call-template name='x'/></xsl:template></xsl:stylesheet>",
            new XsltOptions { Resolver = resolver, BaseUri = "urn:test/main.xsl" });

        // Act
        string result = executable.CreateTransformer().TransformToString(XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(result, Is.EqualTo("found"));
    }

    [Test]
    public void Message_WithSelectAndContent_IsOneDocument()
    {
        // Arrange
        XsltTransformer transformer = Compile20(Body("2.0", "<xsl:message select=\"'a '\">b</xsl:message>")).CreateTransformer();
        var seen = new List<string>();
        transformer.WithMessageHandler(v => seen.Add(string.Join("|", v.ToItems().Select(i => i.GetStringValue()))));

        // Act
        transformer.TransformToString(XdmDocument.Parse("<a/>"));

        // Assert
        Assert.That(seen, Is.EqualTo(new[] { "a b" }));
    }
}
