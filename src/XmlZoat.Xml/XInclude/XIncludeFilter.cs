using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Xml.XInclude;

/// <summary>A resource error (XInclude 1.0 §4.1): the resource cannot be used. A fallback recovers it; without one it becomes fatal.</summary>
internal sealed class XIncludeResourceException : Exception
{
    public XIncludeResourceException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// The event stage that expands <c>xi:include</c> elements (XInclude 1.0 §3). Events pass through unchanged except that an
/// <c>xi:include</c> element is captured whole and replaced by the resource it names or by its fallback. Included content is
/// replayed through a nested filter, so inclusions nest. Recursion is bounded by <see cref="XIncludeOptions.MaxInclusionDepth"/>.
/// </summary>
internal sealed class XIncludeFilter : IXdmEventSink, IXdmDtdSink
{
    private const string XIncludeUri = "http://www.w3.org/2001/XInclude";

    private static readonly int IncludeName = NamePool.Shared.Allocate(XIncludeUri, "include");
    private static readonly int FallbackName = NamePool.Shared.Allocate(XIncludeUri, "fallback");
    private static readonly int XmlBaseName = NamePool.Shared.Allocate(NamespaceUris.Xml, "base");
    private static readonly int XmlLangName = NamePool.Shared.Allocate(NamespaceUris.Xml, "lang");

    private readonly XIncludeContext _context;
    private readonly IXdmEventSink _out;
    private readonly int _depth;
    private readonly TinyTree? _sourceTree;
    private readonly List<string?> _bases = new();
    private readonly List<string> _langs = new();
    private string? _rootBase;
    private readonly string _rootLang;

    // Fixup of the top-level element this filter is replaying (XInclude 1.0 §4.5.5 and §4.5.6).
    private string? _fixupBase;
    private string? _fixupLang;
    private string? _fixupNodeBase;
    private string _fixupNodeLang = string.Empty;
    private bool _fixupPending;

    private TreeBuilder? _capture;
    private int _captureDepth;

    public XIncludeFilter(XIncludeContext context, IXdmEventSink output, string? baseUri, int depth, TinyTree? sourceTree, string rootLang = "")
    {
        _rootLang = rootLang;
        _sourceTree = sourceTree;
        _context = context;
        _out = output;
        _rootBase = baseUri;
        _depth = depth;
        if (depth > context.Options.MaxInclusionDepth)
        {
            throw Fatal("Inclusions are nested more than " + context.Options.MaxInclusionDepth + " deep.", baseUri);
        }
    }

    private string? CurrentBase => _bases.Count == 0 ? _rootBase : _bases[_bases.Count - 1];

    private string CurrentLang => _langs.Count == 0 ? _rootLang : _langs[_langs.Count - 1];

    /// <summary>
    /// Asks for the next top-level element to get an <c>xml:base</c> (relative to <paramref name="includerBase"/>) and an
    /// <c>xml:lang</c> when they differ from the including element's, and for its own attributes of those names to be replaced.
    /// </summary>
    private void FixupNextElement(string? includerBase, string includerLang, string? nodeBase, string nodeLang)
    {
        _fixupNodeBase = nodeBase;
        _fixupNodeLang = nodeLang;
        _fixupBase = _context.Options.FixupBaseUri && nodeBase is not null && !string.Equals(nodeBase, includerBase, StringComparison.Ordinal)
            ? Relativize(includerBase, nodeBase)
            : null;
        _fixupLang = _context.Options.FixupLanguage && !string.Equals(nodeLang, includerLang, StringComparison.OrdinalIgnoreCase) ? nodeLang : null;
    }

    private void FlushFixup()
    {
        if (!_fixupPending)
        {
            return;
        }

        _fixupPending = false;
        if (_fixupBase is not null)
        {
            _out.Attribute(XmlBaseName, "xml", _fixupBase, TypeCodes.UntypedAtomic);
        }

        if (_fixupLang is not null)
        {
            _out.Attribute(XmlLangName, "xml", _fixupLang, TypeCodes.UntypedAtomic);
        }
    }

    public void StartDocument(string? baseUri)
    {
        _rootBase ??= baseUri;
        _out.StartDocument(baseUri);
    }

