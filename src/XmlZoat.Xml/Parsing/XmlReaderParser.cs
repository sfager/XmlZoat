using System;
using System.IO;
using System.Xml;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Events;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.Xml.Parsing;

/// <summary>Limits and switches for parsing (design.md Section 1, "Safe by default").</summary>
internal sealed class XmlParseOptions
{
    /// <summary>Parse the internal DTD subset (entities, attribute types and defaults). External subsets are never fetched.</summary>
    public bool ProcessDtd { get; init; } = true;

    /// <summary>The most characters entity expansion may produce; exceeding it is an error. 0 means unlimited.</summary>
    public long MaxCharactersFromEntities { get; init; } = 10_000_000;

    /// <summary>The most characters a document may contain. 0 means unlimited.</summary>
    public long MaxCharactersInDocument { get; init; }

    /// <summary>The default options.</summary>
    public static XmlParseOptions Default { get; } = new();
}

/// <summary>
/// Wraps <see cref="XmlReader"/> and converts its events into <see cref="IXdmEventSink"/> calls
/// (design.md Section 6, "Parser", phase 1). The reader never resolves external resources: the resolver
/// is null, so external DTD subsets and external entities are not loaded.
/// </summary>
internal static class XmlReaderParser
{
    private const string XmlnsUri = "http://www.w3.org/2000/xmlns/";

    /// <summary>Parses <paramref name="xml"/> into a tree.</summary>
    public static TinyTree Load(string xml, string? baseUri = null, XmlParseOptions? options = null)
    {
        using var reader = new StringReader(xml);
        return Load(reader, baseUri, options);
    }

    /// <summary>Parses a stream (the encoding is detected from the byte-order mark or XML declaration).</summary>
    public static TinyTree Load(Stream stream, string? baseUri = null, XmlParseOptions? options = null)
    {
        XmlReaderSettings settings = CreateSettings(options ?? XmlParseOptions.Default);
        using XmlReader reader = XmlReader.Create(stream, settings, baseUri ?? string.Empty);
        return Build(reader, baseUri);
    }

    /// <summary>Parses text from a reader.</summary>
    public static TinyTree Load(TextReader text, string? baseUri = null, XmlParseOptions? options = null)
    {
        XmlReaderSettings settings = CreateSettings(options ?? XmlParseOptions.Default);
        using XmlReader reader = XmlReader.Create(text, settings, baseUri ?? string.Empty);
        return Build(reader, baseUri);
    }

    /// <summary>Parses the document that <paramref name="reader"/> is positioned before, using the reader as configured by the caller.</summary>
    public static TinyTree Load(XmlReader reader, string? baseUri = null) => Build(reader, baseUri);

    /// <summary>Sends the events of a whole document to <paramref name="sink"/>.</summary>
    public static void Parse(XmlReader reader, IXdmEventSink sink, string? baseUri)
    {
        var dtdTypes = new DtdAttributeTypes();
        try
        {
            sink.StartDocument(baseUri ?? (reader.BaseURI.Length > 0 ? reader.BaseURI : null));
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.DocumentType:
                        dtdTypes.AddSubset(reader.Value);
                        if (sink is IXdmDtdSink dtdSink)
                        {
                            var entities = new System.Collections.Generic.List<UnparsedEntityInfo>();
                            var notations = new System.Collections.Generic.List<NotationInfo>();
                            DtdDeclarations.Read(reader.Value, baseUri ?? (reader.BaseURI.Length > 0 ? reader.BaseURI : null), entities, notations);
                            foreach (UnparsedEntityInfo entity in entities)
                            {
                                dtdSink.UnparsedEntity(entity);
                            }

                            foreach (NotationInfo notation in notations)
                            {
                                dtdSink.Notation(notation);
                            }
                        }

                        break;
                    case XmlNodeType.Element:
                        StartElement(reader, sink, dtdTypes);
                        break;
                    case XmlNodeType.EndElement:
                        sink.EndElement();
                        break;
                    case XmlNodeType.Whitespace when reader.Depth == 0:
                        // White space between top-level nodes is not content (XML 1.0 §2.1 "Misc"; XDM 1.0 §6.2).
                        break;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        sink.Text(reader.Value.AsSpan());
                        break;
                    case XmlNodeType.Comment:
                        sink.Comment(reader.Value);
                        break;
                    case XmlNodeType.ProcessingInstruction:
                        sink.ProcessingInstruction(reader.Name, reader.Value);
                        break;
                }
            }

            sink.EndDocument();
        }
        catch (XmlException ex)
        {
            throw new XmlZoatDynamicException(
                ErrorCodes.FODC0002,
                ex.Message,
                new SourceLocation(string.IsNullOrEmpty(ex.SourceUri) ? baseUri : ex.SourceUri, ex.LineNumber, ex.LinePosition),
                ex);
        }
    }

    private static TinyTree Build(XmlReader reader, string? baseUri)
    {
        var builder = new TreeBuilder();
        Parse(reader, builder, baseUri);
        return builder.Build();
    }

    private static XmlReaderSettings CreateSettings(XmlParseOptions options)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = options.ProcessDtd ? DtdProcessing.Parse : DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = options.MaxCharactersFromEntities,
            MaxCharactersInDocument = options.MaxCharactersInDocument,
            IgnoreWhitespace = false,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            CloseInput = false,
        };

        return settings;
    }

    private static void StartElement(XmlReader reader, IXdmEventSink sink, DtdAttributeTypes dtdTypes)
    {
        bool empty = reader.IsEmptyElement;
        string elementName = reader.Name;
        sink.StartElement(NamePool.Shared.Allocate(reader.NamespaceURI, reader.LocalName), reader.Prefix, TypeCodes.Untyped);
        if (reader.HasAttributes)
        {
            int count = reader.AttributeCount;
            for (int i = 0; i < count; i++)
            {
                reader.MoveToAttribute(i);
                if (reader.NamespaceURI == XmlnsUri)
                {
                    sink.Namespace(reader.Prefix.Length == 0 ? string.Empty : reader.LocalName, reader.Value);
                }
            }

            for (int i = 0; i < count; i++)
            {
                reader.MoveToAttribute(i);
                if (reader.NamespaceURI != XmlnsUri)
                {
                    sink.Attribute(
                        NamePool.Shared.Allocate(reader.NamespaceURI, reader.LocalName),
                        reader.Prefix,
                        reader.Value,
                        AttributeType(reader, dtdTypes, elementName));
                }
            }

            reader.MoveToElement();
        }

        if (empty)
        {
            sink.EndElement();
        }
    }

    /// <summary>
    /// The type annotation of an attribute: <c>xs:ID</c> for <c>xml:id</c> (xml:id 1.0 §4) and for
    /// ID, IDREF, IDREFS, ENTITY and ENTITIES attributes declared in the internal DTD subset (XDM 1.0 §3.3.1
    /// "is-id"); otherwise untyped.
    /// </summary>
    private static int AttributeType(XmlReader reader, DtdAttributeTypes dtdTypes, string elementName)
    {
        if (reader.NamespaceURI == NamespaceUris.Xml && reader.LocalName == "id")
        {
            return TypeCodes.ID;
        }

        return dtdTypes.IsEmpty ? TypeCodes.UntypedAtomic : dtdTypes.Lookup(elementName, reader.Name);
    }
}
