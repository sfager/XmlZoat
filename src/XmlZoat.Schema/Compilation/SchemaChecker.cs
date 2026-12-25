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
                // The internal subset is read so that its entities expand, as in msData and wgData schemas that declare pattern pieces as entities (wgData iri-001); nothing external is fetched.
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1000000 };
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

    /// <summary>
    /// Checks the schema for the instance at <paramref name="instancePath"/>: <paramref name="paths"/> plus the documents the
    /// instance names in <c>xsi:schemaLocation</c> and <c>xsi:noNamespaceSchemaLocation</c> (XSD 1.1 Part 1 §4.3.2), each read
    /// through <paramref name="resolver"/>. A hint that cannot be read is ignored, and a hint that makes the schema invalid
    /// is dropped with the rest: the result is then the one without hints. The compiled schema's
    /// <see cref="Components.CompiledSchema.HintsFollowed"/> is set only when every hint was a document the resolver could open.
    /// </summary>
    public static SchemaCheckResult CheckForInstance(IReadOnlyList<string> paths, string instancePath, XsdVersion version, IResourceResolver resolver)
    {
        SchemaCheckResult result = CheckWithHints(paths, instancePath, version, resolver, out string? conflict);
        if (version == XsdVersion.Xsd10 && conflict is not null && result.Schema is not null)
        {
            // XSD 1.0 reports an instance whose hints give one namespace two different documents as invalid (addB156, addB158).
            result.Schema.ConflictingHintNamespace = conflict;
        }

        return result;
    }

    private static SchemaCheckResult CheckWithHints(IReadOnlyList<string> paths, string instancePath, XsdVersion version, IResourceResolver resolver, out string? conflict)
    {
        SchemaCheckResult plain = Check(paths, version, resolver);
        IReadOnlyList<string> hints = ReadHints(instancePath, out conflict);
        if (hints.Count == 0)
        {
            // An instance with no schema documents and no hints is assessed against the built-in types alone.
            return paths.Count == 0
                ? Check(XDocument.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'/>"), version)
                : plain;
        }

        var all = new List<string>(paths);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            known.Add(new Uri(Path.GetFullPath(path)).AbsoluteUri);
        }

        bool allReadable = true;
        foreach (string hint in hints)
        {
            if (!Uri.TryCreate(hint, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
            {
                allReadable = false;
                continue;
            }

            using Stream? stream = resolver.Open(new ResourceRequest(uri.AbsoluteUri));
            if (stream is null)
            {
                allReadable = false;
            }
            else if (known.Add(uri.AbsoluteUri))
            {
                all.Add(uri.LocalPath);
            }
        }

        if (all.Count == paths.Count)
        {
            // Every hint names a document that is already part of the schema, or cannot be read.
            if (allReadable && plain.Schema is not null)
            {
                plain.Schema.HintsFollowed = true;
            }

            return plain;
        }

        SchemaCheckResult withHints = Check(all, version, resolver);
        if (paths.Count == 0 && withHints.Outcome == SchemaCheckOutcome.Invalid)
        {
            // The hints are the instance's only schema, so a hinted document that is not a valid schema leaves it with none.
            return withHints;
        }

        if (withHints.Outcome != SchemaCheckOutcome.Valid || withHints.Schema is null)
        {
            // Hints are advisory: with schema documents already given, keep each hinted document that still combines with them and drop the rest
            // (a hint for a namespace the given documents already declare, msData schA7).
            if (paths.Count > 0 && plain.Schema is not null && all.Count - paths.Count > 1)
            {
                var kept = new List<string>(paths);
                SchemaCheckResult? best = null;
                for (int i = paths.Count; i < all.Count; i++)
                {
                    kept.Add(all[i]);
                    SchemaCheckResult trial = Check(kept, version, resolver);
                    if (trial.Outcome == SchemaCheckOutcome.Valid && trial.Schema is not null)
                    {
                        best = trial;
                    }
                    else
                    {
                        kept.RemoveAt(kept.Count - 1);
                    }
                }

                if (best?.Schema is not null && kept.Count > paths.Count)
                {
                    best.Schema.HintsFollowed = allReadable;
                    return best;
                }
            }

            return plain;
        }

        withHints.Schema.HintsFollowed = allReadable;
        return withHints;
    }

    private static IReadOnlyList<string> ReadHints(string instancePath, out string? conflictingNamespace)
    {
        try
        {
            string full = Path.GetFullPath(instancePath);
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using FileStream stream = File.OpenRead(full);
            using var reader = XmlReader.Create(stream, settings, new Uri(full).AbsoluteUri);
            return Validation.InstanceSchemaHints.Collect(XDocument.Load(reader), new Uri(full).AbsoluteUri, out conflictingNamespace);
        }
        catch (XmlException)
        {
            conflictingNamespace = null;
            return Array.Empty<string>();
        }
        catch (IOException)
        {
            conflictingNamespace = null;
            return Array.Empty<string>();
        }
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
