using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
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
            version = ReadUriLiteral();
            if (TryEatKeyword("encoding"))
            {
                encoding = ReadUriLiteral();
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

    private string ReadUriLiteral()
    {
        _sc.SkipTrivia();
        char c = _sc.Current;
        if (c != '"' && c != '\'')
        {
            throw Fail("Expected a string literal" + _sc.Found() + ".");
        }

        return ReadStringLiteral();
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
                return new SetterDeclNode(SetterKind.BoundarySpace, ReadChoice("preserve", "strip"));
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
            if (digits.Length > 0 && int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int cp))
            {
                if (IsXmlChar(cp))
                {
                    return char.ConvertFromUtf32(cp);
                }

                throw Located(ErrorCodes.XQST0090, "The character reference &" + name + "; is not a legal XML character.", start);
            }
        }

        throw _sc.Error("'&" + name + ";' is not a valid reference.", start);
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
}
