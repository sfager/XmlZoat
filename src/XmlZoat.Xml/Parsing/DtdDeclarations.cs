using System;
using System.Collections.Generic;
using XmlZoat.Core.Trees;

namespace XmlZoat.Xml.Parsing;

/// <summary>
/// Reads the unparsed entity and notation declarations of a document's internal DTD subset (XML 1.0 §4.2.2 and §4.7), which the data
/// model keeps (XDM 1.0 §6.1.1). Like <see cref="DtdAttributeTypes"/> it reads the declarations itself, because <see cref="System.Xml.XmlReader"/>
/// does not expose them. External subsets are never fetched, and parameter-entity references are not expanded.
/// </summary>
internal static class DtdDeclarations
{
    private static readonly char[] Whitespace = { ' ', '\t', '\r', '\n' };

    /// <summary>Reads the declarations in <paramref name="internalSubset"/>. System identifiers are resolved against <paramref name="baseUri"/> when it is an absolute URI.</summary>
    public static void Read(string internalSubset, string? baseUri, List<UnparsedEntityInfo> entities, List<NotationInfo> notations)
    {
        string text = DtdAttributeTypes.StripComments(internalSubset);
        ReadDeclarations(text, "<!ENTITY", baseUri, entities, notations);
        ReadDeclarations(text, "<!NOTATION", baseUri, entities, notations);
    }

    private static void ReadDeclarations(string text, string keyword, string? baseUri, List<UnparsedEntityInfo> entities, List<NotationInfo> notations)
    {
        int pos = 0;
        while (true)
        {
            int start = text.IndexOf(keyword, pos, StringComparison.Ordinal);
            if (start < 0)
            {
                return;
            }

            int i = start + keyword.Length;
            List<string> tokens = DtdAttributeTypes.Tokenize(text, ref i);
            pos = i;
            if (keyword == "<!ENTITY")
            {
                ReadEntity(tokens, baseUri, entities);
            }
            else
            {
                ReadNotation(tokens, baseUri, notations);
            }
        }
    }

    // <!ENTITY name SYSTEM "sys" NDATA notation> and <!ENTITY name PUBLIC "pub" "sys" NDATA notation>; other entities are not unparsed.
    private static void ReadEntity(List<string> t, string? baseUri, List<UnparsedEntityInfo> entities)
    {
        if (t.Count < 5 || t[0] == "%")
        {
            return;
        }

        string name = t[0];
        int i = 1;
        string? publicId = null;
        if (t[i] == "PUBLIC")
        {
            if (i + 1 >= t.Count)
            {
                return;
            }

            publicId = Unquote(t[i + 1]);
            i += 2;
        }
        else if (t[i] == "SYSTEM")
        {
            i++;
        }
        else
        {
            return;
        }

        if (i + 2 >= t.Count || t[i + 1] != "NDATA")
        {
            return;
        }

        string? systemId = Unquote(t[i]);
        entities.Add(new UnparsedEntityInfo(name, systemId is null ? null : Resolve(baseUri, systemId), publicId is null ? null : NormalizePublicId(publicId), t[i + 2], systemId));
    }

    // <!NOTATION name SYSTEM "sys"> | <!NOTATION name PUBLIC "pub" ["sys"]>
    private static void ReadNotation(List<string> t, string? baseUri, List<NotationInfo> notations)
    {
        if (t.Count < 3)
        {
            return;
        }

        string? publicId = null;
        string? systemId = null;
        if (t[1] == "SYSTEM")
        {
            systemId = Unquote(t[2]);
        }
        else if (t[1] == "PUBLIC")
        {
            publicId = Unquote(t[2]);
            if (t.Count > 3)
            {
                systemId = Unquote(t[3]);
            }
        }
        else
        {
            return;
        }

        notations.Add(new NotationInfo(t[0], systemId is null ? null : Resolve(baseUri, systemId), publicId is null ? null : NormalizePublicId(publicId), systemId));
    }

    private static string? Unquote(string token) =>
        token.Length >= 2 && (token[0] == '"' || token[0] == '\'') && token[token.Length - 1] == token[0] ? token.Substring(1, token.Length - 2) : null;

    /// <summary>XML 1.0 §4.2.2: white space in a public identifier is normalized to single spaces.</summary>
    private static string NormalizePublicId(string id) => string.Join(" ", id.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries));

    private static string Resolve(string? baseUri, string systemId)
    {
        if (Uri.TryCreate(systemId, UriKind.Absolute, out Uri? absolute))
        {
            return absolute.AbsoluteUri;
        }

        return baseUri is not null && Uri.TryCreate(baseUri, UriKind.Absolute, out Uri? parent) && Uri.TryCreate(parent, systemId, out Uri? combined)
            ? combined.AbsoluteUri
            : systemId;
    }
}
