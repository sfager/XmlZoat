using System;
using System.Collections.Generic;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;

namespace XmlZoat.Xml.Parsing;

/// <summary>
/// The tokenized attribute types (ID, IDREF, IDREFS, ENTITY, ENTITIES) declared by <c>&lt;!ATTLIST&gt;</c>
/// declarations in a document's internal DTD subset, so <c>fn:id</c>, <c>fn:idref</c> and XPointer shorthand
/// pointers work without a schema (design.md Section 6). <see cref="System.Xml.XmlReader"/> does not expose
/// DTD attribute types through a public API that also honours entity-expansion limits, so the declarations
/// are read here. External subsets are never fetched, and parameter-entity references are not expanded.
/// </summary>
internal sealed class DtdAttributeTypes
{
    private readonly Dictionary<string, int> _types = new(StringComparer.Ordinal);

    /// <summary>Whether any declaration was recorded.</summary>
    public bool IsEmpty => _types.Count == 0;

    /// <summary>The type annotation for attribute <paramref name="attribute"/> of element <paramref name="element"/> (both as written), or <see cref="TypeCodes.UntypedAtomic"/>.</summary>
    public int Lookup(string element, string attribute) =>
        _types.TryGetValue(element + "\u0001" + attribute, out int code) ? code : TypeCodes.UntypedAtomic;

    /// <summary>Reads the declarations in <paramref name="internalSubset"/>.</summary>
    public void AddSubset(string internalSubset)
    {
        string text = StripComments(internalSubset);
        int pos = 0;
        while (true)
        {
            int start = text.IndexOf("<!ATTLIST", pos, StringComparison.Ordinal);
            if (start < 0)
            {
                return;
            }

            int i = start + "<!ATTLIST".Length;
            List<string> tokens = Tokenize(text, ref i);
            pos = i;
            if (tokens.Count == 0)
            {
                continue;
            }

            string element = tokens[0];
            int t = 1;
            while (t + 1 < tokens.Count)
            {
                string attribute = tokens[t];
                string type = tokens[t + 1];
                t += 2;
                if (type == "NOTATION" && t < tokens.Count)
                {
                    t++; // the enumeration of notation names
                }

                // Skip the default declaration: #REQUIRED, #IMPLIED, or [#FIXED] "value".
                if (t < tokens.Count)
                {
                    t += tokens[t] == "#FIXED" ? 2 : 1;
                }

                int code = type switch
                {
                    "ID" => TypeCodes.ID,
                    "IDREF" => TypeCodes.IDREF,
                    "IDREFS" => TypeCodes.IDREFS,
                    "ENTITY" => TypeCodes.ENTITY,
                    "ENTITIES" => TypeCodes.ENTITIES,
                    _ => TypeCodes.UntypedAtomic,
                };
                if (code != TypeCodes.UntypedAtomic)
                {
                    _types[element + "\u0001" + attribute] = code;
                }
            }
        }
    }

    internal static string StripComments(string s)
    {
        if (s.IndexOf("<!--", StringComparison.Ordinal) < 0)
        {
            return s;
        }

        var sb = new System.Text.StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            int c = s.IndexOf("<!--", i, StringComparison.Ordinal);
            if (c < 0)
            {
                sb.Append(s, i, s.Length - i);
                break;
            }

            sb.Append(s, i, c - i);
            int end = s.IndexOf("-->", c + 4, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            i = end + 3;
        }

        return sb.ToString();
    }

    /// <summary>Splits an ATTLIST body (up to its closing <c>&gt;</c>) into tokens; quoted strings and parenthesised enumerations are single tokens.</summary>
    internal static List<string> Tokenize(string s, ref int i)
    {
        var tokens = new List<string>();
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '>')
            {
                i++;
                break;
            }

            if (XmlChars.IsWhitespace(c))
            {
                i++;
                continue;
            }

            int start = i;
            if (c == '"' || c == '\'')
            {
                int close = s.IndexOf(c, i + 1);
                i = close < 0 ? s.Length : close + 1;
            }
            else if (c == '(')
            {
                int close = s.IndexOf(')', i + 1);
                i = close < 0 ? s.Length : close + 1;
            }
            else
            {
                while (i < s.Length && !XmlChars.IsWhitespace(s[i]) && s[i] != '>' && s[i] != '"' && s[i] != '\'' && s[i] != '(')
                {
                    i++;
                }
            }

            tokens.Add(s.Substring(start, i - start));
        }

        return tokens;
    }
}
