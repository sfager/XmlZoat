using System.Collections.Generic;

namespace XmlZoat.Benchmarks.Xslt;

/// <summary>
/// XSLTMark-style XSLT 1.0 stylesheets over the <see cref="Documents.SampleDocument"/> auction document. Each one stresses one
/// part of a processor. They are written for XmlZoat and use nothing beyond XSLT 1.0, so <c>System.Xml.Xsl</c> runs the same text.
/// </summary>
public static class Xslt10Workloads
{
    private static readonly Dictionary<string, string> Bodies = new(System.StringComparer.Ordinal)
    {
        ["identity"] = @"
<xsl:template match='@*|node()'><xsl:copy><xsl:apply-templates select='@*|node()'/></xsl:copy></xsl:template>",

        ["dispatch"] = @"
<xsl:template match='/'><out><xsl:apply-templates/></out></xsl:template>
<xsl:template match='region'><r n='{@name}'><xsl:apply-templates select='item'/></r></xsl:template>
<xsl:template match='item'><i><xsl:apply-templates/></i></xsl:template>
<xsl:template match='item[@featured]'><f><xsl:apply-templates/></f></xsl:template>
<xsl:template match='name'><n><xsl:value-of select='.'/></n></xsl:template>
<xsl:template match='description/text'><d><xsl:apply-templates/></d></xsl:template>
<xsl:template match='keyword'><k><xsl:value-of select='.'/></k></xsl:template>
<xsl:template match='emph'><e><xsl:value-of select='.'/></e></xsl:template>
<xsl:template match='price[. &gt; 50]'><high><xsl:value-of select='.'/></high></xsl:template>
<xsl:template match='price|quantity'><v><xsl:value-of select='.'/></v></xsl:template>
<xsl:template match='people'/>
<xsl:template match='text()'/>",

        // Muenchian grouping: the XSLT 1.0 idiom that depends on xsl:key and generate-id().
        ["keys"] = @"
<xsl:key name='by-quantity' match='item' use='quantity'/>
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//item[generate-id() = generate-id(key(""by-quantity"", quantity)[1])]'>
      <xsl:sort select='quantity' data-type='number'/>
      <group quantity='{quantity}' count='{count(key(""by-quantity"", quantity))}' total='{format-number(sum(key(""by-quantity"", quantity)/price), ""0.00"")}'/>
    </xsl:for-each>
  </out>
</xsl:template>",

        ["sort"] = @"
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//item'>
      <xsl:sort select='quantity' data-type='number'/>
      <xsl:sort select='price' data-type='number' order='descending'/>
      <xsl:sort select='name'/>
      <i id='{@id}'/>
    </xsl:for-each>
  </out>
</xsl:template>",

        // A recursive named template, halving the list so that the depth stays small.
        ["recursion"] = @"
<xsl:template match='/'><out><xsl:call-template name='total'><xsl:with-param name='items' select='//item'/></xsl:call-template></out></xsl:template>
<xsl:template name='total'>
  <xsl:param name='items'/>
  <xsl:choose>
    <xsl:when test='count($items) = 1'><xsl:value-of select='$items/price * $items/quantity'/></xsl:when>
    <xsl:otherwise>
      <xsl:variable name='half' select='floor(count($items) div 2)'/>
      <xsl:variable name='left'><xsl:call-template name='total'><xsl:with-param name='items' select='$items[position() &lt;= $half]'/></xsl:call-template></xsl:variable>
      <xsl:variable name='right'><xsl:call-template name='total'><xsl:with-param name='items' select='$items[position() &gt; $half]'/></xsl:call-template></xsl:variable>
      <xsl:value-of select='$left + $right'/>
    </xsl:otherwise>
  </xsl:choose>
</xsl:template>",

        ["strings"] = @"
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//item'>
      <s><xsl:value-of select='concat(translate(name, ""abcdefghijklmnopqrstuvwxyz"", ""ABCDEFGHIJKLMNOPQRSTUVWXYZ""), ""|"",
        substring-before(description/text, "" with ""), ""|"", substring(normalize-space(description), 1, 20), ""|"", string-length(description))'/></s>
    </xsl:for-each>
  </out>
</xsl:template>",

        ["numbers"] = @"
<xsl:template match='/'>
  <out>
    <xsl:for-each select='//item'>
      <n i='{position()}'><xsl:number level='any'/>;<xsl:value-of select='format-number(price * quantity, ""#,##0.00"")'/></n>
    </xsl:for-each>
  </out>
</xsl:template>",

        ["table"] = @"
<xsl:template match='/'>
  <table>
    <xsl:for-each select='site/regions/region/item'>
      <tr>
        <xsl:if test='position() mod 2 = 0'><xsl:attribute name='class'>even</xsl:attribute></xsl:if>
        <td><xsl:value-of select='@id'/></td>
        <td><xsl:value-of select='name'/></td>
        <td><xsl:value-of select='price'/></td>
        <td><xsl:value-of select='quantity'/></td>
      </tr>
    </xsl:for-each>
  </table>
</xsl:template>",
    };

    /// <summary>The stylesheet of the workload called <paramref name="name"/>.</summary>
    public static string Stylesheet(string name) =>
        "<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='xml' omit-xml-declaration='yes'/>"
        + Bodies[name]
        + "</xsl:stylesheet>";
}
