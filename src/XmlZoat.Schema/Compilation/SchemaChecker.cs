using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Schema.Compilation;

/// <summary>
/// Decides whether schema documents are valid schemas (XSD 1.1 Part 1 §3, "schema component constraints" and the
/// schema-document constraints of §3.17). This slice covers a single document made of simple types, top-level
/// element and attribute declarations of simple type, and annotations. Anything else is reported as
/// <see cref="SchemaCheckOutcome.NotSupported"/> rather than guessed.
/// </summary>
internal static class SchemaChecker
{
    /// <summary>Checks the schema documents at <paramref name="paths"/>, which the processor assembles into one schema.</summary>
    public static SchemaCheckResult Check(IReadOnlyList<string> paths, XsdVersion version)
    {
        if (paths.Count != 1)
        {
            return Unsupported(paths.Count == 0 ? "No schema document." : "Assembling several schema documents (Phase 7, slice 6).");
        }

        string head;
        using (var peek = new StreamReader(paths[0]))
        {
            var buffer = new char[100];
            head = new string(buffer, 0, peek.Read(buffer, 0, buffer.Length));
        }

        if (Regex.IsMatch(head, @"^﻿?\s*<\?xml\s+version\s*=\s*[""']1\.1[""']", RegexOptions.CultureInvariant))
        {
            return Unsupported("XML 1.1 documents (Phase 10).");
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using FileStream stream = File.OpenRead(paths[0]);
            using var reader = XmlReader.Create(stream, settings, new Uri(Path.GetFullPath(paths[0])).AbsoluteUri);
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            return new SchemaCheckResult(SchemaCheckOutcome.Invalid, new[] { "src-not-well-formed: " + e.Message }, Array.Empty<string>());
        }

        return new SchemaDocumentChecker(version).Check(document);
    }

    /// <summary>Checks one parsed schema document.</summary>
    public static SchemaCheckResult Check(XDocument document, XsdVersion version) => new SchemaDocumentChecker(version).Check(document);

    private static SchemaCheckResult Unsupported(string reason) =>
        new(SchemaCheckOutcome.NotSupported, Array.Empty<string>(), new[] { reason });
}
