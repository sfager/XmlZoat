using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

internal sealed partial class XsltCompiler
{
    private sealed class OutputDeclaration
    {
        public OutputDeclaration(string name, int precedence, int order)
        {
            Name = name;
            Precedence = precedence;
            Order = order;
        }

        public string Name { get; }

        public int Precedence { get; }

        public int Order { get; }

        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public List<string> CdataSectionElements { get; } = new();

        public List<string> CharacterMaps { get; } = new();
    }

    private sealed class CharacterMapDeclaration
    {
        public CharacterMapDeclaration(string name, int precedence)
        {
            Name = name;
            Precedence = precedence;
        }

        public string Name { get; }

        public int Precedence { get; }

        public List<string> Uses { get; } = new();

        public Dictionary<int, string> Entries { get; } = new();
    }

    private static readonly string[] YesNoOutputAttributes = { "omit-xml-declaration", "indent", "escape-uri-attributes", "include-content-type", "undeclare-prefixes", "byte-order-mark" };

    private static readonly string[] PlainOutputAttributes = { "version", "encoding", "doctype-public", "doctype-system", "media-type", "normalization-form" };

    private readonly List<OutputDeclaration> _outputDeclarations = new();

    private readonly List<CharacterMapDeclaration> _characterMapDeclarations = new();

    /// <summary><c>xsl:output</c> (XSLT 2.0 §20.1): records the declaration; <see cref="BuildOutputs"/> merges them by name and import precedence.</summary>
    private void CompileOutput(XslElement declaration, int order)
    {
        string name = declaration.Attr("name") is { } lexical ? ResolveQName(declaration, lexical, "output name") : string.Empty;
        var output = new OutputDeclaration(name, declaration.Precedence, order);
        foreach (string attribute in YesNoOutputAttributes)
        {
            if (declaration.Attr(attribute) is { } value)
            {
                output.Values[attribute] = YesNo(value, attribute, "xsl:output");
            }
        }

        foreach (string attribute in PlainOutputAttributes)
        {
            if (declaration.Attr(attribute) is { } value)
            {
                output.Values[attribute] = value;
            }
        }

        if (declaration.Attr("standalone") is { } standalone)
        {
            output.Values["standalone"] = standalone.Trim() is "yes" or "no" or "omit" ? standalone.Trim() : throw XsltErrors.Error("XTSE0020", "The standalone attribute of xsl:output must be yes, no or omit.");
        }

        if (declaration.Attr("method") is { } method)
        {
            output.Values["method"] = OutputMethod(declaration, method);
        }

        if (declaration.Attr("cdata-section-elements") is { } cdata)
        {
            output.CdataSectionElements.AddRange(ElementNames(declaration, cdata));
        }

        if (declaration.Attr("use-character-maps") is { } maps)
        {
            output.CharacterMaps.AddRange(QNameList(declaration, maps));
        }

        _outputDeclarations.Add(output);
    }

    private static string YesNo(string value, string attribute, string element) =>
        value.Trim() is "yes" or "no" ? value.Trim() : throw XsltErrors.Error("XTSE0020", "The " + attribute + " attribute of " + element + " must be yes or no.");

    /// <summary>The method of an output definition: one of the four standard methods, or a QName whose behaviour is implementation-defined (§20.1).</summary>
    private static string OutputMethod(XslElement at, string method)
    {
        string trimmed = method.Trim();
        if (trimmed is "xml" or "html" or "xhtml" or "text")
        {
            return trimmed;
        }

        // A prefixed method is checked as a QName and passed on; the serializer reports that it does not support it.
        try
        {
            return ResolveQName(at, trimmed, "output method");
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "XTSE0020")
        {
            throw XsltErrors.Error("XTSE1570", "The output method '" + method + "' is not a valid QName.");
        }
    }

    private static IEnumerable<string> QNameList(XslElement at, string text)
    {
        foreach (string token in text.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return ResolveQName(at, token, "name");
        }
    }