    public void EndDocument() => _out.EndDocument();

    /// <inheritdoc />
    public void UnparsedEntity(UnparsedEntityInfo entity)
    {
        if (_out is IXdmDtdSink sink)
        {
            sink.UnparsedEntity(entity);
        }
    }

    /// <inheritdoc />
    public void Notation(NotationInfo notation)
    {
        if (_out is IXdmDtdSink sink)
        {
            sink.Notation(notation);
        }
    }

    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        if (_capture is not null)
        {
            _captureDepth++;
            _capture.StartElement(nameCode, prefix, typeCode);
            return;
        }

        if (nameCode == IncludeName)
        {
            FlushFixup();
            _capture = new TreeBuilder();
            _capture.StartDocument(CurrentBase);
            _captureDepth = 1;
            _capture.StartElement(nameCode, prefix, typeCode);
            return;
        }

        if (nameCode == FallbackName)
        {
            throw Fatal("An xi:fallback element must be a child of an xi:include element (XInclude 1.0 §3.2).", CurrentBase);
        }

        FlushFixup();
        bool topLevel = _bases.Count == 0 && _fixupNodeBase is not null;
        _bases.Add(CurrentBase);
        _langs.Add(CurrentLang);
        _out.StartElement(nameCode, prefix, typeCode);
        if (topLevel)
        {
            // The included element's own base and language are those of its source document, whatever its attributes say.
            _bases[0] = _fixupNodeBase;
            _langs[0] = _fixupNodeLang;
            _fixupPending = true;
        }
    }

    public void Namespace(string prefix, string uri)
    {
        if (_capture is not null)
        {
            _capture.Namespace(prefix, uri);
        }
        else
        {
            _out.Namespace(prefix, uri);
        }
    }

    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
        if (_capture is not null)
        {
            _capture.Attribute(nameCode, prefix, value, typeCode);
            return;
        }

        if (_fixupPending && _bases.Count == 1)
        {
            // Replaced by the fixup. An xml:lang that already equals the including element's language is kept as written.
            if ((nameCode == XmlBaseName && _context.Options.FixupBaseUri) || (nameCode == XmlLangName && _fixupLang is not null))
            {
                return;
            }
        }

        if (nameCode == XmlLangName)
        {
            _langs[_langs.Count - 1] = value;
        }

        if (nameCode == XmlBaseName)
        {
            _bases[_bases.Count - 1] = ResolveBase(_bases.Count > 1 ? _bases[_bases.Count - 2] : _rootBase, value);
        }

