using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using NetRegex = System.Text.RegularExpressions.Regex;
using NetRegexOptions = System.Text.RegularExpressions.RegexOptions;
using XmlZoat.Core;
using XmlZoat.Core.Errors;

namespace XmlZoat.Expressions.Regex;

/// <summary>
/// A regular expression in the XML Schema dialect that XPath's <c>fn:matches</c>, <c>fn:replace</c> and
/// <c>fn:tokenize</c> use (F&amp;O 1.0 §7.6.1), translated to an equivalent .NET <see cref="NetRegex"/>.
/// </summary>
/// <remarks>
/// The XSD dialect differs from .NET's in ways that matter: <c>.</c>, character classes and <c>\w</c> work on code
/// points (a supplementary character is one character, not two); <c>\d</c>, <c>\w</c> and <c>\p{..}</c> use Unicode
/// categories; <c>\s</c> is only the four XML whitespace characters; <c>\i</c> and <c>\c</c> are XML name
/// characters; classes support subtraction (<c>[a-z-[aeiou]]</c>); and anything .NET accepts that XSD does not
/// (lookahead, non-capturing groups, named groups, <c>\b</c>, inline options) must be an error. The translator
/// therefore parses the pattern itself, builds each class as an exact code point set and emits a pattern that uses
/// no .NET feature outside the XSD dialect.
/// </remarks>
internal sealed class XsdRegex
{
    private const int CacheLimit = 512;
    private static readonly ConcurrentDictionary<string, XsdRegex> Cache = new(StringComparer.Ordinal);

    /// <summary>How long a single match may run before it is abandoned, so a pathological pattern cannot hang the process.</summary>
    public static TimeSpan MatchTimeout { get; set; } = TimeSpan.FromSeconds(10);

    private XsdRegex(NetRegex regex, int groupCount)
    {
        Regex = regex;
        GroupCount = groupCount;
    }

    /// <summary>The translated expression.</summary>
    public NetRegex Regex { get; }

    /// <summary>The number of capturing groups (XSD has no named or non-capturing groups).</summary>
    public int GroupCount { get; }

    /// <summary>Compiles <paramref name="pattern"/> with <paramref name="flags"/>, raising FORX0001 for bad flags and FORX0002 for a bad pattern.</summary>
    public static XsdRegex Get(string pattern, string flags)
    {
        string key = flags + "\0" + pattern;
        if (Cache.TryGetValue(key, out XsdRegex? cached))
        {
            return cached;
        }

        XsdRegex created = Create(pattern, flags);
        if (Cache.Count >= CacheLimit)
        {
            Cache.Clear();
        }

        Cache[key] = created;
        return created;
    }

