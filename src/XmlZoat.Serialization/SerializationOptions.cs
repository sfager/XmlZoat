using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Names;

namespace XmlZoat.Serialization;

/// <summary>The serialization error codes (Serialization 1.0 §C).</summary>
internal static class SerializationErrors
{
    public static XmlZoatSerializationException Create(string code, string message) =>
        new(new XdmQName(NamespaceUris.Err, code), message);
}

/// <summary>
/// The output parameters (Serialization 1.0 §3). Defaults are those of the specification; a host sets them from
/// <c>xsl:output</c>, an XQuery <c>declare option output:...</c>, or its own settings.
/// </summary>
internal sealed class SerializationOptions
{
    /// <summary>The namespace of the serialization parameter names in an XQuery option declaration (Serialization 1.0 §3).</summary>
    public const string ParameterNamespace = "http://www.w3.org/2010/xslt-xquery-serialization";

    /// <summary>The output method: <c>xml</c>, <c>xhtml</c>, <c>html</c> or <c>text</c> (§3 method).</summary>
    public string Method { get; init; } = "xml";

    /// <summary><c>omit-xml-declaration</c>; false by default.</summary>
    public bool OmitXmlDeclaration { get; init; }

    /// <summary><c>version</c>: the XML version for <c>xml</c> and <c>xhtml</c>, the HTML version for <c>html</c>.</summary>
    public string? VersionOrNull { get; init; }

    /// <summary>The version written in the XML declaration, <c>1.0</c> unless set.</summary>
    public string Version => VersionOrNull ?? (Method == "html" ? "4.0" : "1.0");

    /// <summary>The <c>encoding</c> name written in the XML declaration and used to decide which characters need a reference.</summary>
    public string EncodingName { get; init; } = "UTF-8";

    /// <summary><c>standalone</c>: null for <c>omit</c>, otherwise true for <c>yes</c> and false for <c>no</c>.</summary>
    public bool? Standalone { get; init; }

    /// <summary><c>doctype-public</c>.</summary>
    public string? DoctypePublic { get; init; }

    /// <summary><c>doctype-system</c>.</summary>
    public string? DoctypeSystem { get; init; }

    /// <summary><c>indent</c>.</summary>
    public bool Indent { get; init; }

    /// <summary><c>cdata-section-elements</c> as Clark names (<c>{uri}local</c>, or <c>local</c> for no namespace).</summary>
    public IReadOnlyCollection<string> CdataSectionElements { get; init; } = Array.Empty<string>();

    /// <summary><c>escape-uri-attributes</c>; true by default.</summary>
    public bool EscapeUriAttributes { get; init; } = true;

    /// <summary><c>include-content-type</c>; true by default.</summary>
    public bool IncludeContentType { get; init; } = true;

    /// <summary><c>media-type</c>, or null for the default of the method.</summary>
    public string? MediaType { get; init; }

    /// <summary><c>normalization-form</c>: null for <c>none</c>.</summary>
    public System.Text.NormalizationForm? NormalizationForm { get; init; }

    /// <summary><c>undeclare-prefixes</c>.</summary>
    public bool UndeclarePrefixes { get; init; }

    /// <summary><c>byte-order-mark</c>.</summary>
    public bool ByteOrderMark { get; init; }

    /// <summary>The characters replaced by strings, from the used character maps (§3 use-character-maps), or null.</summary>
    public IReadOnlyDictionary<int, string>? CharacterMap { get; init; }

