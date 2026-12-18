using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.Xml.XInclude;

/// <summary>Evaluates the XPath 1.0 expression of an <c>xpointer()</c> pointer part. Supplied by a higher layer, because the XPath engine is above this one.</summary>
internal interface IXPointerXPath
{
    /// <summary>
    /// Evaluates <paramref name="expression"/> with <paramref name="root"/> as the context node and returns the nodes in document order,
    /// or null if the expression is invalid or does not yield a node-set. <paramref name="namespaces"/> are the bindings of earlier <c>xmlns()</c> parts.
    /// </summary>
    NodeItem[]? Select(NodeItem root, string expression, IReadOnlyList<KeyValuePair<string, string>> namespaces);
}

/// <summary>The pointer is not syntactically valid (XPointer Framework §3.1 and §4); XInclude 1.0 §4.2.3 treats this as a resource error.</summary>
internal sealed class XPointerSyntaxException : Exception
{
    public XPointerSyntaxException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Resolves the <c>xpointer</c> attribute of <c>xi:include</c>: the XPointer Framework (W3C Recommendation, 25 March 2003) with the
/// <c>element()</c> scheme (W3C Recommendation, 25 March 2003), the <c>xmlns()</c> scheme (W3C Recommendation, 25 March 2003) and the
/// <c>xpointer()</c> scheme, which runs XPath 1.0 through <see cref="IXPointerXPath"/>.
/// </summary>
internal static class XPointer
{
    private readonly struct Part
    {
        public Part(string scheme, string data)
        {
            Scheme = scheme;
            Data = data;
        }

        public string Scheme { get; }

        public string Data { get; }
    }