    /// <summary>
    /// Compiles a <c>pattern</c> facet value in the XML Schema dialect (XSD 1.1 Part 2 Appendix G), which differs from
    /// the XPath dialect: <c>^</c> and <c>$</c> are ordinary characters, and back-references and reluctant quantifiers
    /// are errors. The result matches only a whole string. Raises FORX0002 for a bad pattern.
    /// </summary>
    public static XsdRegex GetSchema(string pattern, bool xsd11)
    {
        // The two versions translate differently, so each has its own entry.
        string key = (xsd11 ? "\u0001schema11\0" : "\u0001schema10\0") + pattern;
        if (Cache.TryGetValue(key, out XsdRegex? cached))
        {
            return cached;
        }

        var translator = new Translator(pattern, false, false, false, false, schema: true) { StrictHyphens = !xsd11, StrictRangeHyphens = xsd11, Xsd11 = xsd11 };
        string translated = "\\A(?:" + translator.Translate() + ")\\z";
        XsdRegex created;
        try
        {
            created = new XsdRegex(new NetRegex(translated, NetRegexOptions.CultureInvariant, MatchTimeout), translator.GroupCount);
        }
        catch (ArgumentException ex)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORX0002, "The regular expression '" + pattern + "' is not valid: " + ex.Message);
        }

        if (Cache.Count >= CacheLimit)
        {
            Cache.Clear();
        }

        Cache[key] = created;
        return created;
    }

    private static XsdRegex Create(string pattern, string flags)
    {
        bool dotAll = false, multiline = false, ignoreCase = false, extended = false;
        foreach (char f in flags)
        {
            switch (f)
            {
                case 's':
                    dotAll = true;
                    break;
                case 'm':
                    multiline = true;
                    break;
                case 'i':
                    ignoreCase = true;
                    break;
                case 'x':
                    extended = true;
                    break;
                default:
                    throw ErrorCodes.CreateException(ErrorCodes.FORX0001, "'" + f + "' is not a valid regular expression flag; the flags are s, m, i and x.");
            }
        }

        var translator = new Translator(pattern, dotAll, multiline, ignoreCase, extended);
        string translated = translator.Translate();
        try
        {
            var regex = new NetRegex(translated, NetRegexOptions.CultureInvariant, MatchTimeout);
            return new XsdRegex(regex, translator.GroupCount);
        }
        catch (ArgumentException ex)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORX0002, "The regular expression '" + pattern + "' is not valid: " + ex.Message);
        }
    }

    private sealed class Translator
    {
        private readonly string _p;
        private readonly bool _dotAll;
        private readonly bool _multiline;
        private readonly bool _ignoreCase;
        private int _pos;
        private int _groupsOpened;
        private readonly System.Collections.Generic.HashSet<int> _closedGroups = new();

        private readonly bool _schema;

        /// <summary>XSD 1.0 only: a hyphen inside a character class must be first, last or escaped.</summary>
        public bool StrictHyphens { get; init; }

        /// <summary>Whether an unescaped '-' may not be the start or end of a range, as in <c>[--z]</c> or <c>[!--]</c> (XSD 1.1; saxon simple041, simple042).</summary>
        public bool StrictRangeHyphens { get; init; }

        /// <summary>Whether a schema pattern is read by the rules of XSD 1.1.</summary>
        public bool Xsd11 { get; init; }

        public Translator(string pattern, bool dotAll, bool multiline, bool ignoreCase, bool extended, bool schema = false)
        {
            _p = extended ? StripWhitespace(pattern) : pattern;
            _dotAll = dotAll;
            _multiline = multiline;
            _ignoreCase = ignoreCase;
            _schema = schema;
        }

        public int GroupCount => _groupsOpened;

        private static string StripWhitespace(string pattern)
        {
            var sb = new StringBuilder(pattern.Length);
            int classDepth = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '\\' && i + 1 < pattern.Length)
                {
                    sb.Append(c);
                    i++;
                    if (classDepth == 0)
                    {
                        // White space is removed before the pattern is read, even after a backslash (F&O 1.0 §7.6.1.1, flag 'x').
                        while (i < pattern.Length - 1 && IsRegexSpace(pattern[i]))
                        {
                            i++;
                        }
                    }

                    sb.Append(pattern[i]);
                    continue;
                }

                if (c == '[')
                {
                    classDepth++;
                }
                else if (c == ']' && classDepth > 0)
                {
                    classDepth--;
                }

                if (classDepth == 0 && IsRegexSpace(c))
                {
                    continue;
                }

                sb.Append(c);
            }

            return sb.ToString();
        }

        private static bool IsRegexSpace(char c) => c == ' ' || c == '\t' || c == '\n' || c == '\r';

        private XmlZoatException Error(string message) =>
            ErrorCodes.CreateException(ErrorCodes.FORX0002, "Invalid regular expression '" + _p + "': " + message + " (at position " + _pos.ToString(CultureInfo.InvariantCulture) + ").");

        public string Translate()
        {
            string result = ParseAlternation(depth: 0);
            if (_pos < _p.Length)
            {
                throw Error("unbalanced ')'");
            }

            return result;
        }

        private const int MaxDepth = 200;

        private string ParseAlternation(int depth)
        {
            if (depth > MaxDepth)
            {
                throw Error("groups are nested too deeply");
            }

            var sb = new StringBuilder();
            sb.Append(ParseBranch(depth));
            while (_pos < _p.Length && _p[_pos] == '|')
            {
                _pos++;
                sb.Append('|').Append(ParseBranch(depth));
            }

            return sb.ToString();
        }

        private string ParseBranch(int depth)
        {
            var sb = new StringBuilder();
            while (_pos < _p.Length && _p[_pos] != '|' && _p[_pos] != ')')
            {
                string atom = ParseAtom(depth);
                sb.Append(ParseQuantifier(atom));
            }

            return sb.ToString();
        }

        private string ParseQuantifier(string atom)
        {
            if (_pos >= _p.Length)
            {
                return atom;
            }

            char c = _p[_pos];
            string q;
            if (c == '?' || c == '*' || c == '+')
            {
                q = c.ToString();
                _pos++;
            }
            else if (c == '{')
            {
                q = ParseBraces();
            }
            else
            {
                return atom;
            }

            if (_pos < _p.Length && _p[_pos] == '?')
            {
                if (_schema)
                {
                    throw Error("reluctant quantifiers are not part of the XML Schema dialect");
                }

                q += "?";
                _pos++;
            }

            return "(?:" + atom + ")" + q;
        }

        private string ParseBraces()
        {
            int start = _pos;
            _pos++; // '{'
            int min = ParseNumber();
            int max = min;
            bool hasMax = true;
            if (_pos < _p.Length && _p[_pos] == ',')
            {
                _pos++;
                if (_pos < _p.Length && _p[_pos] == '}')
                {
                    hasMax = false;
                    max = -1;
                }
                else
                {
                    max = ParseNumber();
                }
            }

            if (_pos >= _p.Length || _p[_pos] != '}')
            {
                _pos = start;
                throw Error("malformed quantifier");
            }

            _pos++;
            if (hasMax && max < min)
            {
                throw Error("the maximum of a quantifier is less than its minimum");
            }

            return "{" + min.ToString(CultureInfo.InvariantCulture) + (hasMax ? (max == min ? string.Empty : "," + max.ToString(CultureInfo.InvariantCulture)) : ",") + "}";
        }

        private int ParseNumber()
        {
            int start = _pos;
            long value = 0;
            while (_pos < _p.Length && _p[_pos] >= '0' && _p[_pos] <= '9')
            {
                value = (value * 10) + (_p[_pos] - '0');
                if (value > int.MaxValue)
                {
                    throw Error("a quantifier is too large");
                }

                _pos++;
            }

            if (_pos == start)
            {
                throw Error("a quantifier needs a number");
            }

            return (int)value;
        }

        private string ParseAtom(int depth)
        {
            char c = _p[_pos];
            switch (c)
            {
                case '(':
                    return ParseGroup(depth);
                case '[':
                    return Emit(ParseCharClass());
                case '.':
                    _pos++;
                    return Emit(_dotAll ? CodePointSet.Universe() : CodePointSet.Universe().Subtract(NewlineSet()));
                case '^':
                    if (_schema)
                    {
                        return Literal(_p[_pos++]);
                    }

                    _pos++;
                    // In multi-line mode ^ also matches after a newline, but not after one that ends the input (F&O 1.0 §7.6.1.1, flag 'm').
                    return _multiline ? "(?:\\A|(?<=\\n)(?=[\\s\\S]))" : "\\A";
                case '$':
                    if (_schema)
                    {
                        return Literal(_p[_pos++]);
                    }

                    _pos++;
                    return _multiline ? "(?![^\\n])" : "\\z";
                case '\\':
                    return ParseEscapeAtom();
                case '?':
                case '*':
                case '+':
                case '{':
                case '}':
                case ']':
                    throw Error("'" + c + "' must be escaped or follow something to repeat");
                default:
                    return Literal(ReadCodePoint());
            }
        }

        private static CodePointSet NewlineSet()
        {
            var s = new CodePointSet();
            s.Add(0xA, 0xA);
            s.Add(0xD, 0xD);
            return s;
        }

        private string ParseGroup(int depth)
        {
            _pos++; // '('
            if (_pos < _p.Length && _p[_pos] == '?')
            {
                throw Error("non-capturing groups, lookahead and inline options are not part of the XML Schema dialect");
            }

            int number = ++_groupsOpened;
            string inner = ParseAlternation(depth + 1);
            if (_pos >= _p.Length || _p[_pos] != ')')
            {
                throw Error("missing ')'");
            }

            _pos++;
            _closedGroups.Add(number);
            return "(" + inner + ")";
        }

        private string ParseEscapeAtom()
        {
            _pos++; // '\'
            if (_pos >= _p.Length)
            {
                throw Error("a pattern cannot end with a backslash");
            }

            char e = _p[_pos];
            if (e >= '1' && e <= '9')
            {
                if (_schema)
                {
                    throw Error("back-references are not part of the XML Schema dialect");
                }

                return ParseBackReference();
            }

            CodePointSet? multi = TryParseMultiCharEscape();
            if (multi is not null)
            {
                return Emit(multi);
            }

            return Literal(ParseSingleCharEscape());
        }

        private string ParseBackReference()
        {
            int number = _p[_pos++] - '0';
            // Take digits while the number names a group opened so far; the group must also be closed (F&O 1.0 §7.6.1.1).
            while (_pos < _p.Length && _p[_pos] >= '0' && _p[_pos] <= '9' && (number * 10) + (_p[_pos] - '0') <= _groupsOpened)
            {
                number = (number * 10) + (_p[_pos++] - '0');
            }

            if (!_closedGroups.Contains(number))
            {
                throw Error("the back-reference \\" + number.ToString(CultureInfo.InvariantCulture) + " does not refer to a group that is already closed");
            }

            string reference = "\\" + number.ToString(CultureInfo.InvariantCulture);
            return _ignoreCase ? "(?i:" + reference + ")" : "(?:" + reference + ")";
        }

        /// <summary>Parses \s \S \i \I \c \C \d \D \w \W \p{..} \P{..} after the backslash, or returns null if the escape is not one of those.</summary>
        private CodePointSet? TryParseMultiCharEscape()
        {
            char e = _p[_pos];
            switch (e)
            {
                case 's':
                    _pos++;
                    return UnicodeClasses.Space();
                case 'S':
                    _pos++;
                    return UnicodeClasses.Space().Complement();
                case 'i':
                    _pos++;
                    return UnicodeClasses.NameStart();
                case 'I':
                    _pos++;
                    return UnicodeClasses.NameStart().Complement();
                case 'c':
                    _pos++;
                    return UnicodeClasses.NameChar();
                case 'C':
                    _pos++;
                    return UnicodeClasses.NameChar().Complement();
                case 'd':
                    _pos++;
                    return UnicodeClasses.Digit();
                case 'D':
                    _pos++;
                    return UnicodeClasses.Digit().Complement();
                case 'w':
                    _pos++;
                    return UnicodeClasses.Word();
                case 'W':
                    _pos++;
                    return UnicodeClasses.Word().Complement();
                case 'p':
                case 'P':
                    _pos++;
                    CodePointSet set = ParseCategoryEscape(out bool unknownBlock);
                    return e == 'P' && !unknownBlock ? set.Complement() : set;
                default:
                    return null;
            }
        }

        private CodePointSet ParseCategoryEscape(out bool unknownBlock)
        {
            unknownBlock = false;
            if (_pos >= _p.Length || _p[_pos] != '{')
            {
                throw Error("\\p must be followed by {category}");
            }

            int close = _p.IndexOf('}', _pos);
            if (close < 0)
            {
                throw Error("missing '}' after \\p{");
            }

            string name = _p.Substring(_pos + 1, close - _pos - 1);
            _pos = close + 1;
            CodePointSet? set = name.StartsWith("Is", StringComparison.Ordinal) ? UnicodeClasses.Block(name.Substring(2)) : UnicodeClasses.Category(name);
            // XSD 1.1 accepts a block name it does not know: \p and \P of it both denote every character (Datatypes 1.1 §G.4.2.4; msData reK88).
            if (set is null && _schema && Xsd11 && name.Length > 2 && name.StartsWith("Is", StringComparison.Ordinal))
            {
                unknownBlock = true;
                return CodePointSet.Universe();
            }

            return set ?? throw Error("'" + name + "' is not a Unicode category or block name");
        }

        /// <summary>Parses one single-character escape after the backslash: \n \r \t and the escaped metacharacters.</summary>
        private int ParseSingleCharEscape()
        {
            char e = _p[_pos++];
            switch (e)
            {
                case 'n':
                    return 0xA;
                case 'r':
                    return 0xD;
                case 't':
                    return 0x9;
                case '\\':
                case '|':
                case '.':
                case '-':
                case '^':
                case '?':
                case '*':
                case '+':
                case '{':
                case '}':
                case '(':
                case ')':
                case '[':
                case ']':
                case '$':
                    return e;
                default:
                    _pos--;
                    throw Error("'\\" + e + "' is not a valid escape");
            }
        }

        private int ReadCodePoint()
        {
            char c = _p[_pos++];
            if (char.IsHighSurrogate(c) && _pos < _p.Length && char.IsLowSurrogate(_p[_pos]))
            {
                return char.ConvertToUtf32(c, _p[_pos++]);
            }

            if (char.IsSurrogate(c))
            {
                _pos--;
                throw Error("an unpaired surrogate is not a character");
            }

            return c;
        }

        private string Literal(int cp) => Emit(CodePointSet.Of(cp), literal: cp);

        private string Emit(CodePointSet set, int literal = -1)
        {
            // Only literal characters fold; classes fold their own literals, and p{..} and s-style escapes do not.
            if (_ignoreCase && literal >= 0)
            {
                set = set.CaseClosure();
            }

            if (literal >= 0 && !_ignoreCase)
            {
                return LiteralPattern(literal);
            }

            return set.ToPattern();
        }

        private static string LiteralPattern(int cp)
        {
            if (cp >= 0x10000)
            {
                return "(?:" + char.ConvertFromUtf32(cp).Replace("\\", "\\\\") + ")";
            }

            if ((cp >= 'a' && cp <= 'z') || (cp >= 'A' && cp <= 'Z') || (cp >= '0' && cp <= '9'))
            {
                return ((char)cp).ToString();
            }

            return "\\u" + cp.ToString("X4", CultureInfo.InvariantCulture);
        }

        /// <summary>Parses a character class expression starting at '[', including subtraction, into an exact code point set.</summary>
        private CodePointSet ParseCharClass()
        {
            _pos++; // '['
            bool negate = false;
            if (_pos < _p.Length && _p[_pos] == '^')
            {
                negate = true;
                _pos++;
            }

            var positive = new CodePointSet();
            var escapes = new CodePointSet();
            CodePointSet? subtracted = null;
            bool first = true;
            while (true)
            {
                if (_pos >= _p.Length)
                {
                    throw Error("missing ']'");
                }

                char c = _p[_pos];
                if (c == ']')
                {
                    if (first)
                    {
                        throw Error("a character class cannot be empty");
                    }

                    _pos++;
                    break;
                }

                if (c == '-' && _pos + 1 < _p.Length && _p[_pos + 1] == '[')
                {
                    _pos++;
                    subtracted = ParseCharClass();
                    if (_pos >= _p.Length || _p[_pos] != ']')
                    {
                        throw Error("a class subtraction must be the last thing in the class");
                    }

                    continue;
                }

                if (c == '[')
                {
                    throw Error("'[' must be escaped inside a character class");
                }

                if (StrictHyphens && c == '-' && !first && _pos + 1 < _p.Length && _p[_pos + 1] != ']' && !(_p[_pos + 1] == '-' && _pos + 2 < _p.Length && _p[_pos + 2] == '['))
                {
                    throw Error("a '-' inside a character class must be first, last or escaped");
                }

                // A leading '-' or one just before ']' is a literal hyphen.
                CodePointSet? multi = null;
                int lo = -1;
                bool bareHyphen = c == '-';
                if (c == '\\')
                {
                    _pos++;
                    if (_pos >= _p.Length)
                    {
                        throw Error("a pattern cannot end with a backslash");
                    }

                    multi = TryParseMultiCharEscape();
                    if (multi is null)
                    {
                        lo = ParseSingleCharEscape();
                    }
                }
                else
                {
                    lo = ReadCodePoint();
                }

                first = false;
                if (multi is not null)
                {
                    escapes.AddSet(multi);
                    continue;
                }

                if (_pos + 1 < _p.Length && _p[_pos] == '-' && _p[_pos + 1] != ']' && _p[_pos + 1] != '[')
                {
                    _pos++;
                    int hi;
                    if (StrictRangeHyphens && (bareHyphen || _p[_pos] == '-'))
                    {
                        throw Error("a '-' cannot start or end a range unless it is escaped");
                    }

                    if (_p[_pos] == '\\')
                    {
                        _pos++;
                        if (_pos >= _p.Length)
                        {
                            throw Error("a pattern cannot end with a backslash");
                        }

                        if (TryParseMultiCharEscape() is not null)
                        {
                            throw Error("a character class escape cannot end a range");
                        }

                        hi = ParseSingleCharEscape();
                    }
                    else
                    {
                        hi = ReadCodePoint();
                    }

                    if (hi < lo)
                    {
                        throw Error("the range's end precedes its start");
                    }

                    positive.Add(lo, hi);
                }
                else
                {
                    positive.Add(lo, lo);
                }
            }

            // Case-insensitive matching folds the literal characters and ranges, not p{..} or s-style escapes (F&O 1.0 §7.6.1.1).
            if (_ignoreCase)
            {
                positive = positive.CaseClosure();
            }

            positive.AddSet(escapes);

            // Negation applies to the positive group first; a subtraction then removes from that result (XSD 1.1 Part 2 G.4.3).
            if (negate)
            {
                positive = positive.Complement();
            }

            if (subtracted is not null)
            {
                positive = positive.Subtract(_ignoreCase ? subtracted.CaseClosure() : subtracted);
            }

            return positive;
        }
    }
}
