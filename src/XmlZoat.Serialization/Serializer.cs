using System;
using System.Collections.Generic;
using System.IO;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;

namespace XmlZoat.Serialization;

/// <summary>The output parameters Phase 1 supports (Serialization 1.0 §3); the rest arrive with full serialization in Phase 4.</summary>
internal sealed class SerializationOptions
{
    /// <summary>The output method: <c>xml</c> or <c>text</c> (<c>html</c> and <c>xhtml</c> are registered later).</summary>
    public string Method { get; init; } = "xml";

    /// <summary><c>omit-xml-declaration</c>.</summary>
    public bool OmitXmlDeclaration { get; init; } = true;

    /// <summary><c>version</c>, written in the XML declaration.</summary>
    public string Version { get; init; } = "1.0";

    /// <summary>The <c>encoding</c> name written in the XML declaration. The caller's writer does the encoding.</summary>
    public string EncodingName { get; init; } = "UTF-8";
}

/// <summary>
/// Entry point for serializing nodes. Output methods sit in a registry so the 3.1 <c>json</c> and
/// <c>adaptive</c> methods plug in later (design.md Section 11).
/// </summary>
internal static class Serializer
{
    private static readonly Dictionary<string, Func<TextWriter, SerializationOptions, IXdmEventSink>> Methods =
        new(StringComparer.Ordinal)
        {
            ["xml"] = (w, o) => new XmlEmitter(w, o),
            ["text"] = (w, _) => new TextEmitter(w),
        };

    /// <summary>Creates the event sink for <paramref name="options"/>' method, writing to <paramref name="writer"/>.</summary>
    public static IXdmEventSink CreateSink(TextWriter writer, SerializationOptions options)
    {
        if (!Methods.TryGetValue(options.Method, out Func<TextWriter, SerializationOptions, IXdmEventSink>? factory))
        {
            throw new XmlZoatSerializationException(
                new XdmQName(Core.Names.NamespaceUris.Err, "SEPM0016"),
                "Unsupported output method '" + options.Method + "'.");
        }

        return factory(writer, options);
    }

    /// <summary>Serializes a document, element, text, comment or processing-instruction node.</summary>
    public static void Write(NodeItem node, TextWriter writer, SerializationOptions? options = null)
    {
        TreeReplay.Replay(node, CreateSink(writer, options ?? new SerializationOptions()));
    }

    /// <summary>Serializes a node to a string.</summary>
    public static string ToString(NodeItem node, SerializationOptions? options = null)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        Write(node, writer, options);
        return writer.ToString();
    }
}
