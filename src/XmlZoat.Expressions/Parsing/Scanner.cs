using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Names;

namespace XmlZoat.Expressions.Parsing;

/// <summary>
/// Character-level scanner for the expression grammar. The grammar is context-sensitive (<c>div</c>,
/// <c>*</c> and <c>for</c> mean different things by position), so the parser drives the scanner and asks
/// for the token it expects instead of tokenizing up front (design.md Section 8).
/// </summary>
internal sealed class Scanner
{
    private readonly string _text;
    private readonly string? _moduleUri;
    private List<int>? _lineStarts;

    public Scanner(string text, string? moduleUri)
    {
        _text = text;
        _moduleUri = moduleUri;
    }

    /// <summary>The current offset. Callers skip trivia themselves via <see cref="SkipTrivia"/>.</summary>
    /// <summary>Whether <c>(: ... :)</c> comments are skipped; false for XPath 1.0, which has none.</summary>
    public bool AllowComments { get; set; } = true;

    public int Pos { get; set; }

    public string Text => _text;

    /// <summary>Skips whitespace and nested comments <c>(: ... :)</c> (XPath 2.0 §A.2.4).</summary>
    public void SkipTrivia() => Pos = SkipTriviaFrom(Pos);

    /// <summary>The offset of the first significant character at or after <paramref name="p"/>.</summary>
    public int SkipTriviaFrom(int p)
    {
        while (p < _text.Length)
        {
            char c = _text[p];
            if (XmlChars.IsWhitespace(c))
            {
                p++;
            }
            else if (AllowComments && c == '(' && p + 1 < _text.Length && _text[p + 1] == ':')
            {
                int start = p;
                int depth = 1;
                p += 2;
                while (depth > 0)
                {
                    if (p + 1 >= _text.Length)
                    {
                        throw Error("Unterminated comment.", start);
                    }

                    if (_text[p] == '(' && _text[p + 1] == ':')
                    {
                        depth++;
                        p += 2;
                    }
                    else if (_text[p] == ':' && _text[p + 1] == ')')
                    {
                        depth--;
                        p += 2;
                    }
                    else
                    {
                        p++;
                    }
                }
            }
            else
            {
                break;
            }
        }

        return p;
    }

    /// <summary>True when only trivia remains.</summary>
    public bool AtEnd
    {
        get
        {
            SkipTrivia();
            return Pos >= _text.Length;
        }
    }

    /// <summary>The next significant character, or NUL at the end.</summary>
    public char Current
    {
        get
        {
            SkipTrivia();
            return Pos < _text.Length ? _text[Pos] : '\0';
        }
    }

    /// <summary>The character at <paramref name="p"/>, or NUL beyond the end.</summary>
    public char At(int p) => p >= 0 && p < _text.Length ? _text[p] : '\0';

    /// <summary>Whether the next significant text is <paramref name="symbol"/>.</summary>
    public bool Looking(string symbol)
    {
        SkipTrivia();
        return string.CompareOrdinal(_text, Pos, symbol, 0, symbol.Length) == 0;
    }

    /// <summary>Consumes <paramref name="symbol"/> if it comes next.</summary>
    public bool TryEat(string symbol)
    {
        if (!Looking(symbol))
        {
            return false;
        }

        Pos += symbol.Length;
        return true;
    }

    /// <summary>Consumes <paramref name="symbol"/> or raises XPST0003.</summary>
    public void Expect(string symbol)
    {
        if (!TryEat(symbol))
        {
            throw Error("Expected '" + symbol + "'" + Found() + ".", Pos);
        }
    }

    /// <summary>The end offset of the NCName starting at <paramref name="start"/>, or <paramref name="start"/> if none.</summary>
    public int ScanNCName(int start)
    {
        int i = start;
        while (i < _text.Length)
        {
            int cp = _text[i];
            int width = 1;
            if (char.IsHighSurrogate(_text[i]) && i + 1 < _text.Length && char.IsLowSurrogate(_text[i + 1]))
            {
                cp = char.ConvertToUtf32(_text[i], _text[i + 1]);
                width = 2;
            }

            bool ok = cp != ':' && (i == start ? XmlChars.IsNameStartChar(cp) : XmlChars.IsNameChar(cp));
            if (!ok)
            {
                break;
            }

            i += width;
        }

        return i;
    }

    /// <summary>
    /// Reads a QName at the next significant character without consuming it. A prefix is recognised only
    /// when the colon is directly followed by a name start character, so <c>child::x</c> reads as
    /// <c>child</c> and <c>a:*</c> reads as <c>a</c>.
    /// </summary>
    public bool PeekQName(out LexicalName name, out int end)
    {
        SkipTrivia();
        name = default;
        end = Pos;
        int first = ScanNCName(Pos);
        if (first == Pos)
        {
            return false;
        }

        if (At(first) == ':' && At(first + 1) != ':' && At(first + 1) != '=')
        {
            int second = ScanNCName(first + 1);
            if (second > first + 1)
            {
                name = new LexicalName(_text.Substring(Pos, first - Pos), _text.Substring(first + 1, second - first - 1));
                end = second;
                return true;
            }
        }

        name = new LexicalName(string.Empty, _text.Substring(Pos, first - Pos));
        end = first;
        return true;
    }

    /// <summary>Reads and consumes a QName or raises XPST0003.</summary>
    public LexicalName ReadQName(string what)
    {
        if (!PeekQName(out LexicalName name, out int end))
        {
            throw Error("Expected " + what + Found() + ".", Pos);
        }

        Pos = end;
        return name;
    }

    /// <summary>A short description of the text at the current offset, for messages.</summary>
    public string Found()
    {
        SkipTrivia();
        if (Pos >= _text.Length)
        {
            return " but found the end of the expression";
        }

        int len = Math.Min(10, _text.Length - Pos);
        return " but found '" + _text.Substring(Pos, len) + (Pos + len < _text.Length ? "..." : string.Empty) + "'";
    }

    /// <summary>Line and column (1-based) of an offset.</summary>
    public void LocationOf(int pos, out int line, out int column)
    {
        if (_lineStarts is null)
        {
            _lineStarts = new List<int> { 0 };
            for (int i = 0; i < _text.Length; i++)
            {
                if (_text[i] == '\n')
                {
                    _lineStarts.Add(i + 1);
                }
            }
        }

        int lo = 0, hi = _lineStarts.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_lineStarts[mid] <= pos)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        line = lo + 1;
        column = pos - _lineStarts[lo] + 1;
    }

    /// <summary>A static error XPST0003 at <paramref name="pos"/>.</summary>
    public XmlZoatStaticException Error(string message, int pos)
    {
        LocationOf(Math.Min(pos, _text.Length), out int line, out int column);
        return new XmlZoatStaticException(ErrorCodes.XPST0003, message, new SourceLocation(_moduleUri, line, column));
    }
}
