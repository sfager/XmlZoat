using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace XmlZoat.Schema.Validation;

/// <summary>
/// The schema location hints of an instance document: <c>xsi:schemaLocation</c> and <c>xsi:noNamespaceSchemaLocation</c>
/// (XSD 1.1 Part 1 §4.3.2). A processor may use or ignore them; XmlZoat reads the documents they name through its
/// <see cref="IResourceResolver"/> and adds them to the schema.
/// </summary>
internal static class InstanceSchemaHints
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>
    /// The absolute URIs of the schema documents <paramref name="instance"/> names, in document order and without
    /// duplicates, resolved against <paramref name="baseUri"/>. A location that is not a valid URI reference is skipped.
    /// <paramref name="conflictingNamespace"/> is the first namespace that two hints give different documents for, or null.
    /// </summary>
    public static IReadOnlyList<string> Collect(XDocument instance, string? baseUri, out string? conflictingNamespace)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var byNamespace = new Dictionary<string, string>(StringComparer.Ordinal);
        string? conflict = null;
        if (instance.Root is null)
        {
            conflictingNamespace = null;
            return result;
        }

        Uri? baseUriValue = baseUri is not null && Uri.TryCreate(baseUri, UriKind.Absolute, out Uri? b) ? b : null;
        foreach (XElement element in instance.Root.DescendantsAndSelf())
        {
            if (element.Attribute(Xsi + "schemaLocation") is { } pairs)
            {
                string[] parts = pairs.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 1; i < parts.Length; i += 2)
                {
                    Add(parts[i - 1], parts[i]);
                }
            }

            if (element.Attribute(Xsi + "noNamespaceSchemaLocation") is { } single)
            {
                Add(string.Empty, single.Value.Trim());
            }
        }

        conflictingNamespace = conflict;
        return result;

        void Add(string targetNamespace, string location)
        {
            Uri? uri;
            if (!(baseUriValue is not null ? Uri.TryCreate(baseUriValue, location, out uri) : Uri.TryCreate(location, UriKind.Absolute, out uri)) || uri is null)
            {
                return;
            }

            string absolute = uri.GetLeftPart(UriPartial.Query);
            if (byNamespace.TryGetValue(targetNamespace, out string? earlier))
            {
                if (earlier != absolute)
                {
                    conflict ??= targetNamespace;
                }
            }
            else
            {
                byNamespace[targetNamespace] = absolute;
            }

            if (seen.Add(absolute))
            {
                result.Add(absolute);
            }
        }
    }
}
