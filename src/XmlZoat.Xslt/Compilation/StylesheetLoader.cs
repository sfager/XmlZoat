using System;
using System.Collections.Generic;
using System.IO;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Xslt.Compilation;

/// <summary>
/// Reads a stylesheet module into <see cref="XslElement"/> nodes (XSLT 2.0 §3): strips whitespace-only text, drops
/// comments and processing instructions, evaluates <c>use-when</c>, and makes a simplified stylesheet into a full one (§3.7).
/// </summary>
internal sealed class StylesheetLoader
{
    private readonly IResourceResolver _resolver;
    private readonly Func<XslElement, string, bool> _useWhen;

    public StylesheetLoader(IResourceResolver resolver, Func<XslElement, string, bool> useWhen)
    {
        _resolver = resolver;
        _useWhen = useWhen;
    }

    /// <summary>Loads the module at an absolute URI, or raises XTSE0165 if it cannot be read.</summary>
    public StylesheetModule LoadUri(string absoluteUri, string? fragment = null)
    {
        using Stream? stream = _resolver.Open(new ResourceRequest(absoluteUri, "application/xml, text/xml, application/xslt+xml"));
        if (stream is null)
        {
            throw XsltErrors.Error("XTSE0165", "The stylesheet module '" + absoluteUri + "' could not be retrieved.");
        }

        return Load(XmlReaderParser.Load(stream, absoluteUri), absoluteUri, fragment);
    }

    /// <summary>Loads a module from its text.</summary>
    public StylesheetModule LoadText(string xml, string? baseUri) => Load(XmlReaderParser.Load(xml, baseUri), baseUri);

    private StylesheetModule Load(TinyTree tree, string? baseUri, string? fragment = null)
    {
        NodeItem documentNode = NodeItem.Root(tree);
        NodeItem? rootElement = null;
        if (fragment is not null)
        {
            // An embedded stylesheet module is the element the fragment identifier names (XSLT 2.0 §3.11.1).
            rootElement = FindById(documentNode, fragment)
                ?? throw XsltErrors.Error("XTSE0165", "The document '" + baseUri + "' has no element with the ID '" + fragment + "'.");
        }
        else
        {
            foreach (NodeItem child in NodeAxes.Select(documentNode, Axis.Child))
            {
                if (child.NodeKind == NodeKind.Element)
                {
                    rootElement = child;
                }
            }
        }

        if (rootElement is null)
        {
            throw XsltErrors.Error("XTSE0010", "The stylesheet module has no document element.");
        }

        XslElement? root = ReadElement(rootElement, null, baseUri, preserveSpace: false);
        if (root is null)
        {
            throw XsltErrors.Error("XTSE0010", "The document element of a stylesheet module is excluded by use-when.");
        }

        if (!root.IsXsl)
        {
            return new StylesheetModule(MakeSimplified(root), baseUri);
        }

        if (root.LocalName is not ("stylesheet" or "transform"))
        {
            throw XsltErrors.Error("XTSE0010", "The document element is xsl:" + root.LocalName + ", not xsl:stylesheet or xsl:transform.");
        }

        if (root.Attr("version") is null)
        {
            throw XsltErrors.Error("XTSE0010", "The xsl:" + root.LocalName + " element has no version attribute.");
        }

        return new StylesheetModule(root, baseUri);
    }

    /// <summary>The first element whose <c>xml:id</c>, or whose <c>id</c> attribute (which a DTD declares of type ID in the documents that embed stylesheets), is <paramref name="id"/>.</summary>
    private static NodeItem? FindById(NodeItem document, string id)
    {
        foreach (NodeItem element in NodeAxes.Select(document, Axis.DescendantOrSelf))
        {
            if (element.NodeKind != NodeKind.Element)
            {
                continue;
            }

            foreach (NodeItem attribute in NodeAxes.Select(element, Axis.Attribute))
            {
                bool isId = (attribute.NamespaceUri.Length == 0 && attribute.LocalName == "id")
                    || (attribute.NamespaceUri == XslNamespaces.Xml && attribute.LocalName == "id");
                if (isId && attribute.GetStringValue().Trim() == id)
                {
                    return element;
                }
            }
        }

        return null;
    }

    /// <summary>A literal result element as the document element is a simplified stylesheet: <c>xsl:version</c> is required, and the element becomes the body of a template matching <c>/</c> (§3.7).</summary>
    private static XslElement MakeSimplified(XslElement literal)
    {
        string? version = literal.AttrInXsl("version");
        if (version is null)
        {
            throw XsltErrors.Error("XTSE0150", "The document element is a literal result element without an xsl:version attribute, so it is not a stylesheet.");
        }

        var stylesheet = new XslElement(XslNamespaces.Xsl, "xsl", "stylesheet", literal.Namespaces, literal.BaseUri);
        stylesheet.AddAttribute(new XslAttribute(string.Empty, "version", version));
        var template = new XslElement(XslNamespaces.Xsl, "xsl", "template", literal.Namespaces, literal.BaseUri);
        template.AddAttribute(new XslAttribute(string.Empty, "match", "/"));
        template.AddChild(literal);
        stylesheet.AddChild(template);
        return stylesheet;
    }

