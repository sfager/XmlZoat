using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Expressions.Parsing;

/// <summary>
/// Hand-written recursive-descent parser for the XPath expression grammar (XPath 2.0 §A.1, with the
/// XPath 1.0 subset selected by <see cref="LanguageLevel.XPath10"/>). 3.0 syntax such as <c>||</c> and
/// <c>!</c> is rejected with XPST0003 (design.md Section 2).
/// </summary>
internal sealed partial class XPathParser
{
    private static readonly HashSet<string> ReservedFunctionNames = new(StringComparer.Ordinal)
    {
        "attribute", "comment", "document-node", "element", "empty-sequence", "if", "item", "node",
        "processing-instruction", "schema-attribute", "schema-element", "text", "typeswitch",
    };

    private readonly Scanner _sc;
    private readonly ParserOptions _options;
    private readonly bool _is20;
    private readonly bool _isXQuery;
    private int _depth;

    private XPathParser(string source, ParserOptions options)
    {
        _sc = new Scanner(source, options.ModuleUri);
        _options = options;
        _is20 = options.Level != LanguageLevel.XPath10;
        _isXQuery = options.Level == LanguageLevel.XQuery10;
        _sc.AllowComments = _is20;
    }

    /// <summary>Parses a complete expression. Raises <see cref="XmlZoatStaticException"/> (XPST0003) on a syntax error.</summary>
    public static AstNode Parse(string source, ParserOptions? options = null)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        var parser = new XPathParser(source, options ?? new ParserOptions());
        AstNode result = parser.ParseExpr();
        if (!parser._sc.AtEnd)
        {
            throw parser._sc.Error("Unexpected text after the end of the expression" + parser._sc.Found() + ".", parser._sc.Pos);
        }

