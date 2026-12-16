using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;

namespace XmlZoat.Serialization;

/// <summary>
/// Entry point for serializing sequences and nodes. Output methods sit in a registry so the 3.1 <c>json</c> and
/// <c>adaptive</c> methods plug in later (design.md Section 11).
/// </summary>
internal static class Serializer
{
    private static readonly Dictionary<string, Func<TextWriter, SerializationOptions, IXdmEventSink>> Methods =
        new(StringComparer.Ordinal)
        {
            ["xml"] = (w, o) => new MarkupEmitter(w, o, MarkupKind.Xml),
            ["xhtml"] = (w, o) => new MarkupEmitter(w, o, MarkupKind.Xhtml),
            ["html"] = (w, o) => new MarkupEmitter(w, o, MarkupKind.Html),
            ["text"] = (w, o) => new TextEmitter(w, o),
        };

    /// <summary>Creates the event sink for <paramref name="options"/>' method, writing to <paramref name="writer"/>.</summary>
    public static IXdmEventSink CreateSink(TextWriter writer, SerializationOptions options)
    {
        if (!Methods.TryGetValue(options.Method, out Func<TextWriter, SerializationOptions, IXdmEventSink>? factory))
        {
            throw SerializationErrors.Create("SEPM0016", "Unsupported output method '" + options.Method + "'.");
        }

        return factory(writer, options);
    }

    /// <summary>
    /// Serializes a sequence (Serialization 1.0 §2, sequence normalization): adjacent atomic values become one text
    /// node with a space between them, a document node is replaced by its children, and an attribute or namespace
    /// node is SENR0001. An empty sequence writes nothing.
    /// </summary>
    public static void Write(IEnumerable<Item> items, TextWriter writer, SerializationOptions? options = null)
    {
        options ??= new SerializationOptions();
        var list = new List<Item>(items);
        if (list.Count == 0)
        {
            return;
        }

        foreach (Item item in list)
        {
            if (item is NodeItem { NodeKind: NodeKind.Attribute or NodeKind.Namespace })
            {
                throw SerializationErrors.Create("SENR0001", "An attribute or namespace node cannot be serialized.");
            }
        }

        IXdmEventSink sink = CreateSink(writer, options);
        sink.StartDocument(null);
        bool previousAtomic = false;
        foreach (Item item in list)
        {
            if (item is NodeItem node)
            {
                previousAtomic = false;
                if (node.NodeKind == NodeKind.Document)
                {
                    foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
                    {
                        TreeReplay.Replay(child, sink);
                    }
                }
                else
                {
                    TreeReplay.Replay(node, sink);
                }
            }
            else
            {
                if (previousAtomic)
                {
                    sink.Text(" ".AsSpan());
                }

                sink.Text(item.GetStringValue().AsSpan());
                previousAtomic = true;
            }
        }

        sink.EndDocument();
    }

    /// <summary>Serializes a sequence to a string.</summary>
    public static string ToString(IEnumerable<Item> items, SerializationOptions? options = null)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        Write(items, writer, options);
        return writer.ToString();
    }

    /// <summary>Serializes a node to a string.</summary>
    public static string ToString(NodeItem node, SerializationOptions? options = null) => ToString(new Item[] { node }, options);

    /// <summary>Serializes a node to <paramref name="writer"/>.</summary>
    public static void Write(NodeItem node, TextWriter writer, SerializationOptions? options = null) => Write(new Item[] { node }, writer, options);

    /// <summary>Serializes a sequence to <paramref name="stream"/> in the encoding of <paramref name="options"/>, with a byte order mark if asked for.</summary>
    public static void Write(IEnumerable<Item> items, Stream stream, SerializationOptions? options = null)
    {
        options ??= new SerializationOptions();
        Encoding encoding;
        try
        {
            encoding = Encoding.GetEncoding(options.EncodingName);
        }
        catch (ArgumentException)
        {
            throw SerializationErrors.Create("SESU0007", "The encoding '" + options.EncodingName + "' is not supported.");
        }

        if (options.ByteOrderMark)
        {
            byte[] preamble = encoding.GetPreamble();
            stream.Write(preamble, 0, preamble.Length);
        }

        // The text is encoded without the encoding's own preamble, which only <c>byte-order-mark</c> may ask for.
        var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        Write(items, text, options);
        byte[] bytes = encoding.GetBytes(text.ToString());
        stream.Write(bytes, 0, bytes.Length);
    }
}
