using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using XmlZoat.Core.Events;
using XmlZoat.Core.Names;

namespace XmlZoat.Serialization;

/// <summary>Which of the markup methods an emitter follows.</summary>
internal enum MarkupKind
{
    /// <summary><c>method="xml"</c> (Serialization 1.0 §6).</summary>
    Xml,

    /// <summary><c>method="xhtml"</c> (§6.1 and the XHTML rules of §7).</summary>
    Xhtml,

    /// <summary><c>method="html"</c> (§7).</summary>
    Html,
}

/// <summary>
/// Serializes events as XML, XHTML or HTML (Serialization 1.0 §6, §7). XML and XHTML apply namespace fixup, so the
/// output declares every prefix it uses (§6, XSLT 2.0 §5.7.3); HTML ignores namespaces. The emitter handles
/// <c>indent</c>, <c>doctype-*</c>, <c>standalone</c>, <c>cdata-section-elements</c> and <c>include-content-type</c>.
/// </summary>
internal sealed class MarkupEmitter : IXdmEventSink
{
    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "basefont", "br", "col", "frame", "hr", "img", "input", "isindex", "link", "meta", "param",
    };

    private static readonly HashSet<string> BooleanAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "checked", "compact", "declare", "defer", "disabled", "ismap", "multiple", "nohref", "noresize", "noshade", "nowrap", "readonly", "selected",
    };

    private static readonly HashSet<string> UriAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "action", "background", "cite", "classid", "codebase", "data", "href", "longdesc", "profile", "src", "usemap",
    };

    private readonly OutputWriter _out;
    private readonly SerializationOptions _options;
    private readonly MarkupKind _kind;
    private readonly HashSet<string> _cdataElements;

    // In-scope bindings, innermost last; _scopeMarks[i] is where element i's declarations began.
    private readonly List<KeyValuePair<string, string>> _bindings = new() { new("xml", NamespaceUris.Xml) };
    private readonly List<int> _scopeMarks = new();
    private readonly List<OpenElement> _open = new();

    private bool _pending;
    private string _pendingPrefix = string.Empty;
    private string _pendingUri = string.Empty;
    private string _pendingLocal = string.Empty;
    private readonly List<KeyValuePair<string, string>> _pendingDeclarations = new();
    private readonly List<PendingAttribute> _pendingAttributes = new();
    private int _generatedPrefixes;
    private int _topLevelNodes;
    private int _topLevelElements;
    private bool _topLevelText;

    public MarkupEmitter(TextWriter writer, SerializationOptions options, MarkupKind kind)
    {
        _out = new OutputWriter(writer, options);
        _options = options;
        _kind = kind;
        _cdataElements = new HashSet<string>(options.CdataSectionElements, StringComparer.Ordinal);
    }

    private struct OpenElement
    {
        public string QName;
        public bool HasText;
        public bool HasChild;
        public bool Cdata;
        public bool Raw;
        public bool Void;
    }

    private readonly struct PendingAttribute
    {
        public PendingAttribute(string prefix, string uri, string local, string value)
        {
            Prefix = prefix;
            Uri = uri;
            Local = local;
            Value = value;
        }

        public string Prefix { get; }

        public string Uri { get; }

        public string Local { get; }

        public string Value { get; }
    }

    /// <inheritdoc />
    public void StartDocument(string? baseUri)
    {
        if (_kind != MarkupKind.Html && !_options.OmitXmlDeclaration)
        {
            string text = "<?xml version=\"" + _options.Version + "\" encoding=\"" + _options.EncodingName + "\"";
            if (_options.Standalone is { } standalone)
            {
                text += " standalone=\"" + (standalone ? "yes" : "no") + "\"";
            }

            _out.WriteRaw(text + "?>");
            if (_options.Indent)
            {
                _out.WriteRaw('\n');
            }
        }
    }

    /// <inheritdoc />
    public void EndDocument()
    {
        FlushStartTag(empty: false);
        if (_kind == MarkupKind.Xml && (_options.Standalone is not null || _options.DoctypeSystem is not null) && (_topLevelElements != 1 || _topLevelText))
        {
            throw SerializationErrors.Create("SEPM0004", "With standalone or doctype-system the output must have exactly one element and no text at the top level.");
        }

        if (_kind == MarkupKind.Xml && _options.OmitXmlDeclaration && (_options.Standalone is not null || _options.DoctypeSystem is not null) && (_topLevelElements != 1 || _topLevelText))
        {
            throw SerializationErrors.Create("SEPM0009", "omit-xml-declaration with standalone or doctype-system needs a well-formed document.");
        }
    }

    /// <inheritdoc />
    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        FlushStartTag(empty: false);
        _pending = true;
        _pendingPrefix = prefix;
        _pendingUri = NamePool.Shared.GetNamespaceUri(nameCode);
        _pendingLocal = NamePool.Shared.GetLocalName(nameCode);
        _pendingDeclarations.Clear();
        _pendingAttributes.Clear();
    }

    /// <inheritdoc />
    public void Namespace(string prefix, string uri)
    {
        for (int i = 0; i < _pendingDeclarations.Count; i++)
        {
            if (_pendingDeclarations[i].Key == prefix)
            {
                _pendingDeclarations[i] = new KeyValuePair<string, string>(prefix, uri);
                return;
            }
        }

        _pendingDeclarations.Add(new KeyValuePair<string, string>(prefix, uri));
    }

    /// <inheritdoc />
    public void Attribute(int nameCode, string prefix, string value, int typeCode) =>
        _pendingAttributes.Add(new PendingAttribute(prefix, NamePool.Shared.GetNamespaceUri(nameCode), NamePool.Shared.GetLocalName(nameCode), value));

    /// <inheritdoc />
    public void EndElement()
    {
        if (_pending)
        {
            FlushStartTag(empty: true);
            return;
        }

        OpenElement element = _open[_open.Count - 1];
        _open.RemoveAt(_open.Count - 1);
        if (_options.Indent && element.HasChild && !element.HasText)
        {
            NewLine(_open.Count);
        }

        if (!element.Void)
        {
            _out.WriteRaw("</" + element.QName + ">");
        }

        int mark = _scopeMarks[_scopeMarks.Count - 1];
        _scopeMarks.RemoveAt(_scopeMarks.Count - 1);
        _bindings.RemoveRange(mark, _bindings.Count - mark);
    }

    /// <inheritdoc />
    public void Text(ReadOnlySpan<char> text)
    {
        FlushStartTag(empty: false);
        if (_open.Count == 0)
        {
            _topLevelText = true;
            _out.Write(text, _kind == MarkupKind.Html ? TextContext.HtmlText : TextContext.XmlText);
            return;
        }

        OpenElement top = _open[_open.Count - 1];
        top.HasText = true;
        _open[_open.Count - 1] = top;
        if (top.Cdata)
        {
            _out.WriteCData(text);
        }
        else
        {
            _out.Write(text, top.Raw ? TextContext.HtmlRaw : _kind == MarkupKind.Html ? TextContext.HtmlText : TextContext.XmlText);
        }
    }

    /// <inheritdoc />
    public void Comment(string text)
    {
        FlushStartTag(empty: false);
        BeforeNode();
        _out.WriteRaw("<!--");
        _out.WriteMarkup(text);
        _out.WriteRaw("-->");
    }

    /// <inheritdoc />
    public void ProcessingInstruction(string target, string data)
    {
        FlushStartTag(empty: false);
        BeforeNode();
        _out.WriteRaw("<?");
        _out.WriteMarkup(target);
        if (data.Length > 0)
        {
            _out.WriteRaw(' ');
            _out.WriteMarkup(data);
        }

        // HTML processing instructions end with '>' alone (§7.1).
        _out.WriteRaw(_kind == MarkupKind.Html ? ">" : "?>");
    }

    private void NewLine(int depth)
    {
        _out.WriteRaw('\n');
        for (int i = 0; i < depth; i++)
        {
            _out.WriteRaw("  ");
        }
    }

    /// <summary>Indents before a node, unless it follows text in a mixed-content parent, and records that the parent has a child.</summary>
    private void BeforeNode()
    {
        if (_open.Count == 0)
        {
            if (_options.Indent && _topLevelNodes > 0)
            {
                NewLine(0);
            }

            _topLevelNodes++;
            return;
        }

        OpenElement parent = _open[_open.Count - 1];
        if (_options.Indent && !parent.HasText)
        {
            NewLine(_open.Count);
        }

        parent.HasChild = true;
        _open[_open.Count - 1] = parent;
    }

    private string? Lookup(string prefix)
    {
        for (int i = _bindings.Count - 1; i >= 0; i--)
        {
            if (_bindings[i].Key == prefix)
            {
                return _bindings[i].Value;
            }
        }

        return prefix.Length == 0 ? string.Empty : null;
    }

    private bool IsHtmlElement(string uri, string local) =>
        _kind switch
        {
            MarkupKind.Html => uri.Length == 0 || uri == XhtmlNamespace,
            MarkupKind.Xhtml => uri == XhtmlNamespace,
            _ => false,
        };

    private void FlushStartTag(bool empty)
    {
        if (!_pending)
        {
            return;
        }

        _pending = false;
        bool atRoot = _open.Count == 0;
        if (atRoot)
        {
            _topLevelElements++;
        }

        bool fixup = _kind != MarkupKind.Html;
        _scopeMarks.Add(_bindings.Count);
        if (fixup)
        {
            foreach (KeyValuePair<string, string> d in _pendingDeclarations)
            {
                // A prefix hidden by a no-inherit copy cannot be written in XML 1.0, so it is left out.
                if (d.Key.Length > 0 && d.Value.Length == 0)
                {
                    continue;
                }

                // A declaration that repeats the binding already in scope adds nothing.
                if (Lookup(d.Key) == d.Value)
                {
                    continue;
                }

                _bindings.Add(d);
            }

            // Namespace fixup: the element's own prefix must be bound to its namespace.
            if (Lookup(_pendingPrefix) != _pendingUri)
            {
                _bindings.Add(new KeyValuePair<string, string>(_pendingPrefix, _pendingUri));
            }
        }

        var names = new string[_pendingAttributes.Count];
        for (int i = 0; i < names.Length; i++)
        {
            PendingAttribute a = _pendingAttributes[i];
            string prefix = a.Prefix;
            if (a.Uri.Length == 0)
            {
                prefix = string.Empty;
            }
            else if (fixup && (prefix.Length == 0 || Lookup(prefix) != a.Uri))
            {
                prefix = PrefixFor(a.Uri);
            }

            names[i] = prefix.Length == 0 ? a.Local : prefix + ":" + a.Local;
        }

        string qname = _pendingPrefix.Length == 0 ? _pendingLocal : _pendingPrefix + ":" + _pendingLocal;
        bool html = IsHtmlElement(_pendingUri, _pendingLocal);
        bool isVoid = html && VoidElements.Contains(_pendingLocal);
        bool head = html && string.Equals(_pendingLocal, "head", StringComparison.OrdinalIgnoreCase) && _options.IncludeContentType;
        bool raw = _kind == MarkupKind.Html && html && (string.Equals(_pendingLocal, "script", StringComparison.OrdinalIgnoreCase) || string.Equals(_pendingLocal, "style", StringComparison.OrdinalIgnoreCase));
        bool cdata = _kind != MarkupKind.Html && _cdataElements.Contains(SerializationOptions.ClarkOf(_pendingUri, _pendingLocal));

        if (atRoot)
        {
            WriteDoctype(qname);
        }

        BeforeNode();
        _out.WriteRaw("<");
        _out.WriteMarkup(qname);
        if (fixup)
        {
            for (int i = _scopeMarks[_scopeMarks.Count - 1]; i < _bindings.Count; i++)
            {
                KeyValuePair<string, string> d = _bindings[i];
                _out.WriteRaw(d.Key.Length == 0 ? " xmlns=\"" : " xmlns:" + d.Key + "=\"");
                _out.Write(d.Value.AsSpan(), TextContext.XmlAttribute);
                _out.WriteRaw('"');
            }
        }

        for (int i = 0; i < names.Length; i++)
        {
            WriteAttribute(names[i], _pendingAttributes[i].Local, _pendingAttributes[i].Value, html);
        }

        if (isVoid)
        {
            _out.WriteRaw(_kind == MarkupKind.Html ? ">" : " />");
        }
        else if (empty && !head && _kind != MarkupKind.Html && !(_kind == MarkupKind.Xhtml && html))
        {
            _out.WriteRaw("/>");
        }
        else
        {
            _out.WriteRaw(">");
        }

        if (head)
        {
            string media = _options.MediaType ?? "text/html";
            _open.Add(new OpenElement { QName = qname });
            BeforeNode();
            _out.WriteRaw("<meta http-equiv=\"Content-Type\" content=\"" + media + "; charset=" + _options.EncodingName + "\"" + (_kind == MarkupKind.Html ? ">" : " />"));
            if (empty)
            {
                _open.RemoveAt(_open.Count - 1);
                if (_options.Indent)
                {
                    NewLine(_open.Count);
                }

                _out.WriteRaw("</" + qname + ">");
                CloseScope();
            }

            return;
        }

        if (empty)
        {
            if (!isVoid && (_kind == MarkupKind.Html || _kind == MarkupKind.Xhtml && html))
            {
                _out.WriteRaw("</" + qname + ">");
            }

            CloseScope();
            return;
        }

        _open.Add(new OpenElement { QName = qname, Cdata = cdata, Raw = raw, Void = isVoid });
    }

    private void CloseScope()
    {
        int mark = _scopeMarks[_scopeMarks.Count - 1];
        _scopeMarks.RemoveAt(_scopeMarks.Count - 1);
        _bindings.RemoveRange(mark, _bindings.Count - mark);
    }

    private void WriteAttribute(string qname, string local, string value, bool htmlElement)
    {
        _out.WriteRaw(' ');
        if (_kind == MarkupKind.Html && htmlElement && BooleanAttributes.Contains(local) && string.Equals(value, local, StringComparison.OrdinalIgnoreCase))
        {
            _out.WriteMarkup(qname);
            return;
        }

        _out.WriteMarkup(qname);
        _out.WriteRaw("=\"");
        if (htmlElement && _options.EscapeUriAttributes && UriAttributes.Contains(local))
        {
            value = EscapeUri(value);
        }

        _out.Write(value.AsSpan(), _kind == MarkupKind.Html ? TextContext.HtmlAttribute : TextContext.XmlAttribute);
        _out.WriteRaw('"');
    }

    /// <summary>Percent-encodes the non-ASCII characters of a URI attribute as UTF-8 (§7.2, escape-uri-attributes).</summary>
    private static string EscapeUri(string value)
    {
        bool ascii = true;
        foreach (char c in value)
        {
            if (c > 0x7F)
            {
                ascii = false;
                break;
            }
        }

        if (ascii)
        {
            return value;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c <= 0x7F)
            {
                sb.Append(c);
                continue;
            }

            int length = char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]) ? 2 : 1;
            foreach (byte b in Encoding.UTF8.GetBytes(value.Substring(i, length)))
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }

            i += length - 1;
        }

        return sb.ToString();
    }

    private void WriteDoctype(string rootName)
    {
        string? pub = _options.DoctypePublic;
        string? sys = _options.DoctypeSystem;
        string name = _kind == MarkupKind.Html ? "html" : rootName;
        string? text = null;
        if (_kind == MarkupKind.Html)
        {
            if (pub is not null || sys is not null)
            {
                text = "<!DOCTYPE " + name + (pub is not null ? " PUBLIC " + Quote(pub) + (sys is not null ? " " + Quote(sys) : string.Empty) : " SYSTEM " + Quote(sys!)) + ">";
            }
        }
        else if (sys is not null)
        {
            text = "<!DOCTYPE " + name + (pub is not null ? " PUBLIC " + Quote(pub) + " " + Quote(sys) : " SYSTEM " + Quote(sys)) + ">";
        }

        if (text is not null)
        {
            if (_topLevelNodes > 0 || _options.Indent)
            {
                if (_topLevelNodes > 0 && _options.Indent)
                {
                    _out.WriteRaw('\n');
                }
            }

            _out.WriteRaw(text);
            if (_options.Indent)
            {
                _out.WriteRaw('\n');
            }

            // The doctype is on its own line, so the element does not add another.
            _topLevelNodes = 0;
        }
    }

    private static string Quote(string value) => value.IndexOf('"') >= 0 ? "'" + value + "'" : "\"" + value + "\"";

    /// <summary>A non-empty prefix bound to <paramref name="uri"/>, reusing one in scope or declaring a new one.</summary>
    private string PrefixFor(string uri)
    {
        for (int i = _bindings.Count - 1; i >= 0; i--)
        {
            if (_bindings[i].Value == uri && _bindings[i].Key.Length > 0 && Lookup(_bindings[i].Key) == uri)
            {
                return _bindings[i].Key;
            }
        }

        string prefix;
        do
        {
            prefix = "ns" + (++_generatedPrefixes).ToString(CultureInfo.InvariantCulture);
        }
        while (Lookup(prefix) is not null);

        _bindings.Add(new KeyValuePair<string, string>(prefix, uri));
        return prefix;
    }
}

/// <summary>Serializes the string value of the text events only (Serialization 1.0 §8, <c>method="text"</c>).</summary>
internal sealed class TextEmitter : IXdmEventSink
{
    private readonly OutputWriter _out;

    public TextEmitter(TextWriter writer, SerializationOptions options) => _out = new OutputWriter(writer, options);

    public void StartDocument(string? baseUri)
    {
    }

    public void EndDocument()
    {
    }

    public void StartElement(int nameCode, string prefix, int typeCode)
    {
    }

    public void Namespace(string prefix, string uri)
    {
    }

    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
    }

    public void EndElement()
    {
    }

    public void Text(ReadOnlySpan<char> text) => _out.Write(text, TextContext.PlainText);

    public void Comment(string text)
    {
    }

    public void ProcessingInstruction(string target, string data)
    {
    }
}
