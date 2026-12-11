using System.Globalization;
using System.Text;

namespace XmlZoat.Benchmarks.Documents;

/// <summary>
/// A deterministic XMark-style auction document: regions of items with attributes, mixed content and numbers,
/// plus a list of people. The same text is fed to every engine, so results compare like for like.
/// </summary>
public static class SampleDocument
{
    /// <summary>Generates a document with <paramref name="items"/> items and one person per five items.</summary>
    public static string Generate(int items)
    {
        var sb = new StringBuilder(items * 330);
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<site>\n <regions>\n");
        for (int region = 0; region < 5; region++)
        {
            sb.Append("  <region name=\"region").Append(region).Append("\">\n");
            for (int i = region; i < items; i += 5)
            {
                int price = 1 + ((i * 37) % 9000);
                sb.Append("   <item id=\"item").Append(i).Append('"');
                if (i % 7 == 0)
                {
                    sb.Append(" featured=\"yes\"");
                }

                sb.Append(">\n    <name>Item ").Append(i).Append(" &amp; co</name>\n");
                sb.Append("    <description><text>A <keyword>sturdy</keyword> item number ").Append(i)
                  .Append(" with <emph>fine</emph> finish and a longer run of descriptive text to give the parser some characters to scan.</text></description>\n");
                sb.Append("    <price>").Append((price / 100m).ToString("0.00", CultureInfo.InvariantCulture)).Append("</price>\n");
                sb.Append("    <quantity>").Append(1 + (i % 9)).Append("</quantity>\n");
                sb.Append("    <!-- stock note ").Append(i).Append(" -->\n");
                sb.Append("   </item>\n");
            }

            sb.Append("  </region>\n");
        }

        sb.Append(" </regions>\n <people>\n");
        for (int p = 0; p < items / 5; p++)
        {
            sb.Append("  <person id=\"person").Append(p).Append("\"><name>Person ").Append(p)
              .Append("</name><emailaddress>person").Append(p).Append("@example.com</emailaddress></person>\n");
        }

        sb.Append(" </people>\n</site>\n");
        return sb.ToString();
    }
}