        return result;
    }

    private T At<T>(T node, int pos)
        where T : AstNode
    {
        _sc.LocationOf(pos, out int line, out int column);
        node.Line = line;
        node.Column = column;
        return node;
    }

    private XmlZoatStaticException Fail(string message) => _sc.Error(message, _sc.Pos);

    // ---- Expr and ExprSingle ----

    private AstNode ParseExpr()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode first = ParseExprSingle();
        if (!_is20 || _sc.Current != ',')
        {
            return first;
        }

        var items = new List<AstNode> { first };
        while (_sc.TryEat(","))
        {
            items.Add(ParseExprSingle());
        }

        return At(new SequenceNode(items), start);
    }

    private AstNode ParseExprSingle()
    {
        if (++_depth > _options.MaxNesting)
        {
            throw Fail("The expression is nested too deeply.");
        }

        try
        {
            _sc.SkipTrivia();
            int start = _sc.Pos;
            if (_is20)
            {
                if (_isXQuery && (PeekKeywordThen("for", '$') || PeekKeywordThen("let", '$')))
                {
                    return ParseFlwor(start);
                }

                if (_isXQuery && PeekKeywordThen("typeswitch", '('))
                {
                    return ParseTypeswitch(start);
                }

                if (PeekKeywordThen("for", '$'))
                {
                    return ParseFor(start);
                }

                if (PeekKeywordThen("some", '$'))
                {
                    return ParseQuantified(start, every: false);
                }

                if (PeekKeywordThen("every", '$'))
                {
                    return ParseQuantified(start, every: true);
                }

                if (PeekKeywordThen("if", '('))
                {
                    return ParseIf(start);
                }
            }

            return ParseOr();
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>True if the next token is the unprefixed name <paramref name="keyword"/> and the character after it is <paramref name="next"/>.</summary>
    private bool PeekKeywordThen(string keyword, char next)
    {
        if (!_sc.PeekQName(out LexicalName name, out int end) || name.HasPrefix || name.Local != keyword)
        {
            return false;
        }

        return _sc.At(_sc.SkipTriviaFrom(end)) == next;
    }

    private bool TryEatKeyword(string keyword)
    {
        if (!_sc.PeekQName(out LexicalName name, out int end) || name.HasPrefix || name.Local != keyword)
        {
            return false;
        }

        _sc.Pos = end;
        return true;
    }

    private void ExpectKeyword(string keyword)
    {
        if (!TryEatKeyword(keyword))
        {
            throw Fail("Expected '" + keyword + "'" + _sc.Found() + ".");
        }
    }

    private ForNode ParseFor(int start)
    {
        ExpectKeyword("for");
        List<BindingNode> bindings = ParseBindings();
        ExpectKeyword("return");
        return At(new ForNode(bindings, ParseExprSingle()), start);
    }

    private QuantifiedNode ParseQuantified(int start, bool every)
    {
        ExpectKeyword(every ? "every" : "some");
        List<BindingNode> bindings = ParseBindings();
        ExpectKeyword("satisfies");
        return At(new QuantifiedNode(every, bindings, ParseExprSingle()), start);
    }

    private List<BindingNode> ParseBindings()
    {
        var bindings = new List<BindingNode>();
        do
        {
            _sc.SkipTrivia();
            int at = _sc.Pos;
            _sc.Expect("$");
            LexicalName variable = _sc.ReadQName("a variable name");
            SequenceTypeNode? type = _isXQuery && TryEatKeyword("as") ? ParseSequenceType() : null;
            ExpectKeyword("in");
            bindings.Add(At(new BindingNode(variable, ParseExprSingle()) { Type = type }, at));
        }
        while (_sc.TryEat(","));
        return bindings;
    }

    private IfNode ParseIf(int start)
    {
        ExpectKeyword("if");
        _sc.Expect("(");
        AstNode condition = ParseExpr();
        _sc.Expect(")");
        ExpectKeyword("then");
        AstNode then = ParseExprSingle();
        ExpectKeyword("else");
        return At(new IfNode(condition, then, ParseExprSingle()), start);
    }

    // ---- Operators, lowest precedence first ----

    private AstNode ParseOr()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseAnd();
        while (TryEatKeyword("or"))
        {
            left = At(new BinaryNode(BinaryOperator.Or, left, ParseAnd()), start);
        }

        return left;
    }

    private AstNode ParseAnd()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseComparison();
        while (TryEatKeyword("and"))
        {
            left = At(new BinaryNode(BinaryOperator.And, left, ParseComparison()), start);
        }

        return left;
    }

    private AstNode ParseComparison()
    {
        if (!_is20)
        {
            return ParseEquality10();
        }

        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseRange();
        if (TryComparisonOperator(out BinaryOperator op))
        {
            return At(new BinaryNode(op, left, ParseRange()), start);
        }

        return left;
    }

    /// <summary>XPath 1.0 §3.4: equality operators are left-associative and bind looser than the relational ones, which are left-associative too.</summary>
    private AstNode ParseEquality10()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseRelational10();
        while (TryComparison10(equality: true, out BinaryOperator op))
        {
            left = At(new BinaryNode(op, left, ParseRelational10()), start);
        }

        return left;
    }

    private AstNode ParseRelational10()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseRange();
        while (TryComparison10(equality: false, out BinaryOperator op))
        {
            left = At(new BinaryNode(op, left, ParseRange()), start);
        }

        return left;
    }

    /// <summary>Reads the next comparison operator if it belongs to the requested precedence level; otherwise leaves the position unchanged.</summary>
    private bool TryComparison10(bool equality, out BinaryOperator op)
    {
        _sc.SkipTrivia();
        int save = _sc.Pos;
        if (TryComparisonOperator(out op))
        {
            bool isEquality = op == BinaryOperator.GeneralEq || op == BinaryOperator.GeneralNe;
            if (isEquality == equality)
            {
                return true;
            }
        }

        _sc.Pos = save;
        return false;
    }

    private bool TryComparisonOperator(out BinaryOperator op)
    {
        op = default;
        if (_is20 && _sc.TryEat("<<"))
        {
            op = BinaryOperator.Precedes;
        }
        else if (_is20 && _sc.TryEat(">>"))
        {
            op = BinaryOperator.Follows;
        }
        else if (_sc.TryEat("!="))
        {
            op = BinaryOperator.GeneralNe;
        }
        else if (_sc.TryEat("<="))
        {
            op = BinaryOperator.GeneralLe;
        }
        else if (_sc.TryEat(">="))
        {
            op = BinaryOperator.GeneralGe;
        }
        else if (_sc.TryEat("="))
        {
            op = BinaryOperator.GeneralEq;
        }
        else if (_sc.TryEat("<"))
        {
            op = BinaryOperator.GeneralLt;
        }
        else if (_sc.TryEat(">"))
        {
            op = BinaryOperator.GeneralGt;
        }
        else if (_is20 && TryEatKeyword("eq"))
        {
            op = BinaryOperator.ValueEq;
        }
        else if (_is20 && TryEatKeyword("ne"))
        {
            op = BinaryOperator.ValueNe;
        }
        else if (_is20 && TryEatKeyword("lt"))
        {
            op = BinaryOperator.ValueLt;
        }
        else if (_is20 && TryEatKeyword("le"))
        {
            op = BinaryOperator.ValueLe;
        }
        else if (_is20 && TryEatKeyword("gt"))
        {
            op = BinaryOperator.ValueGt;
        }
        else if (_is20 && TryEatKeyword("ge"))
        {
            op = BinaryOperator.ValueGe;
        }
        else if (_is20 && TryEatKeyword("is"))
        {
            op = BinaryOperator.Is;
        }
        else
        {
            return false;
        }

        return true;
    }

    private AstNode ParseRange()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseAdditive();
        if (_is20 && TryEatKeyword("to"))
        {
            return At(new BinaryNode(BinaryOperator.To, left, ParseAdditive()), start);
        }

        return left;
    }

    private AstNode ParseAdditive()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseMultiplicative();
        while (true)
        {
            char c = _sc.Current;
            if (c == '+')
            {
                _sc.Pos++;
                left = At(new BinaryNode(BinaryOperator.Add, left, ParseMultiplicative()), start);
            }
            else if (c == '-')
            {
                _sc.Pos++;
                left = At(new BinaryNode(BinaryOperator.Subtract, left, ParseMultiplicative()), start);
            }
            else
            {
                return left;
            }
        }
    }

    private AstNode ParseMultiplicative()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseUnion();
        while (true)
        {
            BinaryOperator op;
            if (_sc.Current == '*')
            {
                _sc.Pos++;
                op = BinaryOperator.Multiply;
            }
            else if (TryEatKeyword("div"))
            {
                op = BinaryOperator.Divide;
            }
            else if (_is20 && TryEatKeyword("idiv"))
            {
                op = BinaryOperator.IntegerDivide;
            }
            else if (TryEatKeyword("mod"))
            {
                op = BinaryOperator.Modulo;
            }
            else
            {
                return left;
            }

            left = At(new BinaryNode(op, left, ParseUnion()), start);
        }
    }

    private AstNode ParseUnion()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = _is20 ? ParseIntersectExcept() : ParseUnary();
        while (true)
        {
            if (_sc.Current == '|')
            {
                _sc.Pos++;
            }
            else if (!(_is20 && TryEatKeyword("union")))
            {
                return left;
            }

            left = At(new BinaryNode(BinaryOperator.Union, left, _is20 ? ParseIntersectExcept() : ParseUnary()), start);
        }
    }

    private AstNode ParseIntersectExcept()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode left = ParseInstanceOf();
        while (true)
        {
            BinaryOperator op;
            if (TryEatKeyword("intersect"))
            {
                op = BinaryOperator.Intersect;
            }
            else if (TryEatKeyword("except"))
            {
                op = BinaryOperator.Except;
            }
            else
            {
                return left;
            }

            left = At(new BinaryNode(op, left, ParseInstanceOf()), start);
        }
    }

    private AstNode ParseInstanceOf()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode operand = ParseTreat();
        if (TryEatKeyword("instance"))
        {
            ExpectKeyword("of");
            return At(new TypeOperatorNode(TypeOperator.InstanceOf, operand, ParseSequenceType()), start);
        }

        return operand;
    }

    private AstNode ParseTreat()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode operand = ParseCastable();
        if (TryEatKeyword("treat"))
        {
            ExpectKeyword("as");
            return At(new TypeOperatorNode(TypeOperator.TreatAs, operand, ParseSequenceType()), start);
        }

        return operand;
    }

    private AstNode ParseCastable()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode operand = ParseCast();
        if (TryEatKeyword("castable"))
        {
            ExpectKeyword("as");
            return At(new TypeOperatorNode(TypeOperator.CastableAs, operand, ParseSingleType()), start);
        }

        return operand;
    }

    private AstNode ParseCast()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        AstNode operand = ParseUnary();
        if (TryEatKeyword("cast"))
        {
            ExpectKeyword("as");
            return At(new TypeOperatorNode(TypeOperator.CastAs, operand, ParseSingleType()), start);
        }

        return operand;
    }

    private AstNode ParseUnary()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        int signs = 0;
        bool negate = false;
        while (true)
        {
            char c = _sc.Current;
            if (c == '-')
            {
                negate = !negate;
            }
            else if (c != '+' || !_is20)
            {
                break;
            }

            signs++;
            _sc.Pos++;
        }

        AstNode operand = ParseValue();
        return signs == 0 ? operand : At(new UnaryNode(negate, operand), start);
    }

    /// <summary>
    /// <c>ValueExpr ::= ValidateExpr | PathExpr | ExtensionExpr</c> (XQuery 1.0 A.1): <c>validate</c> and an extension expression are not steps,
    /// so no <c>/</c> or predicate can follow either. In XPath there are only paths.
    /// </summary>
    private AstNode ParseValue()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        if (_isXQuery && _sc.Current == '(' && _sc.At(_sc.Pos + 1) == '#')
        {
            return ParseExtension(start);
        }

        return _isXQuery && PeekValidate() ? ParseValidate(start) : ParsePath();
    }

    // ---- Paths ----

    private AstNode ParsePath()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        if (_sc.TryEat("//"))
        {
            if (!CanStartStep())
            {
                throw Fail("Expected a step after '//'" + _sc.Found() + ".");
            }

            AstNode left = At(new PathNode(At(new RootNode(), start), DescendantOrSelfStep(start)), start);
            return ParseRelativePath(left, start);
        }

        if (_sc.TryEat("/"))
        {
            AstNode root = At(new RootNode(), start);
            return CanStartStep() ? ParseRelativePath(root, start) : root;
        }

        return ParseRelativePath(null, start);
    }

    /// <summary>Whether the next token can begin a step, which decides the "leading lone slash" case (XPath 2.0 §A.1.2).</summary>
    private bool CanStartStep()
    {
        _sc.SkipTrivia();
        char c = _sc.Current;
        // In XQuery a "<" after a lone slash starts a direct constructor, never a comparison (xgc:leading-lone-slash).
        return (_isXQuery && c == '<') || (c >= '0' && c <= '9') || c == '*' || c == '@' || c == '.' || c == '$' || c == '(' || c == '"' || c == '\''
            || (c != '\0' && _sc.ScanNCName(_sc.Pos) > _sc.Pos);
    }

    private AxisStepNode DescendantOrSelfStep(int pos) =>
        At(new AxisStepNode(AxisKind.DescendantOrSelf, At(new KindTestNode(KindTestKind.AnyKind), pos), Array.Empty<AstNode>()), pos);

    private AstNode ParseRelativePath(AstNode? left, int start)
    {
        AstNode current = left is null ? ParseStep() : At(new PathNode(left, ParseLaterStep()), start);
        while (true)
        {
            if (_sc.TryEat("//"))
            {
                AstNode expanded = At(new PathNode(current, DescendantOrSelfStep(_sc.Pos)), start);
                current = At(new PathNode(expanded, ParseLaterStep()), start);
            }
            else if (_sc.Current == '/')
            {
                _sc.Pos++;
                current = At(new PathNode(current, ParseLaterStep()), start);
            }
            else
            {
                return current;
            }
        }
    }

    /// <summary>A step after the first: XPath 1.0 allows only axis steps there (a filter expression can only start a path, XPath 1.0 §3.3).</summary>
    private AstNode ParseLaterStep()
    {
        if (!_is20)
        {
            _sc.SkipTrivia();
            char c = _sc.Current;
            bool startsPrimary = (c >= '0' && c <= '9') || c == '"' || c == '\'' || c == '$' || c == '('
                || (c == '.' && _sc.At(_sc.Pos + 1) >= '0' && _sc.At(_sc.Pos + 1) <= '9');
            if (!startsPrimary && _sc.PeekQName(out LexicalName name, out int end))
            {
                int after = _sc.SkipTriviaFrom(end);
                startsPrimary = _sc.At(after) == '(' && !(!name.HasPrefix && IsKindTestName(name.Local));
            }

            if (startsPrimary)
            {
                throw _sc.Error("Only an axis step can follow '/' in XPath 1.0.", _sc.Pos);
            }
        }

        return ParseStep();
    }

    private AstNode ParseStep()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        char c = _sc.Current;

        if (c == '@')
        {
            _sc.Pos++;
            return FinishAxisStep(start, AxisKind.Attribute, ParseNodeTest());
        }

        if (c == '.' && _sc.At(_sc.Pos + 1) == '.')
        {
            _sc.Pos += 2;
            return FinishAxisStep(start, AxisKind.Parent, At(new KindTestNode(KindTestKind.AnyKind), start));
        }

        // An extension expression is not a step (see ParseValue).
        if (_isXQuery && c == '(' && _sc.At(_sc.Pos + 1) == '#')
        {
            throw _sc.Error("An extension expression cannot be a step of a path.", start);
        }

        if ((c >= '0' && c <= '9') || c == '.' || c == '"' || c == '\'' || c == '$' || c == '(')
        {
            return FinishFilter(start, ParsePrimary());
        }

        if (_isXQuery && (PeekKeywordThen("ordered", '{') || PeekKeywordThen("unordered", '{')))
        {
            _sc.ReadQName("a keyword");
            _sc.SkipTrivia();
            return FinishFilter(start, ParseEnclosedExpression());
        }

        if (_isXQuery && c == '<')
        {
            int constructorStart = _sc.Pos;
            return FinishFilter(constructorStart, ParseDirectConstructor());
        }

        if (_isXQuery && IsComputedConstructorStart(out ConstructorKind constructorKind))
        {
            return FinishFilter(start, ParseComputedConstructor(start, constructorKind));
        }

        if (c == '*')
        {
            NodeTestNode test = ParseNodeTest();
            return FinishAxisStep(start, DefaultAxis(test), test, implicitAxis: true);
        }

        if (_sc.PeekQName(out LexicalName name, out int end))
        {
            int after = _sc.SkipTriviaFrom(end);
            if (!name.HasPrefix && _sc.At(after) == ':' && _sc.At(after + 1) == ':')
            {
                AxisKind axis = AxisFromName(name.Local, start);
                _sc.Pos = after + 2;
                return FinishAxisStep(start, axis, ParseNodeTest());
            }

            if (_sc.At(after) == '(' && !(!name.HasPrefix && IsKindTestName(name.Local)))
            {
                return FinishFilter(start, ParsePrimary());
            }

            NodeTestNode test = ParseNodeTest();
            return FinishAxisStep(start, DefaultAxis(test), test, implicitAxis: true);
        }

        // prefix:* starts like a QName that PeekQName rejects; ParseNodeTest handles it.
        if (c != '\0' && _sc.ScanNCName(_sc.Pos) > _sc.Pos)
        {
            NodeTestNode test = ParseNodeTest();
            return FinishAxisStep(start, DefaultAxis(test), test, implicitAxis: true);
        }

        throw Fail("Expected an expression" + _sc.Found() + ".");
    }

    private static AxisKind DefaultAxis(NodeTestNode test) =>
        test is KindTestNode k && (k.Kind == KindTestKind.Attribute || k.Kind == KindTestKind.SchemaAttribute) ? AxisKind.Attribute : AxisKind.Child;

    private AxisKind AxisFromName(string name, int pos)
    {
        switch (name)
        {
            case "child": return AxisKind.Child;
            case "descendant": return AxisKind.Descendant;
            case "attribute": return AxisKind.Attribute;
            case "self": return AxisKind.Self;
            case "descendant-or-self": return AxisKind.DescendantOrSelf;
            case "following-sibling": return AxisKind.FollowingSibling;
            case "following": return AxisKind.Following;
            case "parent": return AxisKind.Parent;
            case "ancestor": return AxisKind.Ancestor;
            case "preceding-sibling": return AxisKind.PrecedingSibling;
            case "preceding": return AxisKind.Preceding;
            case "ancestor-or-self": return AxisKind.AncestorOrSelf;
            case "namespace":
                // The XQuery 1.0 grammar has no namespace axis (XQuery 1.0 §3.2.1.1, A.1.2).
                if (_options.Level == LanguageLevel.XQuery10)
                {
                    throw _sc.Error("The namespace axis is not supported in XQuery 1.0.", pos);
                }

                return AxisKind.Namespace;
            default: throw _sc.Error("'" + name + "' is not an axis name.", pos);
        }
    }

    private AxisStepNode FinishAxisStep(int start, AxisKind axis, NodeTestNode test, bool implicitAxis = false) =>
        At(new AxisStepNode(axis, test, ParsePredicates()) { ImplicitAxis = implicitAxis }, start);

    private AstNode FinishFilter(int start, AstNode primary)
    {
        IReadOnlyList<AstNode> predicates = ParsePredicates();
        return predicates.Count == 0 ? primary : At(new FilterNode(primary, predicates), start);
    }

    private IReadOnlyList<AstNode> ParsePredicates()
    {
        List<AstNode>? list = null;
        while (_sc.Current == '[')
        {
            _sc.Pos++;
            list ??= new List<AstNode>();
            list.Add(ParseExpr());
            _sc.Expect("]");
        }

        return list is null ? Array.Empty<AstNode>() : list;
    }

    // ---- Node tests ----

    private bool IsKindTestName(string local)
    {
        switch (local)
        {
            case "node":
            case "text":
            case "comment":
            case "processing-instruction":
                return true;
            case "document-node":
            case "element":
            case "attribute":
            case "schema-element":
            case "schema-attribute":
                return _is20;
            default:
                return false;
        }
    }

    private NodeTestNode ParseNodeTest()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        if (_sc.Current == '*')
        {
            _sc.Pos++;
            int localEnd = _sc.At(_sc.Pos) == ':' ? _sc.ScanNCName(_sc.Pos + 1) : 0;
            if (localEnd > _sc.Pos + 1)
            {
                if (!_is20)
                {
                    throw _sc.Error("The '*:name' name test is not available in XPath 1.0.", start);
                }

                string local = _sc.Text.Substring(_sc.Pos + 1, localEnd - _sc.Pos - 1);
                _sc.Pos = localEnd;
                return At(new NameTestNode(null, local), start);
            }

            return At(new NameTestNode(null, null), start);
        }

        int first = _sc.ScanNCName(_sc.Pos);
        if (first == _sc.Pos)
        {
            throw Fail("Expected a node test" + _sc.Found() + ".");
        }

        if (_sc.At(first) == ':' && _sc.At(first + 1) == '*')
        {
            string prefix = _sc.Text.Substring(_sc.Pos, first - _sc.Pos);
            _sc.Pos = first + 2;
            return At(new NameTestNode(prefix, null), start);
        }

        _sc.PeekQName(out LexicalName name, out int nameEnd);
        if (!name.HasPrefix && IsKindTestName(name.Local) && _sc.At(_sc.SkipTriviaFrom(nameEnd)) == '(')
        {
            _sc.Pos = nameEnd;
            return ParseKindTest(name.Local, start);
        }

        _sc.Pos = nameEnd;
        return At(new NameTestNode(name.Prefix, name.Local), start);
    }

    /// <summary>Parses the parenthesised part of a kind test; the keyword has been consumed.</summary>
    private KindTestNode ParseKindTest(string keyword, int start)
    {
        _sc.Expect("(");
        KindTestNode result;
        switch (keyword)
        {
            case "node":
                result = new KindTestNode(KindTestKind.AnyKind);
                break;
            case "text":
                result = new KindTestNode(KindTestKind.Text);
                break;
            case "comment":
                result = new KindTestNode(KindTestKind.Comment);
                break;
            case "processing-instruction":
            {
                string? target = null;
                char c = _sc.Current;
                if (c == '"' || c == '\'')
                {
                    target = ReadStringLiteral().Trim(' ', '\t', '\r', '\n');
                }
                else if (_is20 && _sc.ScanNCName(_sc.Pos) > _sc.Pos)
                {
                    int end = _sc.ScanNCName(_sc.Pos);
                    target = _sc.Text.Substring(_sc.Pos, end - _sc.Pos);
                    _sc.Pos = end;
                }

                result = new KindTestNode(KindTestKind.ProcessingInstruction) { PITarget = target };
                break;
            }

            case "document-node":
            {
                KindTestNode? inner = null;
                if (_sc.Current != ')')
                {
                    if (!_sc.PeekQName(out LexicalName innerName, out int innerEnd) || innerName.HasPrefix || (innerName.Local != "element" && innerName.Local != "schema-element"))
                    {
                        throw Fail("Expected element(...) or schema-element(...)" + _sc.Found() + ".");
                    }

                    _sc.Pos = innerEnd;
                    inner = ParseKindTest(innerName.Local, start);
                }

                result = new KindTestNode(KindTestKind.Document) { Inner = inner };
                break;
            }

            case "element":
            case "attribute":
                result = ParseElementOrAttributeTest(keyword == "element");
                break;
            case "schema-element":
            case "schema-attribute":
            {
                LexicalName name = _sc.ReadQName("a declaration name");
                result = new KindTestNode(keyword == "schema-element" ? KindTestKind.SchemaElement : KindTestKind.SchemaAttribute) { Name = name };
                break;
            }

            default:
                throw Fail("Unknown kind test '" + keyword + "'.");
        }

        _sc.Expect(")");
        return At(result, start);
    }

    private KindTestNode ParseElementOrAttributeTest(bool isElement)
    {
        KindTestKind kind = isElement ? KindTestKind.Element : KindTestKind.Attribute;
        if (_sc.Current == ')')
        {
            return new KindTestNode(kind);
        }

        LexicalName? name = null;
        if (_sc.Current == '*')
        {
            _sc.Pos++;
        }
        else
        {
            name = _sc.ReadQName("a name or '*'");
        }

        LexicalName? type = null;
        bool nillable = false;
        if (_sc.TryEat(","))
        {
            type = _sc.ReadQName("a type name");
            if (isElement && _sc.Current == '?')
            {
                _sc.Pos++;
                nillable = true;
            }
        }

        return new KindTestNode(kind) { Name = name, TypeName = type, Nillable = nillable };
    }

    // ---- Sequence types ----

    private SequenceTypeNode ParseSingleType()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        LexicalName name = _sc.ReadQName("an atomic type name");
        bool optional = false;
        if (_sc.Current == '?')
        {
            _sc.Pos++;
            optional = true;
        }

        return At(
            new SequenceTypeNode
            {
                ItemType = At(new ItemTypeNode { AtomicType = name }, start),
                Occurrence = optional ? Occurrence.ZeroOrOne : Occurrence.ExactlyOne,
            },
            start);
    }

    private SequenceTypeNode ParseSequenceType()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        if (PeekKeywordThen("empty-sequence", '('))
        {
            ExpectKeyword("empty-sequence");
            _sc.Expect("(");
            _sc.Expect(")");
            return At(new SequenceTypeNode { IsEmptySequence = true }, start);
        }

        ItemTypeNode item = ParseItemType();
        Occurrence occurrence = Occurrence.ExactlyOne;
        switch (_sc.Current)
        {
            case '?':
                occurrence = Occurrence.ZeroOrOne;
                _sc.Pos++;
                break;
            case '*':
                occurrence = Occurrence.ZeroOrMore;
                _sc.Pos++;
                break;
            case '+':
                occurrence = Occurrence.OneOrMore;
                _sc.Pos++;
                break;
        }

        return At(new SequenceTypeNode { ItemType = item, Occurrence = occurrence }, start);
    }

    private ItemTypeNode ParseItemType()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        if (!_sc.PeekQName(out LexicalName name, out int end))
        {
            throw Fail("Expected a type" + _sc.Found() + ".");
        }

        if (!name.HasPrefix && _sc.At(_sc.SkipTriviaFrom(end)) == '(')
        {
            if (name.Local == "item")
            {
                _sc.Pos = end;
                _sc.Expect("(");
                _sc.Expect(")");
                return At(new ItemTypeNode { IsAnyItem = true }, start);
            }

            if (IsKindTestName(name.Local))
            {
                _sc.Pos = end;
                return At(new ItemTypeNode { KindTest = ParseKindTest(name.Local, start) }, start);
            }

            throw Fail("'" + name.Local + "' is not a valid item type.");
        }

        _sc.Pos = end;
        return At(new ItemTypeNode { AtomicType = name }, start);
    }

    // ---- Primary expressions ----

    private AstNode ParsePrimary()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        char c = _sc.Current;

        if (c == '"' || c == '\'')
        {
            return At(new LiteralNode(StringValue.Of(ReadStringLiteral())), start);
        }

        if ((c >= '0' && c <= '9') || (c == '.' && _sc.At(_sc.Pos + 1) >= '0' && _sc.At(_sc.Pos + 1) <= '9'))
        {
            return ParseNumber(start);
        }

        if (c == '.')
        {
            _sc.Pos++;
            return At(new ContextItemNode(), start);
        }

        if (c == '$')
        {
            _sc.Pos++;
            return At(new VarRefNode(_sc.ReadQName("a variable name")), start);
        }

        if (c == '(')
        {
            _sc.Pos++;
            if (_sc.Current == ')')
            {
                if (!_is20)
                {
                    throw Fail("The empty sequence '()' is not available in XPath 1.0.");
                }

                _sc.Pos++;
                return At(new SequenceNode(Array.Empty<AstNode>()), start);
            }

            AstNode inner = ParseExpr();
            _sc.Expect(")");
            return inner;
        }

        LexicalName name = _sc.ReadQName("an expression");
        if (!name.HasPrefix && ReservedFunctionNames.Contains(name.Local))
        {
            throw _sc.Error("'" + name.Local + "' is a reserved function name.", start);
        }

        _sc.Expect("(");
        var args = new List<AstNode>();
        if (!_sc.TryEat(")"))
        {
            do
            {
                args.Add(ParseExprSingle());
            }
            while (_sc.TryEat(","));
            _sc.Expect(")");
        }

        return At(new FunctionCallNode(name, args), start);
    }

    private string ReadStringLiteral()
    {
        _sc.SkipTrivia();
        int start = _sc.Pos;
        char quote = _sc.Text[start];
        var sb = new System.Text.StringBuilder();
        int i = start + 1;
        while (true)
        {
            if (i >= _sc.Text.Length)
            {
                throw _sc.Error("Unterminated string literal.", start);
            }

            char ch = _sc.Text[i];
            if (ch == quote)
            {
                if (_is20 && _sc.At(i + 1) == quote)
                {
                    sb.Append(quote);
                    i += 2;
                    continue;
                }

                _sc.Pos = i + 1;
                return sb.ToString();
            }

            if (ch == '&' && _isXQuery)
            {
                sb.Append(ReadReference(ref i));
                continue;
            }

            sb.Append(ch);
            i++;
        }
    }

    private LiteralNode ParseNumber(int start)
    {
        string text = _sc.Text;
        int i = start;
        bool digitsBefore = false, dot = false, exponent = false;
        while (_sc.At(i) >= '0' && _sc.At(i) <= '9')
        {
            i++;
            digitsBefore = true;
        }

        if (_sc.At(i) == '.')
        {
            dot = true;
            i++;
            while (_sc.At(i) >= '0' && _sc.At(i) <= '9')
            {
                i++;
            }
        }

        if (_is20 && (_sc.At(i) == 'e' || _sc.At(i) == 'E') && (digitsBefore || dot))
        {
            int j = i + 1;
            if (_sc.At(j) == '+' || _sc.At(j) == '-')
            {
                j++;
            }

            if (_sc.At(j) >= '0' && _sc.At(j) <= '9')
            {
                while (_sc.At(j) >= '0' && _sc.At(j) <= '9')
                {
                    j++;
                }

                i = j;
                exponent = true;
            }
        }

        _sc.Pos = i;
        if (i < text.Length && _sc.ScanNCName(i) > i)
        {
            throw Fail("A numeric literal must be followed by whitespace or an operator before a name.");
        }

        string lexical = text.Substring(start, i - start);
        AtomicType type = exponent ? BuiltInTypes.Double : dot ? BuiltInTypes.Decimal : BuiltInTypes.Integer;
        try
        {
            return At(new LiteralNode(AtomicCaster.CastString(lexical, type, CastContext.Default)), start);
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName != "FOAR0002")
        {
            throw _sc.Error("The numeric literal '" + lexical + "' is out of range: " + ex.Message, start);
        }
    }
}
