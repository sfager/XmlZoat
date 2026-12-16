using System;
using System.Collections.Generic;

namespace XmlZoat.Xslt.Compilation;

/// <summary>The XSLT namespace.</summary>
internal static class XslNamespaces
{
    public const string Xsl = "http://www.w3.org/1999/XSL/Transform";

    public const string Xml = "http://www.w3.org/XML/1998/namespace";
}

/// <summary>A node of a stylesheet module after loading: an element or a text node.</summary>
internal abstract class XslNode
{
    public XslElement? Parent { get; internal set; }
}

/// <summary>A text node of a stylesheet. Whitespace-only text has already been stripped where the stylesheet strips it.</summary>
internal sealed class XslText : XslNode
{
    public XslText(string text) => Text = text;

    public string Text { get; }
}

/// <summary>An attribute of a stylesheet element.</summary>
internal sealed class XslAttribute
{
    public XslAttribute(string namespaceUri, string localName, string value, string prefix = "")
    {
        Prefix = prefix;
        NamespaceUri = namespaceUri;
        LocalName = localName;
        Value = value;
    }

    public string Prefix { get; }

    public string NamespaceUri { get; }

    public string LocalName { get; }

    public string Value { get; }
}

/// <summary>An element of a stylesheet module, with the namespaces in scope on it (the compiler resolves QNames and XPath prefixes against them).</summary>
internal sealed class XslElement : XslNode
{
    private readonly List<XslNode> _children = new();
    private readonly List<XslAttribute> _attributes = new();

    public XslElement(string namespaceUri, string prefix, string localName, IReadOnlyDictionary<string, string> namespaces, string? baseUri)
    {
        NamespaceUri = namespaceUri;
        Prefix = prefix;
        LocalName = localName;
        Namespaces = namespaces;
        BaseUri = baseUri;
    }

    public string NamespaceUri { get; }

    public string Prefix { get; }

    public string LocalName { get; }

    /// <summary>The in-scope namespaces, prefix to URI; the default namespace has the empty prefix.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; }

    public string? BaseUri { get; }

    public IReadOnlyList<XslNode> Children => _children;

    public IReadOnlyList<XslAttribute> Attributes => _attributes;

    /// <summary>The import precedence of a top-level declaration; higher wins.</summary>
    public int Precedence { get; internal set; }

    /// <summary>Import precedences above this and below <see cref="Precedence"/> belong to the modules this declaration's module imports (XSLT 2.0 §3.6.2).</summary>
    public int ImportFloor { get; internal set; }

    public bool IsXsl => NamespaceUri == XslNamespaces.Xsl;

    public bool IsXslNamed(string local) => NamespaceUri == XslNamespaces.Xsl && LocalName == local;

    public void AddChild(XslNode child)
    {
        child.Parent = this;
        _children.Add(child);
    }

    internal void AddAttribute(XslAttribute attribute) => _attributes.Add(attribute);

    /// <summary>The value of the attribute with no namespace, or null.</summary>
    public string? Attr(string local)
    {
        foreach (XslAttribute a in _attributes)
        {
            if (a.NamespaceUri.Length == 0 && a.LocalName == local)
            {
                return a.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// The version this element is processed as (XSLT 2.0 §3.5): the nearest <c>version</c> attribute, or <c>xsl:version</c> on a
    /// literal result element, going outwards. The <c>version</c> of <c>xsl:output</c> and <c>xsl:result-document</c> is the
    /// output version, not this one. Null where there is none or it is not a number.
    /// </summary>
    public double? EffectiveVersion()
    {
        for (XslElement? e = this; e is not null; e = e.Parent)
        {
            string? v = e.IsXsl
                ? (e.LocalName is "output" or "result-document" ? null : e.Attr("version"))
                : e.AttrInXsl("version");
            if (v is not null)
            {
                return AttributeRules.IsDecimal(v) && double.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) ? number : null;
            }
        }

        return null;
    }

    /// <summary>The value of an attribute that this element's own instruction does not use but an ancestor may set (for example <c>xpath-default-namespace</c>): the nearest one in scope.</summary>
    public string? Inherited(string local, string? xslPrefixedFallback = null)
    {
        for (XslElement? e = this; e is not null; e = e.Parent)
        {
            string? v = e.IsXsl ? e.Attr(local) : e.AttrInXsl(local);
            if (v is not null)
            {
                return v;
            }
        }

        return xslPrefixedFallback;
    }

    /// <summary>The value of an <c>xsl:</c>-prefixed attribute of a literal result element (<c>xsl:version</c>, <c>xsl:use-when</c>, ...).</summary>
    public string? AttrInXsl(string local)
    {
        foreach (XslAttribute a in _attributes)
        {
            if (a.NamespaceUri == XslNamespaces.Xsl && a.LocalName == local)
            {
                return a.Value;
            }
        }

        return null;
    }

    /// <summary>Text of the element's children, for elements whose content is only text (for example <c>xsl:text</c>).</summary>
    public string TextContent
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            foreach (XslNode child in _children)
            {
                if (child is XslText t)
                {
                    sb.Append(t.Text);
                }
            }

            return sb.ToString();
        }
    }

    public override string ToString() => (Prefix.Length == 0 ? string.Empty : Prefix + ":") + LocalName;
}

/// <summary>A loaded stylesheet module: its root element (an <c>xsl:stylesheet</c>, possibly made from a simplified stylesheet).</summary>
internal sealed class StylesheetModule
{
    public StylesheetModule(XslElement root, string? baseUri)
    {
        Root = root;
        BaseUri = baseUri;
    }

    public XslElement Root { get; }

    public string? BaseUri { get; }
}
