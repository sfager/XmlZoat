using System.Globalization;
using System.Text;

namespace XmlZoat.Benchmarks.Documents;

/// <summary>
/// A deterministic document for the join queries: people, items and closed auctions that refer to both by ID, after the shape
/// of XMark. <see cref="SampleDocument"/> has no references between its parts, and changing it would end comparison with the
/// recorded baseline.
/// </summary>
public static class AuctionDocument
{
    /// <summary>Generates <paramref name="size"/> people, as many items, and as many closed auctions.</summary>
    public static string Generate(int size)
    {
        var sb = new StringBuilder(size * 360);
        sb.Append("<site>\n <people>\n");
        for (int i = 0; i < size; i++)
        {
            sb.Append("  <person id=\"person").Append(i).Append("\"><name>Person ").Append(i).Append("</name>");
            if (i % 3 != 0)
            {
                sb.Append("<profile income=\"").Append(20000 + ((i * 7919) % 90000)).Append("\"/>");
            }

            if (i % 4 == 0)
            {
                sb.Append("<homepage>http://example.com/~p").Append(i).Append("</homepage>");
            }

            sb.Append("</person>\n");
        }

        sb.Append(" </people>\n <items>\n");
        for (int i = 0; i < size; i++)
        {
            sb.Append("  <item id=\"item").Append(i).Append("\"><name>Item ").Append(i).Append("</name><description>")
              .Append(i % 11 == 0 ? "a golden ring" : "a plain ring").Append(" of some length, to be searched</description></item>\n");
        }

        sb.Append(" </items>\n <closed_auctions>\n");
        for (int i = 0; i < size; i++)
        {
            sb.Append("  <closed_auction><buyer person=\"person").Append((i * 31) % size).Append("\"/><itemref item=\"item").Append((i * 17) % size)
              .Append("\"/><price>").Append(((1 + ((i * 37) % 9000)) / 10m).ToString("0.0", CultureInfo.InvariantCulture)).Append("</price></closed_auction>\n");
        }

        sb.Append(" </closed_auctions>\n</site>\n");
        return sb.ToString();
    }
}
