using System;
using XmlZoat.Core.Items;
using XmlZoat.Serialization;

namespace XmlZoat;

/// <summary>Serialization of result nodes.</summary>
public static class XdmNodeExtensions
{
    /// <summary>Serializes the node as XML with the default serialization parameters (Serialization 1.0, method <c>xml</c>, UTF-8, no indentation).</summary>
    /// <param name="node">The node: a document, element, text, comment or processing instruction node.</param>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is null.</exception>
    public static string ToXml(this XdmNode node)
    {
        if (node is null)
        {
            throw new ArgumentNullException(nameof(node));
        }

        return Serializer.ToString(node.Node);
    }
}