    /// <summary>
    /// Returns the nodes the pointer identifies in <paramref name="tree"/>, or null if it identifies nothing (a "sub-resource error", XPointer Framework §4).
    /// </summary>
    /// <exception cref="XPointerSyntaxException">The pointer is not well formed.</exception>
    public static IReadOnlyList<NodeItem>? Resolve(TinyTree tree, string pointer, IXPointerXPath? xpath)
    {
        string trimmed = pointer.Trim(' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            throw new XPointerSyntaxException("The xpointer is empty.");
        }

        if (IsNcName(trimmed))
        {
            List<NodeItem> byId = ById(tree, trimmed);
            return byId.Count == 0 ? null : byId;
        }

        List<Part> parts = Parse(trimmed);
        var namespaces = new List<KeyValuePair<string, string>>();
        foreach (Part part in parts)
        {
            IReadOnlyList<NodeItem>? found = null;
            switch (part.Scheme)
            {
                case "xmlns":
                    BindNamespace(part.Data, namespaces);
                    continue;
                case "element":
                    found = ElementScheme(tree, part.Data);
                    break;
                case "xpointer":
                    found = xpath?.Select(NodeItem.Root(tree), part.Data, namespaces);
                    break;
            }

            if (found is { Count: > 0 })
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Splits a scheme-based pointer into its parts (XPointer Framework §3.2).</summary>
    private static List<Part> Parse(string pointer)
    {
        var parts = new List<Part>();
        int i = 0;
        while (true)
        {
            while (i < pointer.Length && IsSpace(pointer[i]))
            {
                i++;
            }

            if (i >= pointer.Length)
            {
                break;
            }

            int nameStart = i;
            while (i < pointer.Length && pointer[i] != '(' && !IsSpace(pointer[i]))
            {
                i++;
            }

            string scheme = pointer.Substring(nameStart, i - nameStart);
            if (i >= pointer.Length || pointer[i] != '(' || !IsQName(scheme))
            {
                throw new XPointerSyntaxException("The xpointer '" + pointer + "' is not a name or a sequence of scheme(data) parts.");
            }

            i++;
            var data = new StringBuilder();
            int depth = 1;
            while (true)
            {
                if (i >= pointer.Length)
                {
                    throw new XPointerSyntaxException("The xpointer '" + pointer + "' has an unbalanced parenthesis.");
                }

                char c = pointer[i++];
                if (c == '^')
                {
                    if (i >= pointer.Length || pointer[i] is not ('^' or '(' or ')'))
                    {
                        throw new XPointerSyntaxException("The xpointer '" + pointer + "' uses '^' other than to escape '^', '(' or ')'.");
                    }

                    data.Append(pointer[i++]);
                }
                else if (c == '(')
                {
                    depth++;
                    data.Append(c);
                }
                else if (c == ')')
                {
                    if (--depth == 0)
                    {
                        break;
                    }

                    data.Append(c);
                }
                else
                {
                    data.Append(c);
                }
            }

            parts.Add(new Part(scheme, data.ToString()));
        }

        return parts;
    }

    /// <summary>The <c>xmlns()</c> scheme: <c>NCName = URI</c>. A part with invalid data is ignored (XPointer xmlns() Scheme §3).</summary>
    private static void BindNamespace(string data, List<KeyValuePair<string, string>> namespaces)
    {
        int equals = data.IndexOf('=');
        if (equals < 0)
        {
            return;
        }

        string prefix = data.Substring(0, equals).Trim(' ', '\t', '\r', '\n');
        string uri = data.Substring(equals + 1).Trim(' ', '\t', '\r', '\n');
        if (IsNcName(prefix) && uri.Length > 0)
        {
            namespaces.Add(new KeyValuePair<string, string>(prefix, uri));
        }
    }

    /// <summary>The <c>element()</c> scheme: an ID, a child sequence, or an ID followed by a child sequence (XPointer element() Scheme §3).</summary>
    private static NodeItem[]? ElementScheme(TinyTree tree, string data)
    {
        int slash = data.IndexOf('/');
        string name = slash < 0 ? data : data.Substring(0, slash);
        string sequence = slash < 0 ? string.Empty : data.Substring(slash);
        if (name.Length == 0 && sequence.Length == 0)
        {
            return null;
        }

        int current;
        if (name.Length > 0)
        {
            if (!IsNcName(name))
            {
                return null;
            }

            List<NodeItem> byId = ById(tree, name);
            if (byId.Count == 0)
            {
                return null;
            }

            current = byId[0].Index;
        }
        else
        {
            current = 0;
        }

        // A child sequence is /n/n/n with n a positive integer: the n-th element child at each step.
        int i = 0;
        while (i < sequence.Length)
        {
            if (sequence[i] != '/')
            {
                return null;
            }

            int start = ++i;
            while (i < sequence.Length && sequence[i] >= '0' && sequence[i] <= '9')
            {
                i++;
            }

            if (i == start || !int.TryParse(sequence.Substring(start, i - start), out int n) || n < 1)
            {
                return null;
            }

            int child = NthElementChild(tree, current, n);
            if (child < 0)
            {
                return null;
            }

            current = child;
        }

        return new[] { NodeItem.ForTreeNode(tree, current) };
    }

    private static int NthElementChild(TinyTree tree, int parent, int n)
    {
        int end = tree.SubtreeEnd(parent);
        int childDepth = tree.Depth(parent) + 1;
        for (int i = parent + 1; i < end; i++)
        {
            if (tree.Depth(i) == childDepth && tree.Kind(i) == NodeKind.Element && --n == 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>A shorthand pointer: the elements with an attribute of type ID whose value is <paramref name="id"/> (XPointer Framework §3.1).</summary>
    private static List<NodeItem> ById(TinyTree tree, string id)
    {
        var found = new List<NodeItem>();
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Kind(i) != NodeKind.Element)
            {
                continue;
            }

            IndexRange atts = tree.Attributes(i);
            for (int a = atts.First; a < atts.End; a++)
            {
                if (tree.AttType[a] == TypeCodes.ID && string.Equals(tree.AttValue[a], id, StringComparison.Ordinal))
                {
                    found.Add(NodeItem.ForTreeNode(tree, i));
                    break;
                }
            }
        }

        return found;
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static bool IsNcName(string s)
    {
        if (s.Length == 0)
        {
            return false;
        }

        try
        {
            return XmlConvert.VerifyNCName(s) is not null;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool IsQName(string s)
    {
        int colon = s.IndexOf(':');
        return colon < 0 ? IsNcName(s) : IsNcName(s.Substring(0, colon)) && IsNcName(s.Substring(colon + 1));
    }
}