    /// <summary>The element names of <c>cdata-section-elements</c>; an unprefixed name has the default namespace (§20.1).</summary>
    private static IEnumerable<string> ElementNames(XslElement at, string text)
    {
        foreach (string token in text.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.IndexOf(':') < 0 && at.Namespaces.TryGetValue(string.Empty, out string? defaultUri) && defaultUri.Length > 0)
            {
                ResolveQName(at, token, "element name");
                yield return "{" + defaultUri + "}" + token;
            }
            else
            {
                yield return ResolveQName(at, token, "element name");
            }
        }
    }

    /// <summary><c>xsl:character-map</c> (XSLT 2.0 §20.1): records the map; <see cref="BuildOutputs"/> resolves the maps it uses.</summary>
    private void CompileCharacterMap(XslElement declaration)
    {
        string name = ResolveQName(declaration, RequiredAttribute(declaration, "name"), "character map name");
        var map = new CharacterMapDeclaration(name, declaration.Precedence);
        if (declaration.Attr("use-character-maps") is { } uses)
        {
            map.Uses.AddRange(QNameList(declaration, uses));
        }

        foreach (XslNode child in declaration.Children)
        {
            if (child is XslText text)
            {
                if (text.Text.Trim().Length > 0)
                {
                    throw XsltErrors.Error("XTSE0010", "xsl:character-map has text content.");
                }

                continue;
            }

            var entry = (XslElement)child;
            if (entry is not { IsXsl: true, LocalName: "output-character" })
            {
                throw XsltErrors.Error("XTSE0010", "xsl:character-map has the unexpected child " + entry.LocalName + ".");
            }

            string character = RequiredAttribute(entry, "character");
            string replacement = RequiredAttribute(entry, "string");
            if (character.Length == 0 || character.Length > 2 || (character.Length == 2 && !char.IsSurrogatePair(character[0], character[1])))
            {
                throw XsltErrors.Error("XTSE0020", "The character attribute of xsl:output-character is not a single character.");
            }

            if (character.Length == 2)
            {
                throw new XsltNotImplementedException("a character map for a character outside the Basic Multilingual Plane");
            }

            // A character mapped twice in one map takes the last string (XSLT 2.0 §20.1, a recoverable situation).
            map.Entries[character[0]] = replacement;
        }

        _characterMapDeclarations.Add(map);
    }

    /// <summary>Merges the output definitions and resolves the character maps (XSLT 2.0 §20.1).</summary>
    private void BuildOutputs()
    {
        // The character map of a name is the declaration of the highest import precedence; two of that precedence are an error.
        var maps = new Dictionary<string, CharacterMapDeclaration>(StringComparer.Ordinal);
        foreach (CharacterMapDeclaration map in _characterMapDeclarations)
        {
            if (maps.TryGetValue(map.Name, out CharacterMapDeclaration? existing))
            {
                if (existing.Precedence == map.Precedence)
                {
                    throw XsltErrors.Error("XTSE1580", "There are two character maps named " + map.Name + " with the same import precedence.");
                }

                if (existing.Precedence > map.Precedence)
                {
                    continue;
                }
            }

            maps[map.Name] = map;
        }

        foreach (CharacterMapDeclaration map in maps.Values)
        {
            ResolveCharacterMap(map.Name, maps, new List<string>());
        }

        var byName = new Dictionary<string, List<OutputDeclaration>>(StringComparer.Ordinal);
        foreach (OutputDeclaration output in _outputDeclarations)
        {
            if (!byName.TryGetValue(output.Name, out List<OutputDeclaration>? list))
            {
                byName[output.Name] = list = new List<OutputDeclaration>();
            }

            list.Add(output);
        }

        foreach (KeyValuePair<string, List<OutputDeclaration>> pair in byName)
        {
            var definition = new OutputDefinition();
            var precedenceOf = new Dictionary<string, int>(StringComparer.Ordinal);
            var cdata = new List<string>();
            List<OutputDeclaration> declarations = pair.Value;
            declarations.Sort((a, b) => a.Precedence != b.Precedence ? a.Precedence.CompareTo(b.Precedence) : a.Order.CompareTo(b.Order));
            foreach (OutputDeclaration output in declarations)
            {
                foreach (KeyValuePair<string, string> value in output.Values)
                {
                    // A value from a higher precedence replaces one from a lower; two of the same precedence must agree (XTSE1560).
                    if (precedenceOf.TryGetValue(value.Key, out int seen) && seen == output.Precedence && definition.Values[value.Key] != value.Value)
                    {
                        throw XsltErrors.Error("XTSE1560", "Two xsl:output declarations with the same import precedence give different values for " + value.Key + ".");
                    }

                    precedenceOf[value.Key] = output.Precedence;
                    definition.Values[value.Key] = value.Value;
                }

                cdata.AddRange(output.CdataSectionElements);
                foreach (string map in output.CharacterMaps)
                {
                    if (!maps.ContainsKey(map))
                    {
                        throw XsltErrors.Error("XTSE1590", "The character map " + map + " named by xsl:output is not declared.");
                    }

                    definition.CharacterMaps.Add(map);
                }
            }

            if (cdata.Count > 0)
            {
                definition.Values["cdata-section-elements"] = string.Join(" ", cdata);
            }

            _program.Outputs.Add(pair.Key, definition);
        }
    }

    private Dictionary<int, string> ResolveCharacterMap(string name, Dictionary<string, CharacterMapDeclaration> maps, List<string> path)
    {
        if (_program.Outputs.CharacterMaps.TryGetValue(name, out Dictionary<int, string>? done))
        {
            return done;
        }

        if (!maps.TryGetValue(name, out CharacterMapDeclaration? map))
        {
            throw XsltErrors.Error("XTSE1590", "The character map " + name + " is not declared.");
        }

        if (path.Contains(name))
        {
            throw XsltErrors.Error("XTSE1600", "The character map " + name + " uses itself.");
        }

        path.Add(name);

        // The maps a map uses come first, so its own entries take precedence over theirs (§20.1).
        var result = new Dictionary<int, string>();
        foreach (string used in map.Uses)
        {
            foreach (KeyValuePair<int, string> entry in ResolveCharacterMap(used, maps, path))
            {
                result[entry.Key] = entry.Value;
            }
        }

        foreach (KeyValuePair<int, string> entry in map.Entries)
        {
            result[entry.Key] = entry.Value;
        }

        path.RemoveAt(path.Count - 1);
        _program.Outputs.CharacterMaps[name] = result;
        return result;
    }
}

