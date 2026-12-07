using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.Core.Events;
using XmlZoat.Core.Names;
using XmlZoat.Core.Platform;

namespace XmlZoat.Serialization;

/// <summary>
/// Serializes events as XML (Serialization 1.0 §6, <c>method="xml"</c>), applying namespace fixup so the
/// output always declares every prefix it uses (§6.1 "namespace fixup"; XSLT 2.0 §5.7.3).
/// </summary>
internal sealed class XmlEmitter : IXdmEventSink
{
    private readonly TextWriter _writer;
    private readonly SerializationOptions _options;

    // In-scope bindings, innermost last; _scopeMarks[i] is where element i's declarations began.
    private readonly List<KeyValuePair<string, string>> _bindings = new() { new("xml", NamespaceUris.Xml) };
    private readonly List<int> _scopeMarks = new();
    private readonly List<string> _openNames = new();

    private bool _pending;
    private string _pendingPrefix = string.Empty;
    private string _pendingUri = string.Empty;
    private string _pendingLocal = string.Empty;
    private readonly List<KeyValuePair<string, string>> _pendingDeclarations = new();
    private readonly List<PendingAttribute> _pendingAttributes = new();
    private int _generatedPrefixes;

    public XmlEmitter(TextWriter writer, SerializationOptions options)
    {
        _writer = writer;
        _options = options;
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
        if (!_options.OmitXmlDeclaration)
        {
            _writer.Write("<?xml version=\"" + _options.Version + "\" encoding=\"" + _options.EncodingName + "\"?>");
        }
    }

    /// <inheritdoc />
    public void EndDocument() => FlushStartTag(empty: false);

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
        }
        else
        {
            _writer.Write("</" + _openNames[_openNames.Count - 1] + ">");
        }

        _openNames.RemoveAt(_openNames.Count - 1);
        int mark = _scopeMarks[_scopeMarks.Count - 1];
        _scopeMarks.RemoveAt(_scopeMarks.Count - 1);
        _bindings.RemoveRange(mark, _bindings.Count - mark);
    }

    /// <inheritdoc />
    public void Text(ReadOnlySpan<char> text)
    {
        FlushStartTag(empty: false);
        XmlEscaper.WriteText(_writer, text);
    }

    /// <inheritdoc />
    public void Comment(string text)
    {
        FlushStartTag(empty: false);
        _writer.Write("<!--" + text + "-->");
    }

    /// <inheritdoc />
    public void ProcessingInstruction(string target, string data)
    {
        FlushStartTag(empty: false);
        _writer.Write(data.Length == 0 ? "<?" + target + "?>" : "<?" + target + " " + data + "?>");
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

    private void FlushStartTag(bool empty)
    {
        if (!_pending)
        {
            return;
        }

        _pending = false;
        _scopeMarks.Add(_bindings.Count);
        foreach (KeyValuePair<string, string> d in _pendingDeclarations)
        {
            _bindings.Add(d);
        }

        // Namespace fixup: the element's own prefix must be bound to its namespace.
        if (Lookup(_pendingPrefix) != _pendingUri)
        {
            Declare(_pendingPrefix, _pendingUri);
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
            else if (prefix.Length == 0 || Lookup(prefix) != a.Uri)
            {
                prefix = PrefixFor(a.Uri);
            }

            names[i] = prefix.Length == 0 ? a.Local : prefix + ":" + a.Local;
        }

        string qname = _pendingPrefix.Length == 0 ? _pendingLocal : _pendingPrefix + ":" + _pendingLocal;
        _writer.Write("<" + qname);
        for (int i = _scopeMarks[_scopeMarks.Count - 1]; i < _bindings.Count; i++)
        {
            KeyValuePair<string, string> d = _bindings[i];
            _writer.Write(d.Key.Length == 0 ? " xmlns=\"" : " xmlns:" + d.Key + "=\"");
            XmlEscaper.WriteAttribute(_writer, d.Value.AsSpan());
            _writer.Write('"');
        }

        for (int i = 0; i < names.Length; i++)
        {
            _writer.Write(" " + names[i] + "=\"");
            XmlEscaper.WriteAttribute(_writer, _pendingAttributes[i].Value.AsSpan());
            _writer.Write('"');
        }

        _writer.Write(empty ? "/>" : ">");
        _openNames.Add(qname);
    }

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
            prefix = "ns" + (++_generatedPrefixes).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        while (Lookup(prefix) is not null);

        Declare(prefix, uri);
        return prefix;
    }

    private void Declare(string prefix, string uri) => _bindings.Add(new KeyValuePair<string, string>(prefix, uri));
}

/// <summary>Serializes the string value of the text events only (Serialization 1.0 §7, <c>method="text"</c>).</summary>
internal sealed class TextEmitter : IXdmEventSink
{
    private readonly TextWriter _writer;

    public TextEmitter(TextWriter writer) => _writer = writer;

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

    public void Text(ReadOnlySpan<char> text)
    {
_writer.Write(text);
    }

    public void Comment(string text)
    {
    }

    public void ProcessingInstruction(string target, string data)
    {
    }
}

/// <summary>Escaping for XML output (Serialization 1.0 §6).</summary>
internal static class XmlEscaper
{
    /// <summary>Escapes <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> in text content, and carriage return so it survives parsing.</summary>
    public static void WriteText(TextWriter w, ReadOnlySpan<char> text)
    {
        int run = 0;
        for (int i = 0; i < text.Length; i++)
        {
            string? replacement = text[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\r' => "&#xD;",
                _ => null,
            };
            if (replacement is not null)
            {
                Flush(w, text, i - run, run);
                w.Write(replacement);
                run = 0;
            }
            else
            {
                run++;
            }
        }

        Flush(w, text, text.Length - run, run);
    }

    /// <summary>Escapes an attribute value: as text, plus the quote and the whitespace characters that attribute-value normalisation would change.</summary>
    public static void WriteAttribute(TextWriter w, ReadOnlySpan<char> text)
    {
        int run = 0;
        for (int i = 0; i < text.Length; i++)
        {
            string? replacement = text[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\t' => "&#x9;",
                '\n' => "&#xA;",
                '\r' => "&#xD;",
                _ => null,
            };
            if (replacement is not null)
            {
                Flush(w, text, i - run, run);
                w.Write(replacement);
                run = 0;
            }
            else
            {
                run++;
            }
        }

        Flush(w, text, text.Length - run, run);
    }

    private static void Flush(TextWriter w, ReadOnlySpan<char> text, int start, int length)
    {
        if (length > 0)
        {
w.Write(text.Slice(start, length));
        }
    }
}
