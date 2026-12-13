using System;
using System.IO;
using System.Xml;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.XPath;

/// <summary>
/// A read-only, immutable XML document built for querying with XPath 1.0, and safe to share between threads.
/// It is the counterpart of <c>System.Xml.XPath.XPathDocument</c>. Create a navigator with <see cref="CreateNavigator"/>.
/// </summary>
/// <remarks>
/// Loading never resolves external DTD subsets or entities, and there is no constructor taking a URI: to load a
/// file, open the stream yourself, so that file access is always the caller's decision.
/// </remarks>
public sealed class XPathDocument
{
    private readonly TinyTree _tree;

    /// <summary>Loads the document from <paramref name="reader"/>, which is used with the settings its caller gave it.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is <see langword="null"/>.</exception>
    public XPathDocument(XmlReader reader)
    {
        if (reader is null)
        {
            throw new ArgumentNullException(nameof(reader));
        }

        _tree = XmlReaderParser.Load(reader);
    }

    /// <summary>Loads the document from <paramref name="text"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public XPathDocument(TextReader text)
    {
        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        _tree = XmlReaderParser.Load(text);
    }

    /// <summary>Loads the document from <paramref name="stream"/>, detecting the encoding.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    public XPathDocument(Stream stream)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        _tree = XmlReaderParser.Load(stream);
    }

    private XPathDocument(TinyTree tree) => _tree = tree;

    /// <summary>Parses <paramref name="xml"/>, the text of a document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is <see langword="null"/>.</exception>
    public static XPathDocument Parse(string xml)
    {
        if (xml is null)
        {
            throw new ArgumentNullException(nameof(xml));
        }

        return new XPathDocument(XmlReaderParser.Load(xml));
    }

    /// <summary>Creates a navigator positioned on the root node.</summary>
    public XPathNavigator CreateNavigator() => new(NodeItem.Root(_tree));
}
