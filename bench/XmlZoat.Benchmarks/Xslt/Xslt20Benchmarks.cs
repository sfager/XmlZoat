using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.Xslt;

namespace XmlZoat.Benchmarks.Xslt;

/// <summary>XSLT 2.0 features that System.Xml cannot run: XmlZoat only, to track them across builds.</summary>
[MemoryDiagnoser]
public class Xslt20Benchmarks
{
    private XsltExecutable _executable = null!;
    private XdmNode _source = null!;

    [Params(1_000, 20_000)]
    public int Items { get; set; }

    [Params("grouping", "keys", "regex", "functions")]
    public string Workload { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        _executable = XsltExecutable.Compile(Stylesheet(Workload));
        _source = XdmDocument.Parse(SampleDocument.Generate(Items));
    }

    [Benchmark(Description = "XmlZoat XSLT 2.0")]
    public string Transform() => _executable.CreateTransformer().TransformToString(_source);

    private static string Stylesheet(string workload)
    {
        string body = workload switch
        {
            "grouping" => @"
<xsl:template match='/'>
  <out>
    <xsl:for-each-group select='//item' group-by='xs:integer(quantity)'>
      <xsl:sort select='current-grouping-key()'/>
      <group quantity='{current-grouping-key()}' count='{count(current-group())}' total='{sum(current-group()/xs:decimal(price))}'/>
    </xsl:for-each-group>
  </out>
</xsl:template>",

            // One key lookup per person, so a processor that does not index the key is quadratic.
            "keys" => @"
<xsl:key name='by-id' match='item' use='@id'/>
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//person'>
      <p id='{@id}'><xsl:value-of select=""key('by-id', concat('item', position()))/name""/></p>
    </xsl:for-each>
  </out>
</xsl:template>",

            "regex" => @"
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//item'>
      <r words='{count(tokenize(normalize-space(description), ""\s+""))}' name='{replace(name, ""^Item ([0-9]+).*$"", ""$1"")}'>
        <xsl:analyze-string select='string(price)' regex='([0-9]+)\.([0-9]+)'>
          <xsl:matching-substring><xsl:value-of select='regex-group(2)'/></xsl:matching-substring>
        </xsl:analyze-string>
      </r>
    </xsl:for-each>
  </out>
</xsl:template>",

            _ => @"
<xsl:function name='f:value' as='xs:decimal'>
  <xsl:param name='item' as='element(item)'/>
  <xsl:sequence select='xs:decimal($item/price) * xs:integer($item/quantity)'/>
</xsl:function>
<xsl:function name='f:sum' as='xs:decimal'>
  <xsl:param name='items' as='element(item)*'/>
  <xsl:param name='at' as='xs:integer'/>
  <xsl:param name='total' as='xs:decimal'/>
  <!-- The recursive call is the whole of an xsl:sequence, the form that runs as a tail call: inside an XPath 'if' it would recurse and reach the depth limit. -->
  <xsl:choose>
    <xsl:when test='$at gt count($items)'><xsl:sequence select='$total'/></xsl:when>
    <xsl:otherwise><xsl:sequence select='f:sum($items, $at + 1, $total + f:value($items[$at]))'/></xsl:otherwise>
  </xsl:choose>
</xsl:function>
<xsl:template match='/'><out><xsl:value-of select='f:sum(//item, 1, 0)'/></out></xsl:template>",
        };

        return "<xsl:stylesheet version='2.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform' xmlns:xs='http://www.w3.org/2001/XMLSchema' "
            + "xmlns:f='urn:bench' exclude-result-prefixes='xs f'>" + body + "</xsl:stylesheet>";
    }
}
