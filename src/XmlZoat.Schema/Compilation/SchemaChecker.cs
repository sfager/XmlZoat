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
/// schema-document constraints of §3.17), assembling documents that <c>xs:include</c> and <c>xs:import</c> one another.
/// Anything the checker does not model yet is reported as <see cref="SchemaCheckOutcome.NotSupported"/> rather than guessed.
/// </summary>
internal static class SchemaChecker
{
    /// <summary>
    /// Checks the schema documents at <paramref name="paths"/>, which the processor assembles into one schema. Every
    /// document, including those named by <c>schemaLocation</c>, is read through <paramref name="resolver"/>; without one,
    /// only the directories of <paramref name="paths"/> can be read.
    /// </summary>
    public static SchemaCheckResult Check(IReadOnlyList<string> paths, XsdVersion version, IResourceResolver? resolver = null)
    {
        if (paths.Count == 0)
        {
            return Unsupported("No schema document.");
        }

        if (resolver is null)
        {
            var directories = new string[paths.Count];
            for (int i = 0; i < directories.Length; i++)
            {
                directories[i] = Path.GetDirectoryName(Path.GetFullPath(paths[i]))!;
            }

            resolver = new FileSystemResourceResolver(directories);
        }

        var roots = new List<SchemaSource>();
        foreach (string path in paths)
        {
            string uri = new Uri(Path.GetFullPath(path)).AbsoluteUri;
            using Stream? stream = resolver.Open(new ResourceRequest(uri));
            if (stream is null)
            {
                return Unsupported("The schema document '" + path + "' cannot be read.");
            }

            var buffered = new MemoryStream();
            stream.CopyTo(buffered);
            buffered.Position = 0;
            if (IsXml11(buffered))
            {
                return Unsupported("XML 1.1 documents (Phase 10).");
            }

            buffered.Position = 0;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
                using var reader = XmlReader.Create(buffered, settings, uri);
                roots.Add(new SchemaSource(XDocument.Load(reader, LoadOptions.SetLineInfo), uri));
            }
            catch (XmlException e)
            {
                return new SchemaCheckResult(SchemaCheckOutcome.Invalid, new[] { "src-not-well-formed: " + e.Message }, Array.Empty<string>());
            }
        }

        return new SchemaDocumentChecker(version, resolver).Check(roots);
    }

    /// <summary>Checks one parsed schema document that has no neighbours to include or import.</summary>
    public static SchemaCheckResult Check(XDocument document, XsdVersion version) => new SchemaDocumentChecker(version).Check(document);

    private static bool IsXml11(Stream stream)
    {
        var buffer = new byte[200];
        int read = stream.Read(buffer, 0, buffer.Length);
        string head = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        return Regex.IsMatch(head, @"^﻿?\s*<\?xml\s+version\s*=\s*[""']1\.1[""']", RegexOptions.CultureInvariant);
    }

    private static SchemaCheckResult Unsupported(string reason) =>
        new(SchemaCheckOutcome.NotSupported, Array.Empty<string>(), new[] { reason });
}
