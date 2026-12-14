using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using XmlZoat.Core.Platform;

namespace XmlZoat.Serialization;

/// <summary>Where a piece of text is written, which decides how it is escaped.</summary>
internal enum TextContext
{
    /// <summary>Character content of an element, escaped for XML (Serialization 1.0 §6).</summary>
    XmlText,

    /// <summary>An attribute value in double quotes, escaped for XML.</summary>
    XmlAttribute,

    /// <summary>Character content in HTML, escaped for HTML (§7.1).</summary>
    HtmlText,

    /// <summary>An attribute value in HTML.</summary>
    HtmlAttribute,

    /// <summary>The content of a script or style element in HTML: not escaped (§7.1).</summary>
    HtmlRaw,

    /// <summary>The text method: not escaped, and a character the encoding cannot hold is an error (§8).</summary>
    PlainText,

    /// <summary>A comment, processing instruction or name: nothing is escaped, and a character the encoding cannot hold is an error (SERE0008).</summary>
    Markup,
}

/// <summary>
/// The last stage of the serializer: Unicode normalization, character maps, escaping for the output method, and
/// the characters that the encoding cannot represent, which become character references where the method allows
/// (Serialization 1.0 §3, §6, §7, §8). It writes to a <see cref="TextWriter"/>; the caller encodes.
/// </summary>
internal sealed class OutputWriter
{
    private readonly TextWriter _writer;
    private readonly SerializationOptions _options;
    private readonly Encoding? _encoding;
    private readonly Dictionary<int, bool> _representable = new();
    private readonly bool _xml11;

    public OutputWriter(TextWriter writer, SerializationOptions options)
    {
        _writer = writer;
        _options = options;
        _xml11 = options.Version == "1.1" && options.Method is "xml" or "xhtml";
        string name = options.EncodingName;
        if (!name.Equals("UTF-8", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("UTF-16", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("UTF-32", StringComparison.OrdinalIgnoreCase))
        {
            _encoding = Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
    }

    public SerializationOptions Options => _options;

    /// <summary>Writes markup that is already escaped (tags, declarations).</summary>
    public void WriteRaw(string text) => _writer.Write(text);

    public void WriteRaw(char c) => _writer.Write(c);

    /// <summary>Writes a name or other markup; a character the encoding cannot hold is SERE0008.</summary>
    public void WriteMarkup(string text) => Write(text.AsSpan(), TextContext.Markup);

    /// <summary>Writes <paramref name="text"/> escaped for <paramref name="context"/>.</summary>
    public void Write(ReadOnlySpan<char> text, TextContext context)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (_options.NormalizationForm is { } form && context != TextContext.Markup)
        {
            text = UnicodeNormalization.Normalize(text.ToString(), form).AsSpan();
        }

        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            int length = 1;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                c = char.ConvertToUtf32(text[i], text[i + 1]);
                length = 2;
            }

            if (_options.CharacterMap is { } map && context is not TextContext.Markup && map.TryGetValue(c, out string? mapped))
            {
                _writer.Write(mapped);
            }
            else
            {
                WriteCharacter(c, text, i, length, context);
            }

            i += length - 1;
        }
    }

    private void WriteCharacter(int c, ReadOnlySpan<char> text, int index, int length, TextContext context)
    {
        string? escape = null;
        switch (context)
        {
            case TextContext.XmlText:
                escape = c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '\r' => "&#xD;",
                    0x2028 => "&#x2028;",
                    _ => null,
                };
                break;
            case TextContext.XmlAttribute:
                escape = c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' => "&quot;",
                    '\t' => "&#x9;",
                    '\n' => "&#xA;",
                    '\r' => "&#xD;",
                    0x2028 => "&#x2028;",
                    _ => null,
                };
                break;
            case TextContext.HtmlText:
                escape = c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    _ => null,
                };
                break;
            case TextContext.HtmlAttribute:
                // An ampersand before a brace is left alone: it is a template, not a reference (§7.1).
                escape = c switch
                {
                    '&' => index + 1 < text.Length && text[index + 1] == '{' ? null : "&amp;",
                    '"' => "&quot;",
                    _ => null,
                };
                break;
        }

        if (escape is not null)
        {
            _writer.Write(escape);
            return;
        }

        bool markupContext = context is TextContext.XmlText or TextContext.XmlAttribute;
        if (markupContext && (c is >= 0x7F and <= 0x9F || (c < 0x20 && c is not (9 or 10 or 13))))
        {
            // Control characters are not allowed in XML 1.0 at all; XML 1.1 allows them only as references (§6).
            if (c < 0x20 && !_xml11)
            {
                throw SerializationErrors.Create("SERE0006", "The character U+" + c.ToString("X4", CultureInfo.InvariantCulture) + " is not allowed in XML 1.0.");
            }

            _writer.Write("&#x" + c.ToString("X", CultureInfo.InvariantCulture) + ";");
            return;
        }

        if (!CanEncode(c))
        {
            switch (context)
            {
                case TextContext.XmlText:
                case TextContext.XmlAttribute:
                    _writer.Write("&#x" + c.ToString("X", CultureInfo.InvariantCulture) + ";");
                    return;
                case TextContext.HtmlText:
                case TextContext.HtmlAttribute:
                    _writer.Write("&#" + c.ToString(CultureInfo.InvariantCulture) + ";");
                    return;
                default:
                    throw SerializationErrors.Create("SERE0008", "The character U+" + c.ToString("X4", CultureInfo.InvariantCulture) + " cannot be represented in the encoding " + _options.EncodingName + ".");
            }
        }

        if (length == 2)
        {
            _writer.Write(text[index]);
            _writer.Write(text[index + 1]);
        }
        else
        {
            _writer.Write((char)c);
        }
    }

    private bool CanEncode(int c)
    {
        if (_encoding is null)
        {
            return true;
        }

        if (!_representable.TryGetValue(c, out bool ok))
        {
            try
            {
                _encoding.GetBytes(char.ConvertFromUtf32(c));
                ok = true;
            }
            catch (EncoderFallbackException)
            {
                ok = false;
            }
            catch (ArgumentOutOfRangeException)
            {
                ok = false;
            }

            _representable[c] = ok;
        }

        return ok;
    }

    /// <summary>Writes character content as a CDATA section, closing and reopening it at <c>]]&gt;</c> and for characters the encoding cannot hold (§6).</summary>
    public void WriteCData(ReadOnlySpan<char> text)
    {
        if (text.Length == 0)
        {
            return;
        }

        string value = _options.NormalizationForm is { } form ? UnicodeNormalization.Normalize(text.ToString(), form) : text.ToString();
        _writer.Write("<![CDATA[");
        for (int i = 0; i < value.Length; i++)
        {
            int c = value[i];
            int length = 1;
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                c = char.ConvertToUtf32(value[i], value[i + 1]);
                length = 2;
            }

            if (_options.CharacterMap is { } map && map.TryGetValue(c, out string? mapped))
            {
                _writer.Write("]]>" + mapped + "<![CDATA[");
            }
            else if (!CanEncode(c))
            {
                _writer.Write("]]>&#x" + c.ToString("X", CultureInfo.InvariantCulture) + ";<![CDATA[");
            }
            else if (c == '>' && i >= 2 && value[i - 1] == ']' && value[i - 2] == ']')
            {
                _writer.Write("]]><![CDATA[>");
            }
            else
            {
                _writer.Write(value.Substring(i, length));
            }

            i += length - 1;
        }

        _writer.Write("]]>");
    }
}
