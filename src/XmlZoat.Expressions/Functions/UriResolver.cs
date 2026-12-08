using System;
using System.Collections.Generic;
using System.Text;
using NetRegex = System.Text.RegularExpressions.Regex;
using NetRegexOptions = System.Text.RegularExpressions.RegexOptions;
using NetMatch = System.Text.RegularExpressions.Match;

namespace XmlZoat.Expressions.Functions;

/// <summary>URI reference resolution (RFC 3986 §5.2) and the percent-encoding rules of F&amp;O 1.0 §7.4.</summary>
internal static class UriResolver
{
    private static readonly NetRegex Parts = new(@"^(?:([^:/?#]+):)?(?://([^/?#]*))?([^?#]*)(?:\?([^#]*))?(?:#(.*))?$", NetRegexOptions.Singleline | NetRegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="uri"/> has a scheme, so can serve as a base.</summary>
    public static bool IsAbsolute(string uri)
    {
        NetMatch m = Parts.Match(uri);
        return m.Success && m.Groups[1].Success && m.Groups[1].Length > 0 && char.IsLetter(m.Groups[1].Value[0]);
    }

    /// <summary>
    /// Whether <paramref name="uri"/> can be a URI reference: it does not start with a colon (an empty scheme) and
    /// every percent sign is followed by two hex digits (RFC 3986 §2.1, §3.1).
    /// </summary>
    public static bool IsValidReference(string uri)
    {
        if (uri.Length > 0 && uri[0] == ':')
        {
            return false;
        }

        for (int i = 0; i < uri.Length; i++)
        {
            if (uri[i] == '%' && (i + 2 >= uri.Length || !IsHex(uri[i + 1]) || !IsHex(uri[i + 2])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    /// <summary>Resolves <paramref name="relative"/> against the absolute <paramref name="baseUri"/> (RFC 3986 §5.2.2).</summary>
    public static string Resolve(string relative, string baseUri)
    {
        NetMatch r = Parts.Match(relative);
        NetMatch b = Parts.Match(baseUri);
        string scheme, authority, path, query;
        bool hasAuthority, hasQuery;
        if (IsAbsolute(relative))
        {
            return Rebuild(r.Groups[1].Value, r.Groups[2].Success, r.Groups[2].Value, RemoveDotSegments(r.Groups[3].Value), r.Groups[4].Success, r.Groups[4].Value, r);
        }

        scheme = b.Groups[1].Value;
        if (r.Groups[2].Success)
        {
            authority = r.Groups[2].Value;
            hasAuthority = true;
            path = RemoveDotSegments(r.Groups[3].Value);
            query = r.Groups[4].Value;
            hasQuery = r.Groups[4].Success;
        }
        else
        {
            authority = b.Groups[2].Value;
            hasAuthority = b.Groups[2].Success;
            string rp = r.Groups[3].Value;
            if (rp.Length == 0)
            {
                path = b.Groups[3].Value;
                hasQuery = r.Groups[4].Success || b.Groups[4].Success;
                query = r.Groups[4].Success ? r.Groups[4].Value : b.Groups[4].Value;
            }
            else
            {
                path = rp[0] == '/' ? RemoveDotSegments(rp) : RemoveDotSegments(Merge(b, rp));
                hasQuery = r.Groups[4].Success;
                query = r.Groups[4].Value;
            }
        }

        return Rebuild(scheme, hasAuthority, authority, path, hasQuery, query, r);
    }

    private static string Rebuild(string scheme, bool hasAuthority, string authority, string path, bool hasQuery, string query, NetMatch r)
    {
        var sb = new StringBuilder();
        if (scheme.Length > 0)
        {
            sb.Append(scheme).Append(':');
        }

        if (hasAuthority)
        {
            sb.Append("//").Append(authority);
        }

        sb.Append(path);
        if (hasQuery)
        {
            sb.Append('?').Append(query);
        }

        if (r.Groups[5].Success)
        {
            sb.Append('#').Append(r.Groups[5].Value);
        }

        return sb.ToString();
    }

    private static string Merge(NetMatch b, string relativePath)
    {
        string basePath = b.Groups[3].Value;
        if (b.Groups[2].Success && basePath.Length == 0)
        {
            return "/" + relativePath;
        }

        int slash = basePath.LastIndexOf('/');
        return slash < 0 ? relativePath : basePath.Substring(0, slash + 1) + relativePath;
    }

    private static string RemoveDotSegments(string path)
    {
        var output = new List<string>();
        string[] segments = path.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            string s = segments[i];
            bool last = i == segments.Length - 1;
            if (s == ".")
            {
                if (last)
                {
                    output.Add(string.Empty);
                }
            }
            else if (s == "..")
            {
                if (output.Count > 1 || (output.Count == 1 && output[0].Length > 0))
                {
                    output.RemoveAt(output.Count - 1);
                }

                if (last)
                {
                    output.Add(string.Empty);
                }
            }
            else
            {
                output.Add(s);
            }
        }

        string joined = string.Join("/", output);
        return path.StartsWith("/", StringComparison.Ordinal) && !joined.StartsWith("/", StringComparison.Ordinal) ? "/" + joined : joined;
    }

    /// <summary>fn:encode-for-uri (F&amp;O 1.0 §7.4.10): everything except the unreserved characters is percent-encoded.</summary>
    public static string EncodeForUri(string s) => Encode(s, c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.' || c == '~');

    /// <summary>fn:iri-to-uri (§7.4.11): only non-ASCII characters, controls, space and <c>&lt;&gt;"{}|\^`</c> are encoded.</summary>
    public static string IriToUri(string s) => Encode(s, c => c > 32 && c < 127 && "<>\"{}|\\^`".IndexOf(c) < 0);

    /// <summary>fn:escape-html-uri (§7.4.12): only characters outside printable ASCII are encoded.</summary>
    public static string EscapeHtmlUri(string s) => Encode(s, c => c >= 32 && c <= 126);

    private static string Encode(string s, Func<char, bool> keep)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (keep(c))
            {
                sb?.Append(c);
                continue;
            }

            if (sb is null)
            {
                sb = new StringBuilder(s.Length + 8);
                sb.Append(s, 0, i);
            }

            int length = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            foreach (byte b in Encoding.UTF8.GetBytes(s.Substring(i, length)))
            {
                sb.Append('%').Append("0123456789ABCDEF"[b >> 4]).Append("0123456789ABCDEF"[b & 15]);
            }

            i += length - 1;
        }

        return sb is null ? s : sb.ToString();
    }
}
