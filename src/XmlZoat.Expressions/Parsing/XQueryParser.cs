using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;

namespace XmlZoat.Expressions.Parsing;

// The XQuery 1.0 module and prolog grammar (XQuery 1.0 §4, A.1.1). The expression grammar is shared with XPath 2.0.
internal sealed partial class XPathParser
{
    /// <summary>Parses a main module: an optional version declaration, a prolog and a query body (XQuery 1.0 §4).</summary>
    public static ModuleNode ParseModule(string source, ParserOptions options)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        var parser = new XPathParser(source, options);
        ModuleNode module = parser.ParseMainModule();
        return module;
    }

    private ModuleNode ParseMainModule()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        string? version = null, encoding = null;
        if (LookingAtWords("xquery", "version"))
        {
            EatWords("xquery", "version");
            version = ReadUriLiteral(normalize: false);
            if (TryEatKeyword("encoding"))
            {
                encoding = ReadUriLiteral(normalize: false);
            }

            _sc.Expect(";");
            if (version != "1.0")
            {
                throw Located(ErrorCodes.XQST0031, "The XQuery version '" + version + "' is not supported.", start);
            }

            if (encoding is not null && !IsEncName(encoding))
            {
                throw Located(ErrorCodes.XQST0087, "'" + encoding + "' is not a valid encoding name.", start);
            }
        }

        string? targetPrefix = null, targetNamespace = null;
        _sc.SkipTrivia();
        if (LookingAtWords("module", "namespace"))
        {
            int headerAt = _sc.Pos;
            EatWords("module", "namespace");
            targetPrefix = ReadNcNameWord("a namespace prefix");
            _sc.Expect("=");
            targetNamespace = ReadUriLiteral();
            _sc.Expect(";");
            if (targetNamespace.Length == 0)
            {
                throw Located(ErrorCodes.XQST0088, "The target namespace of a library module cannot be empty.", headerAt);
            }
        }

        var declarations = new List<PrologDeclNode>();
        bool inSecondPart = false;
        while (true)
        {
            _sc.SkipTrivia();
            int at = _sc.Pos;
            PrologDeclNode? declaration = ParsePrologDeclaration(ref inSecondPart);
            if (declaration is null)
            {
                break;
            }

            declarations.Add(At(declaration, at));
            _sc.Expect(";");
        }

        _sc.SkipTrivia();
        if (targetNamespace is not null)
        {
            if (!_sc.AtEnd)
            {
                throw Fail("A library module has no query body" + _sc.Found() + ".");
            }

            return At(new ModuleNode(version, encoding, declarations, null) { TargetPrefix = targetPrefix, TargetNamespace = targetNamespace }, start);
        }

        if (_sc.AtEnd)
        {
            throw Fail("The query body is missing.");
        }

        AstNode body = ParseExpr();
        if (!_sc.AtEnd)
        {
            throw Fail("Unexpected text after the end of the query" + _sc.Found() + ".");
        }

        return At(new ModuleNode(version, encoding, declarations, body), start);
    }

    /// <summary>Whether the next tokens are exactly these unprefixed names, without consuming them.</summary>
    private bool LookingAtWords(params string[] words)
    {
        int saved = _sc.Pos;
        try
        {
            foreach (string w in words)
            {
                if (!TryEatKeyword(w))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            _sc.Pos = saved;
        }
    }

    private void EatWords(params string[] words)
    {
        foreach (string w in words)
        {
            ExpectKeyword(w);
        }
    }


    private XmlZoatStaticException Located(XdmQName code, string message, int pos)
    {
        _sc.LocationOf(Math.Min(pos, _sc.Text.Length), out int line, out int column);
        return new XmlZoatStaticException(code, message, new SourceLocation(_options.ModuleUri, line, column));
    }

    private static bool IsEncName(string s)
    {
        if (s.Length == 0 || !((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= 'a' && s[0] <= 'z')))
        {
            return false;
        }

        foreach (char c in s)
        {
            bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private string ReadUriLiteral(bool normalize = true)
    {
        _sc.SkipTrivia();
        char c = _sc.Current;
        if (c != '"' && c != '\'')
        {
            throw Fail("Expected a string literal" + _sc.Found() + ".");
        }

        string literal = ReadStringLiteral();
        return normalize ? NormalizeUri(literal) : literal;
    }

    private static readonly char[] UriWhitespace = { (char)32, (char)9, (char)13, (char)10 };
    /// <summary>A URI literal is whitespace-normalized as an xs:anyURI is: trimmed, with inner runs of whitespace collapsed (XQuery 1.0 §3.1.1).</summary>

    private static string NormalizeUri(string value)
    {
        var parts = value.Split(UriWhitespace, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1 ? parts[0] : string.Join(" ", parts);
    }

    private string ReadNcNameWord(string what)
    {
        LexicalName n = _sc.ReadQName(what);
        if (n.HasPrefix)
        {
            throw Fail("Expected " + what + ", not a prefixed name.");
        }

        return n.Local;
    }

    /// <summary>
    /// Parses one prolog declaration, or returns null at the start of the query body. The first part of the prolog
    /// holds the setters, namespace declarations and imports; the second holds variables, functions and options.
    /// </summary>
    private PrologDeclNode? ParsePrologDeclaration(ref bool inSecondPart)
    {
        if (LookingAtWords("import", "schema") || LookingAtWords("import", "module"))
        {
            if (inSecondPart)
            {
                throw Fail("An import must come before variable, function and option declarations.");
            }

            return ParseImport();
        }

        if (!LookingAtWords("declare"))
        {
            return null;
        }

        string[][] firstPart =
        {
            new[] { "declare", "namespace" }, new[] { "declare", "default" }, new[] { "declare", "boundary-space" },
            new[] { "declare", "base-uri" }, new[] { "declare", "construction" }, new[] { "declare", "ordering" },
            new[] { "declare", "copy-namespaces" },
        };
        string[][] secondPart =
        {
            new[] { "declare", "variable" }, new[] { "declare", "function" }, new[] { "declare", "option" },
        };

        foreach (string[] words in firstPart)
        {
            if (LookingAtWords(words))
            {
                if (inSecondPart)
                {
                    throw Fail("A '" + words[1] + "' declaration must come before variable, function and option declarations.");
                }

                EatWords("declare");
                return ParseFirstPartDeclaration(words[1]);
            }
        }

        foreach (string[] words in secondPart)
        {
            if (LookingAtWords(words))
            {
                inSecondPart = true;
                EatWords("declare");
                return words[1] switch
                {
                    "variable" => ParseVarDecl(),
                    "function" => ParseFunctionDecl(),
                    _ => ParseOptionDecl(),
                };
            }
        }

        return null;
    }

    private PrologDeclNode ParseFirstPartDeclaration(string keyword)
    {
        ExpectKeyword(keyword);
        switch (keyword)
        {
            case "namespace":
                string prefix = ReadNcNameWord("a namespace prefix");
                _sc.Expect("=");
                return new NamespaceDeclNode(prefix, ReadUriLiteral());

            case "default":
                if (TryEatKeyword("element"))
                {
                    ExpectKeyword("namespace");
                    return new DefaultNamespaceDeclNode(true, ReadUriLiteral());
                }

                if (TryEatKeyword("function"))
                {
                    ExpectKeyword("namespace");
                    return new DefaultNamespaceDeclNode(false, ReadUriLiteral());
                }

                if (TryEatKeyword("collation"))
                {
                    return new SetterDeclNode(SetterKind.DefaultCollation, ReadUriLiteral());
                }

                if (TryEatKeyword("order"))
                {
                    ExpectKeyword("empty");
                    return new SetterDeclNode(SetterKind.EmptyOrder, ReadChoice("greatest", "least"));
                }

                throw Fail("Expected 'element', 'function', 'collation' or 'order' after 'declare default'" + _sc.Found() + ".");

            case "boundary-space":
            {
                string mode = ReadChoice("preserve", "strip");
                _boundarySpacePreserve = mode == "preserve";
                return new SetterDeclNode(SetterKind.BoundarySpace, mode);
            }

            case "base-uri":
                return new SetterDeclNode(SetterKind.BaseUri, ReadUriLiteral());
            case "construction":
                return new SetterDeclNode(SetterKind.Construction, ReadChoice("preserve", "strip"));
            case "ordering":
                return new SetterDeclNode(SetterKind.Ordering, ReadChoice("ordered", "unordered"));
            default:
                string preserve = ReadChoice("preserve", "no-preserve");
                _sc.Expect(",");
                return new SetterDeclNode(SetterKind.CopyNamespaces, preserve, ReadChoice("inherit", "no-inherit"));
        }
    }

    private string ReadChoice(string first, string second)
    {
        if (TryEatKeyword(first))
        {
            return first;
        }

        if (TryEatKeyword(second))
        {
            return second;
        }

        throw Fail("Expected '" + first + "' or '" + second + "'" + _sc.Found() + ".");
    }

    private ImportDeclNode ParseImport()
    {
        ExpectKeyword("import");
        bool isSchema = TryEatKeyword("schema");
        if (!isSchema)
        {
            ExpectKeyword("module");
        }

        string? prefix = null;
        bool defaultElement = false;
        if (TryEatKeyword("namespace"))
        {
            prefix = ReadNcNameWord("a namespace prefix");
            _sc.Expect("=");
        }
        else if (isSchema && LookingAtWords("default", "element", "namespace"))
        {
            EatWords("default", "element", "namespace");
            defaultElement = true;
        }

        string uri = ReadUriLiteral();
        var locations = new List<string>();
        if (TryEatKeyword("at"))
        {
            do
            {
                locations.Add(ReadUriLiteral());
            }
            while (_sc.TryEat(","));
        }

        return new ImportDeclNode(isSchema, prefix, defaultElement, uri, locations);
    }

    private OptionDeclNode ParseOptionDecl()
    {
        ExpectKeyword("option");
        LexicalName name = _sc.ReadQName("an option name");
        return new OptionDeclNode(name, ReadUriLiteral());
    }

    private VarDeclNode ParseVarDecl()
    {
        ExpectKeyword("variable");
        _sc.Expect("$");
        LexicalName name = _sc.ReadQName("a variable name");
        SequenceTypeNode? type = null;
        if (TryEatKeyword("as"))
        {
            type = ParseSequenceType();
        }

        if (TryEatKeyword("external"))
        {
            return new VarDeclNode(name, type, null);
        }

        _sc.Expect(":=");
        return new VarDeclNode(name, type, ParseExprSingle());
    }

    private FunctionDeclNode ParseFunctionDecl()
    {
        ExpectKeyword("function");
        LexicalName name = _sc.ReadQName("a function name");
        _sc.Expect("(");
        var parameters = new List<ParamNode>();
        if (!_sc.TryEat(")"))
        {
            do
            {
                _sc.SkipTrivia();
                int at = _sc.Pos;
                _sc.Expect("$");
                LexicalName p = _sc.ReadQName("a parameter name");
                SequenceTypeNode? type = TryEatKeyword("as") ? ParseSequenceType() : null;
                parameters.Add(At(new ParamNode(p, type), at));
            }
            while (_sc.TryEat(","));
            _sc.Expect(")");
        }

        SequenceTypeNode? returnType = TryEatKeyword("as") ? ParseSequenceType() : null;
        if (TryEatKeyword("external"))
        {
            return new FunctionDeclNode(name, parameters, returnType, null);
        }

        _sc.Expect("{");
        AstNode body = ParseExpr();
        _sc.Expect("}");
        return new FunctionDeclNode(name, parameters, returnType, body);
    }

    /// <summary>Reads a predefined entity or character reference in a string literal, starting at the <c>&amp;</c> at <paramref name="i"/> (XQuery 1.0 §3.1.1).</summary>
    private string ReadReference(ref int i)
    {
        int start = i;
        int semicolon = _sc.Text.IndexOf(';', i);
        if (semicolon < 0)
        {
            throw _sc.Error("A reference in a string literal is not terminated by ';'.", start);
        }

        string name = _sc.Text.Substring(i + 1, semicolon - i - 1);
        i = semicolon + 1;
        switch (name)
        {
            case "lt": return "<";
            case "gt": return ">";
            case "amp": return "&";
            case "quot": return "\"";
            case "apos": return "'";
        }

        if (name.Length > 1 && name[0] == '#')
        {
            bool hex = name[1] == 'x';
            string digits = name.Substring(hex ? 2 : 1);
            if (digits.Length > 0 && AllDigits(digits, hex))
            {
                // A reference too large for any code point is still a well-formed reference to an illegal character.
                if (long.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out long wide) && wide <= int.MaxValue && IsXmlChar((int)wide))
                {
                    return char.ConvertFromUtf32((int)wide);
                }

                throw Located(ErrorCodes.XQST0090, "The character reference &" + name + "; is not a legal XML character.", start);
            }
        }

        throw _sc.Error("'&" + name + ";' is not a valid reference.", start);
    }

    private static bool AllDigits(string digits, bool hex)
    {
        foreach (char c in digits)
        {
            if (!((c >= '0' && c <= '9') || (hex && ((c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsXmlChar(int cp) =>
        cp == 0x9 || cp == 0xA || cp == 0xD || (cp >= 0x20 && cp <= 0xD7FF) || (cp >= 0xE000 && cp <= 0xFFFD) || (cp >= 0x10000 && cp <= 0x10FFFF);

    // ---- FLWOR expressions (XQuery 1.0 §3.8) ----

    /// <summary>FLWORExpr ::= (ForClause | LetClause)+ WhereClause? OrderByClause? "return" ExprSingle.</summary>
    private FlworNode ParseFlwor(int start)
    {
        var clauses = new List<FlworClauseNode>();
        while (true)
        {
            _sc.SkipTrivia();
            if (PeekKeywordThen("for", '$'))
            {
                ExpectKeyword("for");
                do
                {
                    clauses.Add(ParseForBinding());
                }
                while (_sc.TryEat(","));
            }
            else if (PeekKeywordThen("let", '$'))
            {
                ExpectKeyword("let");
                do
                {
                    clauses.Add(ParseLetBinding());
                }
                while (_sc.TryEat(","));
            }
            else
            {
                break;
            }
        }

        _sc.SkipTrivia();
        if (PeekKeywordNotOperator("where"))
        {
            int at = _sc.Pos;
            ExpectKeyword("where");
            clauses.Add(At(new FlworClauseNode(FlworClauseKind.Where, ParseExprSingle()), at));
        }

        List<OrderSpecNode>? order = null;
        _sc.SkipTrivia();
        bool stable = false;
        if (PeekTwoKeywords("stable", "order"))
        {
            ExpectKeyword("stable");
            stable = true;
        }

        if (stable || PeekTwoKeywords("order", "by"))
        {
            ExpectKeyword("order");
            ExpectKeyword("by");
            order = new List<OrderSpecNode>();
            do
            {
                order.Add(ParseOrderSpec());
            }
            while (_sc.TryEat(","));
        }

        ExpectKeyword("return");
        return At(new FlworNode(clauses, order, ParseExprSingle()), start);
    }

    /// <summary>True if the next token is the unprefixed name <paramref name="keyword"/>.</summary>
    private bool PeekKeywordNotOperator(string keyword) =>
        _sc.PeekQName(out LexicalName name, out _) && !name.HasPrefix && name.Local == keyword;

    private bool PeekTwoKeywords(string first, string second)
    {
        if (!_sc.PeekQName(out LexicalName a, out int end) || a.HasPrefix || a.Local != first)
        {
            return false;
        }

        int p = _sc.SkipTriviaFrom(end);
        int e = _sc.ScanNCName(p);
        return e > p && string.CompareOrdinal(_sc.Text, p, second, 0, second.Length) == 0 && e - p == second.Length;
    }

    private FlworClauseNode ParseForBinding()
    {
        _sc.SkipTrivia();
        int at = _sc.Pos;
        _sc.Expect("$");
        LexicalName variable = _sc.ReadQName("a variable name");
        SequenceTypeNode? type = null;
        if (TryEatKeyword("as"))
        {
            type = ParseSequenceType();
        }

        LexicalName? position = null;
        if (TryEatKeyword("at"))
        {
            _sc.Expect("$");
            position = _sc.ReadQName("a variable name");
        }

        ExpectKeyword("in");
        return At(new FlworClauseNode(FlworClauseKind.For, ParseExprSingle()) { Variable = variable, PositionVariable = position, Type = type }, at);
    }

    private FlworClauseNode ParseLetBinding()
    {
        _sc.SkipTrivia();
        int at = _sc.Pos;
        _sc.Expect("$");
        LexicalName variable = _sc.ReadQName("a variable name");
        SequenceTypeNode? type = null;
        if (TryEatKeyword("as"))
        {
            type = ParseSequenceType();
        }

        _sc.Expect(":=");
        return At(new FlworClauseNode(FlworClauseKind.Let, ParseExprSingle()) { Variable = variable, Type = type }, at);
    }

    private OrderSpecNode ParseOrderSpec()
    {
        _sc.SkipTrivia();
        int at = _sc.Pos;
        AstNode key = ParseExprSingle();
        bool descending = false;
        if (TryEatKeyword("descending"))
        {
            descending = true;
        }
        else
        {
            TryEatKeyword("ascending");
        }

        bool? greatest = null;
        if (PeekTwoKeywords("empty", "greatest") || PeekTwoKeywords("empty", "least"))
        {
            ExpectKeyword("empty");
            greatest = TryEatKeyword("greatest");
            if (greatest == false)
            {
                ExpectKeyword("least");
            }
        }

        string? collation = null;
        if (TryEatKeyword("collation"))
        {
            collation = ReadUriLiteral();
        }

        return At(new OrderSpecNode(key) { Descending = descending, EmptyGreatest = greatest, Collation = collation }, at);
    }

    // ---- Computed constructors (XQuery 1.0 §3.7.3) ----

    /// <summary>
    /// Whether a computed constructor starts here: <c>element</c>, <c>attribute</c>, <c>processing-instruction</c>
    /// followed by a name and <c>{</c> or by <c>{</c>, or <c>text</c>, <c>comment</c>, <c>document</c> followed by <c>{</c>.
    /// Anything else (<c>text()</c>, a step named <c>element</c>) is not a constructor.
    /// </summary>
    private bool IsComputedConstructorStart(out ConstructorKind kind)
    {
        kind = ConstructorKind.Element;
        if (!_sc.PeekQName(out LexicalName name, out int end) || name.HasPrefix)
        {
            return false;
        }

        bool named;
        switch (name.Local)
        {
            case "element":
                kind = ConstructorKind.Element;
                named = true;
                break;
            case "attribute":
                kind = ConstructorKind.Attribute;
                named = true;
                break;
            case "processing-instruction":
                kind = ConstructorKind.ProcessingInstruction;
                named = true;
                break;
            case "text":
                kind = ConstructorKind.Text;
                named = false;
                break;
            case "comment":
                kind = ConstructorKind.Comment;
                named = false;
                break;
            case "document":
                kind = ConstructorKind.Document;
                named = false;
                break;
            default:
                return false;
        }

        int p = _sc.SkipTriviaFrom(end);
        if (_sc.At(p) == '{')
        {
            return true;
        }

        if (!named)
        {
            return false;
        }

        int q = _sc.ScanNCName(p);
        if (q == p)
        {
            return false;
        }

        if (_sc.At(q) == ':' && _sc.ScanNCName(q + 1) > q + 1)
        {
            q = _sc.ScanNCName(q + 1);
        }

        return _sc.At(_sc.SkipTriviaFrom(q)) == '{';
    }

    private ConstructorNode ParseComputedConstructor(int start, ConstructorKind kind)
    {
        _sc.ReadQName("a constructor keyword");
        LexicalName? name = null;
        AstNode? nameExpression = null;
        string? target = null;
        if (kind is ConstructorKind.Element or ConstructorKind.Attribute or ConstructorKind.ProcessingInstruction)
        {
            if (_sc.TryEat("{"))
            {
                nameExpression = ParseExpr();
                _sc.Expect("}");
            }
            else
            {
                LexicalName written = _sc.ReadQName("a name");
                if (kind == ConstructorKind.ProcessingInstruction)
                {
                    if (written.HasPrefix)
                    {
                        throw Fail("A processing instruction target cannot have a prefix.");
                    }

                    target = written.Local;
                }
                else
                {
                    name = written;
                }
            }
        }

        _sc.Expect("{");
        AstNode? content = null;
        if (_sc.Current != '}')
        {
            content = ParseExpr();
        }
        else if (kind is ConstructorKind.Text or ConstructorKind.Comment or ConstructorKind.Document)
        {
            // XQuery 1.0 requires an expression here; only element, attribute and processing-instruction content may be empty.
            throw Fail("The content of a " + kind.ToString().ToLowerInvariant() + " constructor must not be empty.");
        }

        _sc.Expect("}");
        return At(new ConstructorNode(kind) { Name = name, NameExpression = nameExpression, Target = target, Content = content }, start);
    }

    // ---- Direct constructors (XQuery 1.0 §3.7.1) ----
    //
    // Inside a direct constructor whitespace and "(:" are literal content, so this code reads the text by offset
    // and returns to the trivia-skipping scanner only inside an enclosed expression.

    private bool _boundarySpacePreserve;

    private void SkipRawWhitespace()
    {
        while (XmlChars.IsWhitespace(_sc.At(_sc.Pos)))
        {
            _sc.Pos++;
        }
    }

    private bool LookingAtRaw(string text) =>
        string.CompareOrdinal(_sc.Text, _sc.Pos, text, 0, text.Length) == 0;

    /// <summary>A QName at the current offset, with no whitespace or comment skipped before it.</summary>
    private LexicalName ReadRawQName(string what)
    {
        if (_sc.ScanNCName(_sc.Pos) == _sc.Pos)
        {
            throw Fail("Expected " + what + _sc.Found() + ".");
        }

        return _sc.ReadQName(what);
    }

    /// <summary>Parses a direct constructor starting at <c>&lt;</c>: an element, a comment or a processing instruction.</summary>
    private ConstructorNode ParseDirectConstructor()
    {
        int start = _sc.Pos;
        if (LookingAtRaw("<!--"))
        {
            return ParseDirectComment(start);
        }

        if (LookingAtRaw("<?"))
        {
            return ParseDirectProcessingInstruction(start);
        }

        if (++_depth > _options.MaxNesting)
        {
            throw Fail("The expression is nested too deeply.");
        }

        try
        {
            return ParseDirectElement(start);
        }
        finally
        {
            _depth--;
        }
    }

    private ConstructorNode ParseDirectComment(int start)
    {
        _sc.Pos += 4;
        int end = _sc.Text.IndexOf("-->", _sc.Pos, StringComparison.Ordinal);
        if (end < 0)
        {
            throw _sc.Error("A direct comment constructor is not terminated by '-->'.", start);
        }

        string content = _sc.Text.Substring(_sc.Pos, end - _sc.Pos);
        if (content.Contains("--") || content.EndsWith("-", StringComparison.Ordinal))
        {
            throw _sc.Error("The content of a direct comment constructor must not contain '--'.", start);
        }

        _sc.Pos = end + 3;
        return At(new ConstructorNode(ConstructorKind.Comment) { Content = At(new LiteralNode(StringValue.Of(NormalizeLineEnds(content))), start) }, start);
    }

    private ConstructorNode ParseDirectProcessingInstruction(int start)
    {
        _sc.Pos += 2;
        LexicalName target = ReadRawQName("a processing instruction target");
        if (target.HasPrefix)
        {
            throw _sc.Error("A processing instruction target cannot have a prefix.", start);
        }

        if (string.Equals(target.Local, "xml", StringComparison.OrdinalIgnoreCase))
        {
            throw _sc.Error("A processing instruction cannot have the target 'xml'.", start);
        }

        int end = _sc.Text.IndexOf("?>", _sc.Pos, StringComparison.Ordinal);
        if (end < 0)
        {
            throw _sc.Error("A direct processing instruction constructor is not terminated by '?>'.", start);
        }

        int dataStart = _sc.Pos;
        SkipRawWhitespace();
        if (_sc.Pos == dataStart && _sc.Pos < end)
        {
            throw _sc.Error("A processing instruction target must be followed by whitespace.", start);
        }

        string data = _sc.Pos >= end ? string.Empty : _sc.Text.Substring(_sc.Pos, end - _sc.Pos);
        _sc.Pos = end + 2;
        return At(new ConstructorNode(ConstructorKind.ProcessingInstruction) { Target = target.Local, Content = At(new LiteralNode(StringValue.Of(NormalizeLineEnds(data))), start) }, start);
    }

    private ConstructorNode ParseDirectElement(int start)
    {
        _sc.Pos++;
        LexicalName name = ReadRawQName("an element name");
        var parts = new List<AstNode>();
        var namespaces = new List<KeyValuePair<string, string>>();
        var declaredPrefixes = new HashSet<string>(StringComparer.Ordinal);

        while (true)
        {
            int beforeSpace = _sc.Pos;
            SkipRawWhitespace();
            char c = _sc.At(_sc.Pos);
            if (c == '>' || (c == '/' && _sc.At(_sc.Pos + 1) == '>'))
            {
                break;
            }

            if (_sc.Pos == beforeSpace)
            {
                throw Fail("Expected whitespace, '>' or '/>' in a start tag" + _sc.Found() + ".");
            }

            int attributeStart = _sc.Pos;
            LexicalName attribute = ReadRawQName("an attribute name");
            SkipRawWhitespace();
            if (_sc.At(_sc.Pos) != '=')
            {
                throw Fail("Expected '=' after the attribute name" + _sc.Found() + ".");
            }

            _sc.Pos++;
            SkipRawWhitespace();
            List<AstNode> value = ParseDirectAttributeValue();
            bool enclosed = _attributeValueHadEnclosed;
            if ((!attribute.HasPrefix && attribute.Local == "xmlns") || attribute.Prefix == "xmlns")
            {
                namespaces.Add(DeclarationOf(attribute, value, enclosed, attributeStart, declaredPrefixes));
            }
            else
            {
                parts.Add(At(new ConstructorNode(ConstructorKind.Attribute) { Name = attribute, Parts = value }, attributeStart));
            }
        }

        if (_sc.At(_sc.Pos) == '/')
        {
            _sc.Pos += 2;
        }
        else
        {
            _sc.Pos++;
            ParseDirectContent(name, parts);
        }

        return At(new ConstructorNode(ConstructorKind.Element) { Name = name, Parts = parts, Namespaces = namespaces }, start);
    }

    /// <summary>A namespace declaration attribute: its value is a plain string (XQuery 1.0 §3.7.1.2).</summary>
    private KeyValuePair<string, string> DeclarationOf(LexicalName attribute, List<AstNode> value, bool enclosed, int at, HashSet<string> declared)
    {
        if (enclosed)
        {
            throw Located(ErrorCodes.XQST0022, "The value of a namespace declaration attribute must not contain an enclosed expression.", at);
        }

        string uri = string.Empty;
        foreach (AstNode part in value)
        {
            if (part is LiteralNode literal)
            {
                uri += literal.Value.GetStringValue();
            }
            else
            {
                throw Located(ErrorCodes.XQST0022, "The value of a namespace declaration attribute must not contain an enclosed expression.", at);
            }
        }

        string prefix = attribute.HasPrefix ? attribute.Local : string.Empty;
        if (!declared.Add(prefix))
        {
            throw Located(ErrorCodes.XQST0071, "The namespace prefix '" + prefix + "' is declared twice in one element.", at);
        }

        if (prefix.Length > 0 && uri.Length == 0)
        {
            throw Located(ErrorCodes.XQST0085, "The namespace prefix '" + prefix + "' cannot be bound to the zero-length URI.", at);
        }

        if (prefix == "xmlns" || (prefix == "xml") != (uri == NamespaceUris.Xml) || uri == NamespaceUris.Xmlns)
        {
            throw Located(ErrorCodes.XQST0070, "The namespace declaration for '" + prefix + "' is not allowed.", at);
        }

        return new KeyValuePair<string, string>(prefix, uri);
    }

    private bool _attributeValueHadEnclosed;

    private List<AstNode> ParseDirectAttributeValue()
    {
        _attributeValueHadEnclosed = false;
        char quote = _sc.At(_sc.Pos);
        if (quote != '"' && quote != '\'')
        {
            throw Fail("Expected a quoted attribute value" + _sc.Found() + ".");
        }

        _sc.Pos++;
        var parts = new List<AstNode>();
        var text = new StringBuilder();
        int textStart = _sc.Pos;
        while (true)
        {
            if (_sc.Pos >= _sc.Text.Length)
            {
                throw _sc.Error("An attribute value is not terminated.", textStart);
            }

            char c = _sc.Text[_sc.Pos];
            if (c == quote)
            {
                if (_sc.At(_sc.Pos + 1) == quote)
                {
                    text.Append(quote);
                    _sc.Pos += 2;
                    continue;
                }

                _sc.Pos++;
                break;
            }

            switch (c)
            {
                case '{':
                    if (_sc.At(_sc.Pos + 1) == '{')
                    {
                        text.Append('{');
                        _sc.Pos += 2;
                    }
                    else
                    {
                        FlushText(text, parts, textStart);
                        _attributeValueHadEnclosed = true;
                        parts.Add(ParseEnclosedExpression());
                        textStart = _sc.Pos;
                    }

                    break;
                case '}':
                    if (_sc.At(_sc.Pos + 1) != '}')
                    {
                        throw Fail("A '}' in an attribute value must be written '}}'.");
                    }

                    text.Append('}');
                    _sc.Pos += 2;
                    break;
                case '<':
                    throw Fail("A '<' in an attribute value must be written as '&lt;'.");
                case '&':
                    int i = _sc.Pos;
                    text.Append(ReadReference(ref i));
                    _sc.Pos = i;
                    break;
                case '\r':
                    // A line end is normalized to one space, as is a tab or newline (XML 1.0 §3.3.3).
                    text.Append(' ');
                    _sc.Pos += _sc.At(_sc.Pos + 1) == '\n' ? 2 : 1;
                    break;
                case '\n':
                case '\t':
                    text.Append(' ');
                    _sc.Pos++;
                    break;
                default:
                    text.Append(c);
                    _sc.Pos++;
                    break;
            }
        }

        FlushText(text, parts, textStart);
        return parts;
    }

    private static void FlushText(StringBuilder text, List<AstNode> parts, int at)
    {
        if (text.Length > 0)
        {
            parts.Add(new LiteralNode(StringValue.Of(text.ToString())));
            text.Clear();
        }
    }

    /// <summary><c>typeswitch (operand) (case ($v as)? type return expr)+ default ($v)? return expr</c> (XQuery 1.0 §3.12.1).</summary>
    private TypeswitchNode ParseTypeswitch(int start)
    {
        ExpectKeyword("typeswitch");
        _sc.Expect("(");
        AstNode operand = ParseExpr();
        _sc.Expect(")");
        var cases = new List<TypeswitchCaseNode>();
        while (PeekKeywordNotOperator("case"))
        {
            _sc.SkipTrivia();
            int at = _sc.Pos;
            ExpectKeyword("case");
            LexicalName? variable = null;
            _sc.SkipTrivia();
            if (_sc.Looking("$"))
            {
                _sc.Expect("$");
                variable = _sc.ReadQName("a variable name");
                ExpectKeyword("as");
            }

            SequenceTypeNode type = ParseSequenceType();
            ExpectKeyword("return");
            cases.Add(At(new TypeswitchCaseNode(variable, type, ParseExprSingle()), at));
        }

        if (cases.Count == 0)
        {
            throw Fail("A typeswitch needs at least one 'case' clause" + _sc.Found() + ".");
        }

        _sc.SkipTrivia();
        int defaultAt = _sc.Pos;
        ExpectKeyword("default");
        LexicalName? defaultVariable = null;
        _sc.SkipTrivia();
        if (_sc.Looking("$"))
        {
            _sc.Expect("$");
            defaultVariable = _sc.ReadQName("a variable name");
        }

        ExpectKeyword("return");
        TypeswitchCaseNode defaultCase = At(new TypeswitchCaseNode(defaultVariable, null, ParseExprSingle()), defaultAt);
        return At(new TypeswitchNode(operand, cases, defaultCase), start);
    }

    /// <summary>One or more <c>(# name content #)</c> pragmas, then an optional <c>{ expr }</c> (XQuery 1.0 §3.13, A.1.2).</summary>
    private ExtensionNode ParseExtension(int start)
    {
        var pragmas = new List<LexicalName>();
        while (true)
        {
            _sc.SkipTrivia();
            if (!(_sc.At(_sc.Pos) == '(' && _sc.At(_sc.Pos + 1) == '#'))
            {
                break;
            }

            _sc.Pos += 2;
            while (_sc.Pos < _sc.Text.Length && IsPragmaSpace(_sc.Text[_sc.Pos]))
            {
                _sc.Pos++;
            }

            pragmas.Add(_sc.ReadQName("a pragma name"));
            int close = _sc.Text.IndexOf("#)", _sc.Pos, StringComparison.Ordinal);
            if (close < 0)
            {
                throw Fail("The pragma is not closed with '#)'.");
            }

            if (close > _sc.Pos && !IsPragmaSpace(_sc.Text[_sc.Pos]))
            {
                throw Fail("A pragma name must be followed by white space or '#)'.");
            }

            _sc.Pos = close + 2;
        }

        _sc.SkipTrivia();
        AstNode? expression = null;
        if (_sc.TryEat("{"))
        {
            _sc.SkipTrivia();
            if (!_sc.Looking("}"))
            {
                expression = ParseExpr();
            }

            _sc.Expect("}");
        }
        else
        {
            throw Fail("An extension expression needs '{'" + _sc.Found() + ".");
        }

        return At(new ExtensionNode(pragmas, expression), start);
    }

    private static bool IsPragmaSpace(char c) => c is ' ' or '\t' or '\r' or '\n';

    /// <summary>True at <c>validate {</c>, <c>validate strict {</c> or <c>validate lax {</c>.</summary>
    private bool PeekValidate()
    {
        if (!_sc.PeekQName(out LexicalName name, out int end) || name.HasPrefix || name.Local != "validate")
        {
            return false;
        }

        int after = _sc.SkipTriviaFrom(end);
        if (_sc.At(after) == '{')
        {
            return true;
        }

        int word = after;
        while (_sc.At(word) is >= 'a' and <= 'z')
        {
            word++;
        }

        string text = _sc.Text.Substring(after, word - after);
        return (text == "strict" || text == "lax") && _sc.At(_sc.SkipTriviaFrom(word)) == '{';
    }

    private ValidateNode ParseValidate(int start)
    {
        _sc.ReadQName("a keyword");
        bool strict = true;
        if (TryEatKeyword("lax"))
        {
            strict = false;
        }
        else
        {
            TryEatKeyword("strict");
        }

        _sc.SkipTrivia();
        return At(new ValidateNode(strict, ParseEnclosedExpression()), start);
    }

    /// <summary>An enclosed expression <c>{ Expr }</c> starting at the <c>{</c>.</summary>
    private AstNode ParseEnclosedExpression()
    {
        _sc.Pos++;
        AstNode expression = ParseExpr();
        _sc.Expect("}");
        return expression;
    }

    /// <summary>The content of an element up to and including its end tag (XQuery 1.0 §3.7.1, A.2).</summary>
    private void ParseDirectContent(LexicalName name, List<AstNode> parts)
    {
        var text = new StringBuilder();
        bool protectedText = false;
        int textStart = _sc.Pos;
        while (true)
        {
            if (_sc.Pos >= _sc.Text.Length)
            {
                throw _sc.Error("The element <" + name + "> is not closed.", textStart);
            }

            char c = _sc.Text[_sc.Pos];
            switch (c)
            {
                case '<':
                    if (_sc.At(_sc.Pos + 1) == '/')
                    {
                        FlushContentText(text, ref protectedText, parts, textStart);
                        _sc.Pos += 2;
                        LexicalName closing = ReadRawQName("an element name");
                        SkipRawWhitespace();
                        if (_sc.At(_sc.Pos) != '>')
                        {
                            throw Fail("Expected '>' to end the end tag" + _sc.Found() + ".");
                        }

                        _sc.Pos++;
                        if (closing.Prefix != name.Prefix || closing.Local != name.Local)
                        {
                            throw Fail("The end tag </" + closing + "> does not match the start tag <" + name + ">.");
                        }

                        return;
                    }

                    if (LookingAtRaw("<![CDATA["))
                    {
                        int end = _sc.Text.IndexOf("]]>", _sc.Pos, StringComparison.Ordinal);
                        if (end < 0)
                        {
                            throw Fail("A CDATA section is not terminated by ']]>'.");
                        }

                        text.Append(NormalizeLineEnds(_sc.Text.Substring(_sc.Pos + 9, end - _sc.Pos - 9)));
                        protectedText = true;
                        _sc.Pos = end + 3;
                        break;
                    }

                    FlushContentText(text, ref protectedText, parts, textStart);
                    ConstructorNode child = ParseDirectConstructor();
                    child.IsNestedDirect = true;
                    parts.Add(child);
                    textStart = _sc.Pos;
                    break;
                case '{':
                    if (_sc.At(_sc.Pos + 1) == '{')
                    {
                        text.Append('{');
                        _sc.Pos += 2;
                        protectedText = true;
                    }
                    else
                    {
                        FlushContentText(text, ref protectedText, parts, textStart);
                        parts.Add(ParseEnclosedExpression());
                        textStart = _sc.Pos;
                    }

                    break;
                case '}':
                    if (_sc.At(_sc.Pos + 1) != '}')
                    {
                        throw Fail("A '}' in element content must be written '}}'.");
                    }

                    text.Append('}');
                    _sc.Pos += 2;
                    protectedText = true;
                    break;
                case '&':
                    int i = _sc.Pos;
                    text.Append(ReadReference(ref i));
                    _sc.Pos = i;
                    protectedText = true;
                    break;
                case '\r':
                    text.Append('\n');
                    _sc.Pos += _sc.At(_sc.Pos + 1) == '\n' ? 2 : 1;
                    break;
                default:
                    text.Append(c);
                    _sc.Pos++;
                    break;
            }
        }
    }

    /// <summary>
    /// Ends a run of literal content. A run of only whitespace is boundary whitespace and is dropped under
    /// <c>declare boundary-space strip</c> unless a character reference or CDATA section was part of it (XQuery 1.0 §3.7.1.4).
    /// </summary>
    private void FlushContentText(StringBuilder text, ref bool protectedText, List<AstNode> parts, int at)
    {
        if (text.Length > 0)
        {
            string value = text.ToString();
            if (_boundarySpacePreserve || protectedText || !IsAllWhitespace(value))
            {
                parts.Add(new LiteralNode(StringValue.Of(value)));
            }
        }

        text.Clear();
        protectedText = false;
    }

    private static bool IsAllWhitespace(string s)
    {
        foreach (char ch in s)
        {
            if (!XmlChars.IsWhitespace(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeLineEnds(string s) =>
        s.IndexOf('\r') < 0 ? s : s.Replace("\r\n", "\n").Replace('\r', '\n');
}