        _out.Attribute(nameCode, prefix, value, typeCode);
    }

    public void EndElement()
    {
        if (_capture is not null)
        {
            _capture.EndElement();
            if (--_captureDepth == 0)
            {
                _capture.EndDocument();
                TinyTree captured = _capture.Build();
                _capture = null;
                Include(captured);
            }

            return;
        }

        FlushFixup();
        _bases.RemoveAt(_bases.Count - 1);
        _langs.RemoveAt(_langs.Count - 1);
        _out.EndElement();
    }

    public void Text(ReadOnlySpan<char> text)
    {
        if (_capture is not null)
        {
            _capture.Text(text);
        }
        else
        {
            FlushFixup();
            _out.Text(text);
        }
    }

    public void Comment(string text)
    {
        if (_capture is not null)
        {
            _capture.Comment(text);
        }
        else
        {
            FlushFixup();
            _out.Comment(text);
        }
    }

    public void ProcessingInstruction(string target, string data)
    {
        if (_capture is not null)
        {
            _capture.ProcessingInstruction(target, data);
        }
        else
        {
            FlushFixup();
            _out.ProcessingInstruction(target, data);
        }
    }

    /// <summary>Handles one captured <c>xi:include</c> element: node 0 is the document, node 1 the element (XInclude 1.0 §3.1).</summary>
    private void Include(TinyTree tree)
    {
        string? baseUri = CurrentBase;
        string? outerBase = baseUri;
        string outerLang = CurrentLang;
        string includerLang = outerLang;
        string? href = null;
        string parse = "xml";
        string? xpointer = null;
        string? encoding = null;
        string? accept = null;
        string? acceptLanguage = null;
        IndexRange atts = tree.Attributes(1);
        for (int a = atts.First; a < atts.End; a++)
        {
            int name = tree.AttName[a];
            string value = tree.AttValue[a];
            if (name == XmlBaseName)
            {
                baseUri = ResolveBase(baseUri, value);
                continue;
            }

            if (name == XmlLangName)
            {
                includerLang = value;
                continue;
            }

            if (NamePool.Shared.GetNamespaceUri(name).Length != 0)
            {
                continue;
            }

            switch (NamePool.Shared.GetLocalName(name))
            {
                case "href":
                    href = value;
                    break;
                case "parse":
                    parse = value;
                    break;
                case "xpointer":
                    xpointer = value;
                    break;
                case "encoding":
                    encoding = value;
                    break;
                case "accept":
                    accept = value;
                    break;
                case "accept-language":
                    acceptLanguage = value;
                    break;
            }
        }

        // Children: only one xi:fallback is allowed, and no xi:include or other XInclude element (§3.1, §3.2).
        int fallback = -1;
        int end = tree.SubtreeEnd(1);
        int childDepth = tree.Depth(1) + 1;
        for (int i = 2; i < end; i++)
        {
            if (tree.Depth(i) != childDepth || tree.Kind(i) != NodeKind.Element)
            {
                continue;
            }

            int name = tree.NameCode(i);
            if (name == FallbackName)
            {
                if (fallback >= 0)
                {
                    throw Fatal("An xi:include element has more than one xi:fallback child (XInclude 1.0 §3.1).", baseUri);
                }

                fallback = i;
            }
            else if (name == IncludeName || NamePool.Shared.GetNamespaceUri(name) == XIncludeUri)
            {
                throw Fatal("An xi:include element has a child from the XInclude namespace other than xi:fallback (XInclude 1.0 §3.1).", baseUri);
            }
        }

        if (parse != "xml" && parse != "text")
        {
            throw Fatal("The parse attribute is '" + parse + "'; it must be 'xml' or 'text' (XInclude 1.0 §3.1).", baseUri);
        }

        if (xpointer is not null && parse == "text")
        {
            throw Fatal("An xi:include with parse='text' cannot have an xpointer attribute (XInclude 1.0 §3.1).", baseUri);
        }

        if (string.IsNullOrEmpty(href) && (parse == "text" || xpointer is null))
        {
            throw Fatal("An xi:include needs an href attribute unless it has an xpointer and parse='xml' (XInclude 1.0 §3.1).", baseUri);
        }

        if (href is not null && href.IndexOf('#') >= 0)
        {
            throw Fatal("The href '" + href + "' has a fragment identifier (XInclude 1.0 §3.1).", baseUri);
        }

        if (href is not null && !HasValidEscapes(href))
        {
            throw Fatal("The href '" + href + "' is not a valid IRI: a '%' is not followed by two hexadecimal digits (XInclude 1.0 §4.1).", baseUri);
        }

        // Errata PEX11: header values may only contain the printable ASCII characters #x20 to #x7E.
        if (!IsPrintableAscii(accept) || !IsPrintableAscii(acceptLanguage))
        {
            throw Fatal("The accept and accept-language attributes may contain only the characters #x20 to #x7E (XInclude 1.0 errata PEX11).", baseUri);
        }

        try
        {
            // An empty href with an xpointer addresses the document being processed (XInclude 1.0 §3.1).
            bool sameDocument = string.IsNullOrEmpty(href);
            string absolute = sameDocument ? _sourceTree?.DocumentUri ?? baseUri ?? string.Empty : Resolve(baseUri, href!);
            if (parse == "text")
            {
                _out.Text(ReadText(absolute, encoding, accept, acceptLanguage).AsSpan());
            }
            else
            {
                IncludeXml(absolute, sameDocument ? _sourceTree : null, xpointer, accept, acceptLanguage, outerBase, outerLang);
            }
        }
        catch (XIncludeResourceException ex)
        {
            if (fallback < 0)
            {
                throw new XmlZoatDynamicException(XIncludeErrors.Resource, ex.Message, new SourceLocation(baseUri, 0, 0), ex);
            }

            ReplayFallback(tree, fallback, baseUri, includerLang);
        }
    }

    private void ReplayFallback(TinyTree tree, int fallback, string? includeBase, string includeLang)
    {
        string? fallbackBase = includeBase;
        string fallbackLang = includeLang;
        IndexRange atts = tree.Attributes(fallback);
        for (int a = atts.First; a < atts.End; a++)
        {
            if (tree.AttName[a] == XmlBaseName)
            {
                fallbackBase = ResolveBase(fallbackBase, tree.AttValue[a]);
            }
            else if (tree.AttName[a] == XmlLangName)
            {
                fallbackLang = tree.AttValue[a];
            }
        }

        var nested = new XIncludeFilter(_context, _out, fallbackBase, _depth + 1, _sourceTree, fallbackLang);
        int end = tree.SubtreeEnd(fallback);
        int childDepth = tree.Depth(fallback) + 1;
        for (int i = fallback + 1; i < end; i++)
        {
            if (tree.Depth(i) == childDepth)
            {
                TreeReplay.Replay(NodeItem.ForTreeNode(tree, i), nested, inheritNamespaces: true);
            }
        }
    }

    private void IncludeXml(string absolute, TinyTree? sameDocument, string? xpointer, string? accept, string? acceptLanguage, string? includerBase, string includerLang)
    {
        string key = XIncludeContext.KeyOf(absolute, xpointer);
        if (_context.Active.Contains(key))
        {
            throw Fatal("The inclusion of '" + key + "' is a loop (XInclude 1.0 §4.2.7).", absolute);
        }

        TinyTree included;
        if (sameDocument is not null)
        {
            included = sameDocument;
        }
        else
        {
            try
            {
                using Stream stream = Open(absolute, accept ?? "application/xml, text/xml", acceptLanguage);
                included = XmlReaderParser.Load(stream, absolute);
            }
            catch (XmlZoatDynamicException ex) when (ex.InnerException is XmlException)
            {
                throw new XIncludeResourceException("The resource '" + absolute + "' is not well-formed XML: " + ex.Message, ex);
            }
        }

        // An xpointer addresses the acquired infoset: the target document after its own inclusions are done (XInclude 1.0 §4.2.2).
        if (xpointer is not null && sameDocument is null)
        {
            string wholeKey = XIncludeContext.KeyOf(absolute, null);
            if (_context.Active.Contains(wholeKey))
            {
                throw Fatal("The inclusion of '" + absolute + "' is a loop (XInclude 1.0 §4.2.7).", absolute);
            }

            var acquired = new TreeBuilder();
            var acquiredGuard = new DocumentGuard(acquired, absolute, requireDocument: false);
            _context.Active.Add(wholeKey);
            try
            {
                TreeReplay.Replay(NodeItem.Root(included), new XIncludeFilter(_context, acquiredGuard, absolute, _depth + 1, included));
            }
            finally
            {
                _context.Active.RemoveAt(_context.Active.Count - 1);
            }

            included = acquired.Build();
        }

        var nodes = new List<NodeItem>();
        if (xpointer is null)
        {
            int end = included.SubtreeEnd(0);
            for (int i = 1; i < end; i++)
            {
                if (included.Depth(i) == 1)
                {
                    nodes.Add(NodeItem.ForTreeNode(included, i));
                }
            }
        }
        else
        {
            IReadOnlyList<NodeItem>? selected;
            try
            {
                selected = XPointer.Resolve(included, xpointer, _context.XPath);
            }
            catch (XPointerSyntaxException ex)
            {
                throw new XIncludeResourceException(ex.Message, ex);
            }

            if (selected is null)
            {
                throw new XIncludeResourceException("The xpointer '" + xpointer + "' identifies nothing in '" + absolute + "'.");
            }

            // A selected document node stands for its children; a node inside one already selected is included once, with it (XInclude 1.0 §4.2.2).
            int coveredEnd = -1;
            foreach (NodeItem node in selected)
            {
                if (node.IsAttribute || node.IsNamespace)
                {
                    throw new XIncludeResourceException("The xpointer '" + xpointer + "' selects an attribute or namespace node, which cannot be included (XInclude 1.0 §4.2.2).");
                }

                if (node.Index < coveredEnd)
                {
                    continue;
                }

                coveredEnd = included.SubtreeEnd(node.Index);
                if (node.NodeKind == NodeKind.Document)
                {
                    for (int i = 1; i < coveredEnd; i++)
                    {
                        if (included.Depth(i) == 1)
                        {
                            nodes.Add(NodeItem.ForTreeNode(included, i));
                        }
                    }
                }
                else
                {
                    nodes.Add(node);
                }
            }
        }

        // The unparsed entities and notations of the included document join those of the result (XInclude 1.0 §4.5.7, §4.5.8).
        if (included.Dtd is { } dtd && _out is IXdmDtdSink dtdSink)
        {
            foreach (UnparsedEntityInfo entity in dtd.UnparsedEntities.Values)
            {
                dtdSink.UnparsedEntity(entity);
            }

            foreach (NotationInfo notation in dtd.Notations.Values)
            {
                dtdSink.Notation(notation);
            }
        }

        _context.Active.Add(key);
        try
        {
            foreach (NodeItem node in nodes)
            {
                NodeItem? parent = node.Parent;
                var nested = new XIncludeFilter(_context, _out, parent is null ? absolute : BaseOf(parent) ?? absolute, _depth + 1, included, parent is null ? string.Empty : LangOf(parent));
                if (node.NodeKind == NodeKind.Element)
                {
                    nested.FixupNextElement(includerBase, includerLang, BaseOf(node), LangOf(node));
                }

                TreeReplay.Replay(node, nested, inheritNamespaces: true);
            }
        }
        finally
        {
            _context.Active.RemoveAt(_context.Active.Count - 1);
        }
    }

    private string ReadText(string absolute, string? encodingName, string? accept, string? acceptLanguage)
    {
        byte[] bytes;
        using (Stream stream = Open(absolute, accept ?? "text/plain, text/xml, application/xml", acceptLanguage))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        // XInclude 1.0 §4.3: use the encoding attribute; otherwise detect the encoding as XML 1.0 Appendix F does, defaulting to UTF-8.
        // A byte order mark is dropped when the encoding is detected or named "UTF-16" and kept when a specific encoding such as
        // UTF-16LE is named (errata PEX6).
        int skip = 0;
        Encoding encoding;
        try
        {
            if (encodingName is null)
            {
                encoding = DetectEncoding(bytes, out skip);
            }
            else
            {
                encoding = Encoding.GetEncoding(encodingName, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                if (string.Equals(encodingName, "UTF-16", StringComparison.OrdinalIgnoreCase))
                {
                    encoding = DetectEncoding(bytes, out skip, Encoding.GetEncoding("utf-16", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback));
                }
            }
        }
        catch (ArgumentException ex)
        {
            throw new XIncludeResourceException("The encoding '" + (encodingName ?? "detected from the first bytes") + "' is not supported.", ex);
        }

        string text;
        try
        {
            text = encoding.GetString(bytes, skip, bytes.Length - skip);
        }
        catch (DecoderFallbackException ex)
        {
            throw new XIncludeResourceException("The resource '" + absolute + "' is not valid in its encoding.", ex);
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (!XmlConvert.IsXmlChar(c))
            {
                throw Fatal("The text resource '" + absolute + "' contains a character that XML does not allow (XInclude 1.0 §4.3).", absolute);
            }
        }

        return text;
    }

    /// <summary>Detects the encoding from a byte order mark or the first bytes of an XML declaration (XML 1.0 Appendix F.1); UTF-8 if there is neither.</summary>
    private static Encoding DetectEncoding(byte[] b, out int skip, Encoding? fallback = null)
    {
        skip = 0;
        Encoding Strict(string name) => Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
        {
            skip = 3;
            return new UTF8Encoding(false, true);
        }

        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
        {
            skip = 2;
            return Strict("utf-16BE");
        }

        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
        {
            skip = 2;
            return Strict("utf-16");
        }

        if (b.Length >= 4 && b[0] == 0x00 && b[1] == 0x3C && b[2] == 0x00 && b[3] == 0x3F)
        {
            return Strict("utf-16BE");
        }

        if (b.Length >= 4 && b[0] == 0x3C && b[1] == 0x00 && b[2] == 0x3F && b[3] == 0x00)
        {
            return Strict("utf-16");
        }

        if (b.Length >= 4 && b[0] == 0x4C && b[1] == 0x6F && b[2] == 0xA7 && b[3] == 0x94)
        {
            return Strict("IBM037");
        }

        return fallback ?? new UTF8Encoding(false, true);
    }

    private static bool HasValidEscapes(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '%' && (i + 2 >= value.Length || !Uri.IsHexDigit(value[i + 1]) || !Uri.IsHexDigit(value[i + 2])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPrintableAscii(string? value)
    {
        if (value is null)
        {
            return true;
        }

        foreach (char c in value)
        {
            if (c < 0x20 || c > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    private Stream Open(string absolute, string accept, string? acceptLanguage)
    {
        IResourceResolver resolver = _context.Options.Resolver ?? DenyAllResourceResolver.Instance;
        try
        {
            return resolver.Open(new ResourceRequest(absolute, accept, acceptLanguage)) ?? throw new XIncludeResourceException("The resource '" + absolute + "' cannot be read.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new XIncludeResourceException("The resource '" + absolute + "' cannot be read: " + ex.Message, ex);
        }
    }

    private static string Resolve(string? baseUri, string href)
    {
        try
        {
            if (Uri.TryCreate(href, UriKind.Absolute, out Uri? absolute))
            {
                return absolute.AbsoluteUri;
            }

            if (baseUri is null || !Uri.TryCreate(baseUri, UriKind.Absolute, out Uri? parent))
            {
                throw new XIncludeResourceException("The href '" + href + "' is relative and there is no base URI to resolve it against.");
            }

            return new Uri(parent, href).AbsoluteUri;
        }
        catch (UriFormatException ex)
        {
            throw new XIncludeResourceException("The href '" + href + "' is not a valid URI.", ex);
        }
    }

    /// <summary>The base URI of a node in its source tree: the document URI refined by the <c>xml:base</c> of its ancestors and itself (XML Base §4.2).</summary>
    private static string? BaseOf(NodeItem node)
    {
        var chain = new List<NodeItem>();
        for (NodeItem? n = node; n is not null; n = n.Parent)
        {
            if (n.NodeKind == NodeKind.Element)
            {
                chain.Add(n);
            }
        }

        string? result = node.Tree.DocumentUri;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            string? value = AttributeValue(chain[i], XmlBaseName);
            if (value is not null)
            {
                result = ResolveBase(result, value);
            }
        }

        return result;
    }

    /// <summary>The language of a node: the nearest <c>xml:lang</c> of itself or an ancestor, or empty (XML 1.0 §2.12).</summary>
    private static string LangOf(NodeItem node)
    {
        for (NodeItem? n = node; n is not null; n = n.Parent)
        {
            if (n.NodeKind == NodeKind.Element && AttributeValue(n, XmlLangName) is { } value)
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static string? AttributeValue(NodeItem element, int nameCode)
    {
        IndexRange atts = element.Tree.Attributes(element.Index);
        for (int a = atts.First; a < atts.End; a++)
        {
            if (element.Tree.AttName[a] == nameCode)
            {
                return element.Tree.AttValue[a];
            }
        }

        return null;
    }

    /// <summary>The reference that resolves to <paramref name="target"/> against <paramref name="from"/>, or the target itself if they share no base.</summary>
    private static string Relativize(string? from, string target)
    {
        if (from is not null && Uri.TryCreate(from, UriKind.Absolute, out Uri? fromUri) && Uri.TryCreate(target, UriKind.Absolute, out Uri? targetUri))
        {
            return fromUri.MakeRelativeUri(targetUri).ToString();
        }

        return target;
    }

    private static string? ResolveBase(string? parent, string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? absolute))
        {
            return absolute.AbsoluteUri;
        }

        return parent is not null && Uri.TryCreate(parent, UriKind.Absolute, out Uri? p) && Uri.TryCreate(p, value, out Uri? combined)
            ? combined.AbsoluteUri
            : value;
    }

    private static XmlZoatDynamicException Fatal(string message, string? location) =>
        new(XIncludeErrors.Fatal, message, new SourceLocation(location, 0, 0));
}