    private XslElement? ReadElement(NodeItem node, XslElement? parent, string? baseUri, bool preserveSpace)
    {
        string elementBase = baseUri ?? string.Empty;
        var scope = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (NodeItem ns in NodeAxes.InScopeNamespaces(node.Tree, node.Index))
        {
            string prefix = ns.LocalName;
            if (prefix != "xml")
            {
                scope[prefix] = ns.GetStringValue();
            }
        }

        var element = new XslElement(node.NamespaceUri, node.Prefix, node.LocalName, scope, baseUri);
        string? useWhen = null;
        foreach (NodeItem attribute in NodeAxes.Select(node, Axis.Attribute))
        {
            string uri = attribute.NamespaceUri;
            string local = attribute.LocalName;
            string value = attribute.GetStringValue();
            if (uri == XslNamespaces.Xml && local == "space")
            {
                preserveSpace = value == "preserve";
            }
            else if (uri == XslNamespaces.Xml && local == "base")
            {
                element = Rebase(element, value, baseUri);
            }

            element.AddAttribute(new XslAttribute(uri, local, value, attribute.Prefix));
            if (local == "use-when" && (element.IsXsl ? uri.Length == 0 : uri == XslNamespaces.Xsl))
            {
                useWhen = value;
            }
        }

        element.Parent = parent;
        if (useWhen is not null && !_useWhen(element, useWhen))
        {
            return null;
        }

        bool inText = element.IsXslNamed("text");

        // Whitespace kept by xml:space="preserve" is still dropped where the element cannot hold text, and before the
        // xsl:param, xsl:sort and xsl:with-param elements that must come first (XSLT 2.0 §4.3, §6.1, §9.2).
        bool holdsText = !(element.IsXsl && NoTextContent.Contains(element.LocalName));
        XslText? pendingWhitespace = null;
        var pendingText = new System.Text.StringBuilder();

        // Comments and processing instructions are removed before whitespace is stripped, so the text around one is a single text node (XSLT 2.0 §4.2).
        void FlushText()
        {
            if (pendingText.Length == 0)
            {
                return;
            }

            string text = pendingText.ToString();
            pendingText.Clear();
            if (!IsWhitespace(text) || inText)
            {
                if (pendingWhitespace is not null)
                {
                    element.AddChild(pendingWhitespace);
                    pendingWhitespace = null;
                }

                element.AddChild(new XslText(text));
            }
            else if (preserveSpace && holdsText)
            {
                if (pendingWhitespace is not null)
                {
                    element.AddChild(pendingWhitespace);
                }

                pendingWhitespace = new XslText(text);
            }
        }

        foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
        {
            switch (child.NodeKind)
            {
                case NodeKind.Element:
                    FlushText();
                    XslElement? read = ReadElement(child, element, element.BaseUri, preserveSpace);
                    if (read is not null)
                    {
                        if (pendingWhitespace is not null && !(read.IsXsl && read.LocalName is "param" or "sort" or "with-param"))
                        {
                            element.AddChild(pendingWhitespace);
                        }

                        pendingWhitespace = null;
                        element.AddChild(read);
                    }

                    break;
                case NodeKind.Text:
                    pendingText.Append(child.GetStringValue());
                    break;
            }
        }

        FlushText();

        if (pendingWhitespace is not null)
        {
            element.AddChild(pendingWhitespace);
        }

        return element;
    }

    private static readonly HashSet<string> NoTextContent = new(StringComparer.Ordinal)
    {
        "stylesheet", "transform", "apply-templates", "call-template", "choose", "analyze-string", "attribute-set", "character-map",
        "apply-imports", "next-match", "perform-sort", "decimal-format", "import", "include", "import-schema", "key", "namespace-alias",
        "output", "output-character", "preserve-space", "strip-space",
    };

    private static XslElement Rebase(XslElement element, string xmlBase, string? current)
    {
        string resolved = current is not null && XmlZoat.Expressions.Functions.UriResolver.IsAbsolute(current)
            ? XmlZoat.Expressions.Functions.UriResolver.Resolve(xmlBase, current)
            : xmlBase;
        var rebased = new XslElement(element.NamespaceUri, element.Prefix, element.LocalName, element.Namespaces, resolved);
        foreach (XslAttribute a in element.Attributes)
        {
            rebased.AddAttribute(a);
        }

        return rebased;
    }

    private static bool IsWhitespace(string text)
    {
        foreach (char c in text)
        {
            if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
            {
                return false;
            }
        }

        return true;
    }
}