    /// <summary>
    /// Builds options from parameter names (local names such as <c>indent</c>) and their lexical values, checking
    /// each as the specification says: SEPM0016 for an invalid value, SESU0007 for an unsupported encoding and
    /// SESU0011 for an unsupported normalization form.
    /// </summary>
    /// <param name="parameters">The parameters; a repeated name takes the last value.</param>
    /// <param name="resolvePrefix">Resolves the prefix of a lexical QName in <c>cdata-section-elements</c>; null if none are bound.</param>
    /// <param name="characterMap">The characters to replace on output (<c>use-character-maps</c>), or null.</param>
    public static SerializationOptions FromParameters(IEnumerable<KeyValuePair<string, string>> parameters, Func<string, string?>? resolvePrefix = null, IReadOnlyDictionary<int, string>? characterMap = null)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> p in parameters)
        {
            values[p.Key] = p.Value;
        }

        string method = "xml";
        if (values.TryGetValue("method", out string? m))
        {
            method = m.Trim();
            if (method is not ("xml" or "xhtml" or "html" or "text"))
            {
                // A method with a prefix is implementation-defined, and none is defined here (§3 method).
                throw SerializationErrors.Create(method.IndexOf(':') >= 0 ? "SESU0006" : "SEPM0016", "The output method '" + method + "' is not supported.");
            }
        }

        string encoding = "UTF-8";
        if (values.TryGetValue("encoding", out string? enc))
        {
            encoding = enc.Trim();
            try
            {
                Encoding.GetEncoding(encoding);
            }
            catch (ArgumentException)
            {
                throw SerializationErrors.Create("SESU0007", "The encoding '" + encoding + "' is not supported.");
            }
        }

        bool? standalone = null;
        if (values.TryGetValue("standalone", out string? sa))
        {
            standalone = sa.Trim() switch
            {
                "yes" => true,
                "no" => false,
                "omit" => null,
                _ => throw Invalid("standalone", sa),
            };
        }

        System.Text.NormalizationForm? form = null;
        if (values.TryGetValue("normalization-form", out string? nf))
        {
            string token = nf.Trim();
            if (token == "NFC")
            {
                form = System.Text.NormalizationForm.FormC;
            }
            else if (token == "NFD")
            {
                form = System.Text.NormalizationForm.FormD;
            }
            else if (token == "NFKC")
            {
                form = System.Text.NormalizationForm.FormKC;
            }
            else if (token == "NFKD")
            {
                form = System.Text.NormalizationForm.FormKD;
            }
            else if (token == "fully-normalized")
            {
                throw SerializationErrors.Create("SESU0011", "The normalization form 'fully-normalized' is not supported.");
            }
            else if (token != "none")
            {
                // A name token that no form of this serializer matches is an unsupported form, not an invalid value.
                if (IsNameToken(token))
                {
                    throw SerializationErrors.Create("SESU0011", "The normalization form '" + token + "' is not supported.");
                }

                throw Invalid("normalization-form", nf);
            }
        }

        string? version = values.TryGetValue("version", out string? v) ? v.Trim() : null;
        bool undeclare = Flag(values, "undeclare-prefixes", false);
        if (undeclare && (version ?? "1.0") == "1.0" && method is "xml" or "xhtml")
        {
            throw SerializationErrors.Create("SEPM0010", "undeclare-prefixes is allowed only with version 1.1.");
        }

        var cdata = new List<string>();
        if (values.TryGetValue("cdata-section-elements", out string? cd))
        {
            foreach (string token in cd.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                cdata.Add(ClarkName(token, resolvePrefix));
            }
        }

        return new SerializationOptions
        {
            Method = method,
            OmitXmlDeclaration = Flag(values, "omit-xml-declaration", false),
            VersionOrNull = version,
            EncodingName = encoding,
            Standalone = standalone,
            DoctypePublic = values.TryGetValue("doctype-public", out string? dp) && dp.Length > 0 ? dp : null,
            DoctypeSystem = values.TryGetValue("doctype-system", out string? ds) && ds.Length > 0 ? ds : null,
            Indent = Flag(values, "indent", false),
            CdataSectionElements = cdata,
            EscapeUriAttributes = Flag(values, "escape-uri-attributes", true),
            IncludeContentType = Flag(values, "include-content-type", true),
            MediaType = values.TryGetValue("media-type", out string? mt) ? mt : null,
            NormalizationForm = form,
            UndeclarePrefixes = undeclare,
            ByteOrderMark = Flag(values, "byte-order-mark", false),
            CharacterMap = characterMap,
        };
    }

    private static bool IsNameToken(string token)
    {
        foreach (char c in token)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('.' or '-' or '_' or ':'))
            {
                return false;
            }
        }

        return token.Length > 0;
    }

    private static XmlZoatSerializationException Invalid(string name, string value) =>
        SerializationErrors.Create("SEPM0016", "'" + value + "' is not a valid value for the serialization parameter " + name + ".");

    private static bool Flag(Dictionary<string, string> values, string name, bool defaultValue)
    {
        if (!values.TryGetValue(name, out string? text))
        {
            return defaultValue;
        }

        return text.Trim() switch
        {
            "yes" => true,
            "no" => false,
            _ => throw Invalid(name, text),
        };
    }

    private static string ClarkName(string token, Func<string, string?>? resolvePrefix)
    {
        if (token.Length > 0 && token[0] == '{')
        {
            return token;
        }

        int colon = token.IndexOf(':');
        if (colon < 0)
        {
            return token;
        }

        string prefix = token.Substring(0, colon);
        string uri = resolvePrefix?.Invoke(prefix) ?? throw Invalid("cdata-section-elements", token);
        return "{" + uri + "}" + token.Substring(colon + 1);
    }

    private static readonly char[] Whitespace = { (char)32, (char)9, (char)13, (char)10 };

    internal static string ClarkOf(string uri, string local) => uri.Length == 0 ? local : "{" + uri + "}" + local;
}
