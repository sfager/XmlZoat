using System;
using System.IO;
using System.Xml;
using XmlZoat.Core.Items;
using XmlZoat.Xml.Parsing;

namespace XmlZoat;

/// <summary>Loads XML documents as nodes of the XPath and XQuery data model.</summary>
public static class XdmDocument
{
    /// <summary>Parses <paramref name="xml"/> into a document node.</summary>
    /// <param name="xml">The XML text.</param>
    /// <param name="baseUri">The base URI of the document, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is null.</exception>
    /// <exception cref="XmlZoatException">The text is not well-formed XML.</exception>
    public static XdmNode Parse(string xml, string? baseUri = null)
    {
        if (xml is null)
        {
            throw new ArgumentNullException(nameof(xml));
        }

        return new XdmNode(NodeItem.Root(XmlReaderParser.Load(xml, baseUri)));
    }

    /// <summary>Reads a document from <paramref name="stream"/>, detecting its encoding. The stream is read to the end but not closed.</summary>
    public static XdmNode Load(Stream stream) => Load(stream, null);

    /// <summary>Reads a document from <paramref name="stream"/>, detecting its encoding.</summary>
    /// <param name="stream">The stream, which is read to the end but not closed.</param>
    /// <param name="baseUri">The base URI of the document, or null.</param>
    public static XdmNode Load(Stream stream, string? baseUri)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        return new XdmNode(NodeItem.Root(XmlReaderParser.Load(stream, baseUri)));
    }

    /// <summary>Reads a document from <paramref name="reader"/>, which is read to the end but not closed.</summary>
    public static XdmNode Load(TextReader reader) => Load(reader, null);

    /// <summary>Reads a document from an <see cref="XmlReader"/>, which is read to the end but not closed.</summary>
    public static XdmNode Load(XmlReader reader) => Load(reader, null);

    /// <summary>Reads a document from <paramref name="reader"/>.</summary>
    /// <param name="reader">The text reader, which is read to the end but not closed.</param>
    /// <param name="baseUri">The base URI of the document, or null.</param>
    public static XdmNode Load(TextReader reader, string? baseUri)
    {
        if (reader is null)
        {
            throw new ArgumentNullException(nameof(reader));
        }

        return new XdmNode(NodeItem.Root(XmlReaderParser.Load(reader, baseUri)));
    }

    /// <summary>Reads a document from an <see cref="XmlReader"/>, which is read to the end but not closed.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="baseUri">The base URI of the document, or null.</param>
    public static XdmNode Load(XmlReader reader, string? baseUri)
    {
        if (reader is null)
        {
            throw new ArgumentNullException(nameof(reader));
        }

        return new XdmNode(NodeItem.Root(XmlReaderParser.Load(reader, baseUri)));
    }
}