internal sealed partial class XsltCompiler
{
    private readonly Dictionary<string, KeyValuePair<string, string>> _aliases = new(StringComparer.Ordinal);

    private readonly Dictionary<string, int> _aliasPrecedence = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>xsl:namespace-alias</c> (XSLT 2.0 §11.1.4). For each stylesheet namespace the declaration of highest import precedence
    /// wins; two of the same precedence naming different result namespaces are an error (XTSE0810).
    /// </summary>
    private void DeclareNamespaceAliases()
    {
        var conflict = new HashSet<string>(StringComparer.Ordinal);
        foreach (XslElement declaration in _declarations)
        {
            if (declaration is not { IsXsl: true, LocalName: "namespace-alias" })
            {
                continue;
            }

            string stylesheetUri = AliasNamespace(declaration, RequiredAttribute(declaration, "stylesheet-prefix"), out _);
            string resultUri = AliasNamespace(declaration, RequiredAttribute(declaration, "result-prefix"), out string resultPrefix);
            if (_aliasPrecedence.TryGetValue(stylesheetUri, out int seen))
            {
                if (seen > declaration.Precedence)
                {
                    continue;
                }

                if (seen == declaration.Precedence && _aliases[stylesheetUri].Key != resultUri)
                {
                    conflict.Add(stylesheetUri);
                }
                else if (seen < declaration.Precedence)
                {
                    conflict.Remove(stylesheetUri);
                }
            }

            _aliasPrecedence[stylesheetUri] = declaration.Precedence;
            _aliases[stylesheetUri] = new KeyValuePair<string, string>(resultUri, resultPrefix);
        }

        if (conflict.Count > 0)
        {
            throw XsltErrors.Error("XTSE0810", "Two xsl:namespace-alias declarations of the same import precedence alias the same namespace to different namespaces.");
        }
    }

    private static string AliasNamespace(XslElement at, string prefix, out string resultPrefix)
    {
        string trimmed = prefix.Trim();
        resultPrefix = trimmed == "#default" ? string.Empty : trimmed;
        if (trimmed == "#default")
        {
            return at.Namespaces.TryGetValue(string.Empty, out string? defaultUri) ? defaultUri : string.Empty;
        }

        if (trimmed == "xml")
        {
            return "http://www.w3.org/XML/1998/namespace";
        }

        return at.Namespaces.TryGetValue(trimmed, out string? uri) ? uri : throw XsltErrors.Error("XTSE0812", "The prefix '" + trimmed + "' of xsl:namespace-alias is not declared.");
    }

    /// <summary>The namespace and prefix a literal result element or attribute in <paramref name="uri"/> gets after aliasing.</summary>
    private void Alias(ref string uri, ref string prefix)
    {
        if (_aliases.Count > 0 && _aliases.TryGetValue(uri, out KeyValuePair<string, string> alias))
        {
            uri = alias.Key;
            prefix = alias.Value;
        }
    }
}

internal sealed partial class XsltCompiler
{
    private static readonly string[] ResultDocumentSerialization =
    {
        "method", "byte-order-mark", "cdata-section-elements", "doctype-public", "doctype-system", "encoding", "escape-uri-attributes",
        "include-content-type", "indent", "media-type", "normalization-form", "omit-xml-declaration", "standalone", "undeclare-prefixes",
        "use-character-maps", "output-version",
    };

    /// <summary><c>xsl:result-document</c> (XSLT 2.0 §19.1).</summary>
    private ResultDocumentExpression CompileResultDocument(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: false);
        Expression? Avt(string name) => element.Attr(name) is { } text ? new AvtExpression(CompileAvt(element, text, scope)) : null;
        var attributes = new List<KeyValuePair<string, Expression>>();
        foreach (string name in ResultDocumentSerialization)
        {
            if (Avt(name) is { } value)
            {
                attributes.Add(new KeyValuePair<string, Expression>(name, value));
            }
        }

        Expression body = CompileSequence(element.Children, scope);
        foreach (string name in YesNoOutputAttributes)
        {
            if (element.Attr(name) is { } literal && literal.IndexOf('{') < 0)
            {
                YesNo(literal, name, "xsl:result-document");
            }
        }

        return new ResultDocumentExpression(
            Avt("href"),
            Avt("format"),
            attributes.ToArray(),
            body,
            SettingsFor(spec),
            spec.Validates ? document => Validated(element, spec, document) : null,
            _program.Outputs,
            lexical => ResolveQName(element, lexical, "output name"),
            lexical => string.Join(" ", ElementNames(element, lexical)),
            lexical => new List<string>(QNameList(element, lexical)).ToArray());
    }
}
