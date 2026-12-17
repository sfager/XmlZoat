using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Serialization;

namespace XmlZoat.Xslt.Runtime;

/// <summary>One output definition (XSLT 2.0 §20): the merged <c>xsl:output</c> declarations of one name, as serialization parameters.</summary>
internal sealed class OutputDefinition
{
    /// <summary>The serialization parameters by name; <c>cdata-section-elements</c> holds space-separated expanded names in Clark notation.</summary>
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>The names of the character maps, in the order of <c>use-character-maps</c>.</summary>
    public List<string> CharacterMaps { get; } = new();
}

/// <summary>The output definitions and character maps of a stylesheet, by name; the unnamed definition has the empty name.</summary>
internal sealed class OutputTable
{
    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    private readonly Dictionary<string, OutputDefinition> _definitions = new(StringComparer.Ordinal);

    /// <summary>The characters each character map replaces, with the maps it uses already applied.</summary>
    public Dictionary<string, Dictionary<int, string>> CharacterMaps { get; } = new(StringComparer.Ordinal);

    /// <summary>The <c>version</c> of the principal stylesheet module.</summary>
    public string? PrincipalVersion { get; set; }

    public void Add(string name, OutputDefinition definition) => _definitions[name] = definition;

    public bool Contains(string name) => _definitions.ContainsKey(name);

    /// <summary>The serialization parameters of the definition <paramref name="name"/>, empty if there is none.</summary>
    public IReadOnlyDictionary<string, string> ValuesOf(string name) =>
        _definitions.TryGetValue(name, out OutputDefinition? definition) ? definition.Values : new Dictionary<string, string>();

    /// <summary>
    /// The serialization options for the result tree <paramref name="result"/> under the definition <paramref name="name"/>, with the
    /// parameters of an <c>xsl:result-document</c> in <paramref name="overrides"/> and its character maps in <paramref name="extraMaps"/> (§20.1);
    /// <paramref name="explicitResult"/> is true for a tree made by <c>xsl:result-document</c>.
    /// </summary>
    public SerializationOptions Options(string name, IReadOnlyDictionary<string, string>? overrides, IReadOnlyList<string>? extraMaps, NodeItem? result, bool explicitResult = false)
    {
        _definitions.TryGetValue(name, out OutputDefinition? definition);
        var values = new Dictionary<string, string>(definition?.Values ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        if (overrides is not null)
        {
            foreach (KeyValuePair<string, string> pair in overrides)
            {
                if (pair.Key == "cdata-section-elements" && values.TryGetValue(pair.Key, out string? existing))
                {
                    values[pair.Key] = existing + " " + pair.Value;
                }
                else
                {
                    values[pair.Key] = pair.Value;
                }
            }
        }

        if (!values.TryGetValue("method", out string? chosenMethod))
        {
            values["method"] = chosenMethod = DefaultMethod(result, explicitResult);
        }

        // XSLT 1.0 §16.2: with the html method indent defaults to yes (XSLT 2.0 Serialization 1.0 defaults it to no).
        if (chosenMethod == "html" && !values.ContainsKey("indent") && double.TryParse(PrincipalVersion, NumberStyles.Float, CultureInfo.InvariantCulture, out double principal) && principal < 2.0)
        {
            values["indent"] = "yes";
        }

        Dictionary<int, string>? map = null;
        foreach (IEnumerable<string>? names in new IEnumerable<string>?[] { definition?.CharacterMaps, extraMaps })
        {
            if (names is null)
            {
                continue;
            }

            foreach (string mapName in names)
            {
                if (CharacterMaps.TryGetValue(mapName, out Dictionary<int, string>? entries))
                {
                    map ??= new Dictionary<int, string>();
                    foreach (KeyValuePair<int, string> entry in entries)
                    {
                        map[entry.Key] = entry.Value;
                    }
                }
            }
        }

        return SerializationOptions.FromParameters(values, null, map);
    }

    /// <summary>The method a definition without a <c>method</c> gets, from the first element of the result tree (§20.1).</summary>
    private string DefaultMethod(NodeItem? result, bool explicitResult)
    {
        if (result is null || result.Tree.Count == 0 || result.Tree.Kind(0) != NodeKind.Document)
        {
            return "xml";
        }

        TinyTree tree = result.Tree;
        for (int child = tree.FirstChild(0); child >= 0; child = tree.NextSibling(child))
        {
            NodeKind kind = tree.Kind(child);
            if (kind == NodeKind.Text)
            {
                if (!WhitespaceRules.IsWhitespace(tree.Content(child)))
                {
                    return "xml";
                }

                continue;
            }

            if (kind != NodeKind.Element)
            {
                continue;
            }

            int code = tree.NameCode(child);
            string uri = NamePool.Shared.GetNamespaceUri(code);
            string local = NamePool.Shared.GetLocalName(code);
            if (uri == XhtmlNamespace && local == "html")
            {
                return PrincipalVersion == "1.0" && !explicitResult ? "xml" : "xhtml";
            }

            return uri.Length == 0 && string.Equals(local, "html", StringComparison.OrdinalIgnoreCase) ? "html" : "xml";
        }

        return "xml";
    }
}
