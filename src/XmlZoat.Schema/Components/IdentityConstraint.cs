using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace XmlZoat.Schema.Components;

/// <summary>The kind of an identity constraint (XSD 1.1 Part 1 §3.11).</summary>
internal enum IdentityKind : byte
{
    Unique,
    Key,
    KeyRef,
}

/// <summary>A name test of the restricted XPath of identity constraints: a name, <c>*</c> or <c>prefix:*</c>.</summary>
internal readonly struct NameTest
{
    public NameTest(string? ns, string? local)
    {
        Namespace = ns;
        Local = local;
    }

    /// <summary>The namespace, or null for any.</summary>
    public string? Namespace { get; }

    /// <summary>The local name, or null for any.</summary>
    public string? Local { get; }

    public bool Matches(XName name) => (Local is null || Local == name.LocalName) && (Namespace is null || Namespace == name.NamespaceName);
}

/// <summary>One path of a selector or field: <c>(.//)? step (/ step)* (/ @name)?</c>.</summary>
internal sealed class IdentityPath
{
    public IdentityPath(bool descendant, IReadOnlyList<NameTest?> steps, NameTest? attribute)
    {
        Descendant = descendant;
        Steps = steps;
        Attribute = attribute;
    }

    /// <summary>True when the path starts with <c>.//</c>.</summary>
    public bool Descendant { get; }

    /// <summary>The child steps; null is the self step <c>.</c>.</summary>
    public IReadOnlyList<NameTest?> Steps { get; }

    /// <summary>For a field, the attribute test of a final <c>@name</c> step.</summary>
    public NameTest? Attribute { get; }

    /// <summary>The elements the path selects from <paramref name="start"/> (the attribute step is not applied).</summary>
    public List<XElement> SelectElements(XElement start)
    {
        var current = new List<XElement>();
        if (Descendant)
        {
            current.Add(start);
            foreach (XElement d in start.Descendants())
            {
                current.Add(d);
            }
        }
        else
        {
            current.Add(start);
        }

        foreach (NameTest? step in Steps)
        {
            if (step is null)
            {
                continue;
            }

            var next = new List<XElement>();
            foreach (XElement e in current)
            {
                foreach (XElement child in e.Elements())
                {
                    if (step.Value.Matches(child.Name))
                    {
                        next.Add(child);
                    }
                }
            }

            current = next;
        }

        return current;
    }
}

/// <summary>An identity constraint: <c>xs:unique</c>, <c>xs:key</c> or <c>xs:keyref</c> (XSD 1.1 Part 1 §3.11).</summary>
internal sealed class IdentityConstraint
{
    public IdentityConstraint(string name, string targetNamespace, IdentityKind kind)
    {
        Name = name;
        TargetNamespace = targetNamespace;
        Kind = kind;
    }

    public string Name { get; }

    public string TargetNamespace { get; }

    public IdentityKind Kind { get; }

    /// <summary>The alternatives of the selector.</summary>
    public List<IdentityPath> Selector { get; } = new();

    /// <summary>For each field, its alternatives.</summary>
    public List<List<IdentityPath>> Fields { get; } = new();

    /// <summary>For a keyref, the key or unique constraint it refers to.</summary>
    public IdentityConstraint? Refer { get; set; }

    /// <summary>True when the constraint could not be modelled; instances are then undecided.</summary>
    public bool IsSupported { get; set; } = true;
}

/// <summary>The restricted XPath of selectors and fields (XSD 1.1 Part 1 §3.13.1 "XPath Subset").</summary>
internal static class IdentityXPath
{
    /// <summary>
    /// Parses <paramref name="xpath"/> into alternatives, or returns null and a message. <paramref name="resolve"/> maps a
    /// prefix to a namespace (null if unbound); unprefixed names are in <paramref name="defaultNamespace"/>.
    /// </summary>
    public static List<IdentityPath>? Parse(string xpath, bool isField, Func<string, string?> resolve, string defaultNamespace, out string? error)
    {
        error = null;
        var paths = new List<IdentityPath>();
        foreach (string alternative in xpath.Split('|'))
        {
            string s = System.Text.RegularExpressions.Regex.Replace(alternative.Trim(), @"\s*(//|/|@|::)\s*", "$1");
            bool descendant = false;
            if (s.StartsWith(".//", StringComparison.Ordinal))
            {
                descendant = true;
                s = s.Substring(3).TrimStart();
            }

            if (s.Length == 0)
            {
                error = "an empty path in '" + xpath + "'";
                return null;
            }

            string[] parts = s.Split('/');
            var steps = new List<NameTest?>();
            NameTest? attribute = null;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                bool last = i == parts.Length - 1;
                if (part.Length == 0 || ContainsWhitespace(part))
                {
                    error = "'" + xpath + "' is not in the XPath subset";
                    return null;
                }

                if (part.StartsWith("child::", StringComparison.Ordinal))
                {
                    part = part.Substring(7);
                }
                else if (part.StartsWith("attribute::", StringComparison.Ordinal))
                {
                    part = "@" + part.Substring(11);
                }

                if (part.Length == 0 || part == "@")
                {
                    error = "'" + xpath + "' has a step without a name";
                    return null;
                }

                if (part == ".")
                {
                    steps.Add(null);
                    continue;
                }

                if (part[0] == '@')
                {
                    if (!isField || !last)
                    {
                        error = "'" + xpath + "' uses an attribute step where none is allowed";
                        return null;
                    }

                    NameTest? test = ParseName(part.Substring(1), resolve, defaultNamespace: string.Empty, out error);
                    if (test is null)
                    {
                        return null;
                    }

                    attribute = test;
                    continue;
                }

                NameTest? element = ParseName(part, resolve, defaultNamespace, out error);
                if (element is null)
                {
                    return null;
                }

                steps.Add(element);
            }

            paths.Add(new IdentityPath(descendant, steps, attribute));
        }

        return paths;
    }

    private static bool ContainsWhitespace(string s)
    {
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    private static NameTest? ParseName(string text, Func<string, string?> resolve, string defaultNamespace, out string? error)
    {
        error = null;
        if (text == "*")
        {
            return new NameTest(null, null);
        }

        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            if (!IsNCName(text))
            {
                error = "'" + text + "' is not a name";
                return null;
            }

            return new NameTest(defaultNamespace, text);
        }

        string prefix = text.Substring(0, colon);
        string local = text.Substring(colon + 1);
        if (!IsNCName(prefix) || (local != "*" && !IsNCName(local)))
        {
            error = "'" + text + "' is not a name";
            return null;
        }

        string? ns = resolve(prefix);
        if (ns is null)
        {
            error = "the prefix of '" + text + "' is not bound";
            return null;
        }

        return new NameTest(ns, local == "*" ? null : local);
    }

    private static bool IsNCName(string s)
    {
        try
        {
            return s.Length > 0 && s.IndexOf(':') < 0 && System.Xml.XmlConvert.VerifyNCName(s) == s;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }
}
