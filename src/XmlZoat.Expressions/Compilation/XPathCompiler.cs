using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Compilation;

/// <summary>An expression ready to evaluate, with the size of the variable frame it needs.</summary>
internal sealed class CompiledExpression
{
    public CompiledExpression(Expression root, int slotCount, StaticContext context, GlobalVariable[]? globals = null, KeyValuePair<XdmQName, string>[]? options = null)
    {
        Options = options ?? Array.Empty<KeyValuePair<XdmQName, string>>();
        Globals = globals ?? Array.Empty<GlobalVariable>();
        Root = root;
        SlotCount = slotCount;
        Context = context;
    }

    /// <summary>The <c>declare option</c> declarations of the module, such as the serialization parameters (XQuery 1.0 §4.16).</summary>
    public KeyValuePair<XdmQName, string>[] Options { get; }

    /// <summary>The variables declared in the prolog of an XQuery module, in declaration order.</summary>
    public GlobalVariable[] Globals { get; }

    /// <summary>The executable expression tree.</summary>
    public Expression Root { get; }

    /// <summary>The variable frame size: external variables first, then those bound inside the expression.</summary>
    public int SlotCount { get; }

    /// <summary>The static context it was compiled against.</summary>
    public StaticContext Context { get; }

    /// <summary>Creates a dynamic context with a frame of the right size.</summary>
    public DynamicContext CreateDynamicContext()
    {
        var context = new DynamicContext(SlotCount)
        {
            DefaultCollation = Context.DefaultCollation,
            StaticBaseUri = Context.BaseUri,
            Collations = Context.Collations,
            CollectionResolver = Context.CollectionResolver,
            XInclude = Context.XInclude,
        };
        if (Context.ResourceResolver is not null)
        {
            context.ResourceResolver = Context.ResourceResolver;
        }

        if (Globals.Length > 0)
        {
            context.SetGlobals(Globals);
        }

        return context;
    }

    /// <summary>Evaluates to an array of items.</summary>
    public Item[] Evaluate(DynamicContext context)
    {
        context.EnsureSlots(SlotCount);
        context.InitializeGlobals();
        return Root.Iterate(context).ToArray();
    }
}

/// <summary>
/// Turns an AST into an executable expression tree: resolves names against the static context, binds
/// variables to frame slots, infers static types and applies the first optimiser rewrites
/// (design.md Section 8, "Static analysis").
/// </summary>
internal sealed partial class XPathCompiler
{
    /// <summary>The deepest AST the compiler will walk, so a hostile expression raises an error instead of overflowing the stack.</summary>
    public const int MaxDepth = 1000;

    /// <summary>The most items a context-free expression may produce and still be pre-evaluated into a constant.</summary>
    private const int MaxFoldedItems = 256;

    private readonly StaticContext _context;
    private readonly List<ScopeEntry> _scope = new();
    private int _nextSlot;
    private int _maxSlot;
    private int _depth;

    // Prolog variables (XQuery 1.0 §4.14): visible to every function, and to initializers declared after them.
    private readonly ModuleGraph _graph;
    private readonly List<GlobalVariable> _globalDefinitions;
    private readonly List<int> _globalCodes;
    private int _globalVisible;

    private readonly struct ScopeEntry
    {
        public ScopeEntry(int nameCode, int slot, SequenceType type)
        {
            NameCode = nameCode;
            Slot = slot;
            Type = type;
        }

        public int NameCode { get; }

        public int Slot { get; }

        public SequenceType Type { get; }
    }

    private XPathCompiler(StaticContext context, ModuleGraph? graph = null)
    {
        _context = context;
        _graph = graph ?? new ModuleGraph(context);
        _globalDefinitions = _graph.Globals;
        _globalCodes = _graph.Codes;
        _dependencies = _graph.Dependencies;
        _prologVariables = _graph.PrologVariables;
        foreach (StaticContext.ExternalVariable v in context.ExternalVariables)
        {
            _scope.Add(new ScopeEntry(v.NameCode, v.Slot, v.Type));
        }

        _nextSlot = _maxSlot = context.ExternalVariables.Count;
    }

    /// <summary>Parses a sequence type written as in an <c>as</c> attribute, such as <c>xs:integer*</c>, against <paramref name="context"/>.</summary>
    public static SequenceType CompileSequenceType(string text, StaticContext context)
    {
        AstNode ast = XPathParser.Parse("() instance of " + text, new ParserOptions { Level = context.Level });
        return ast is TypeOperatorNode op
            ? new XPathCompiler(context).CompileSequenceType(op.Type)
            : throw ErrorCodes.CreateException(ErrorCodes.XPST0003, "'" + text + "' is not a sequence type.");
    }

    /// <summary>Parses and compiles <paramref name="source"/>.</summary>
    public static CompiledExpression Compile(string source, StaticContext context)
    {
        AstNode ast = XPathParser.Parse(source, new ParserOptions { Level = context.Level, ModuleUri = context.BaseUri });
        return Compile(ast, context);
    }

    /// <summary>Compiles a parsed expression.</summary>
    public static CompiledExpression Compile(AstNode ast, StaticContext context)
    {
        var compiler = new XPathCompiler(context);
        Expression root = compiler.Compile(ast);
        return new CompiledExpression(root, compiler._maxSlot, context);
    }

    private Expression Compile(AstNode node)
    {
        if (++_depth > MaxDepth)
        {
            throw _context.StaticError(ErrorCodes.XPST0003, "The expression is nested too deeply to compile.", node);
        }

        try
        {
            // The count above is a fixed limit; the stack a level needs varies by build and thread, so also ask the runtime.
            try
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
            }
            catch (InsufficientExecutionStackException)
            {
                throw _context.StaticError(ErrorCodes.XPST0003, "The expression is nested too deeply to compile.", node);
            }

            return Fold(CompileCore(node));
        }
        finally
        {
            _depth--;
        }
    }

    private Expression CompileCore(AstNode node)
    {
        switch (node)
        {
            case LiteralNode l:
                return new ConstantExpression(_context.Level == LanguageLevel.XPath10 && l.Value is NumericValue number ? DoubleValue.Of(number.ToDouble()) : l.Value);
            case VarRefNode v:
                return CompileVariable(v);
            case ContextItemNode:
                return new ContextItemExpression();
            case SequenceNode s:
                return CompileSequence(s);
            case FunctionCallNode f:
                return CompileFunctionCall(f);
            case BinaryNode b:
                return CompileBinary(b);
            case UnaryNode u:
                if (_context.Level == LanguageLevel.XPath10 && u.Negate)
                {
                    return new XPath10NegateExpression(Compile(u.Operand));
                }

                return new UnaryExpression(u.Negate, _context.XPath10Compatibility ? new CompatibilityOperandExpression(Compile(u.Operand)) : Compile(u.Operand));
            case RootNode:
                return new RootExpression();
            case PathNode p:
                return CompilePath(p);
            case AxisStepNode a:
                return CompileStep(a, forceDescendant: false);
            case FilterNode fl:
                return CompileFilter(fl);
            case TypeOperatorNode t:
                return CompileTypeOperator(t);
            case ConstructorNode cn:
                return CompileConstructor(cn);
            case TypeswitchNode ts:
                return CompileTypeswitch(ts);
            case ExtensionNode ex:
                return CompileExtension(ex);
            case ValidateNode va:
                return new ValidateExpression(Compile(va.Operand), va.Strict, SchemasToValidateAgainst(), _context.BuiltInSchema);
            case FlworNode fw:
                return CompileFlwor(fw);
            case ForNode fo:
                return CompileFor(fo);
            case QuantifiedNode q:
                return CompileQuantified(q);
            case IfNode i:
                return new IfExpression(Compile(i.Condition), Compile(i.Then), Compile(i.Else));
            default:
                throw _context.StaticError(ErrorCodes.XPST0003, "Unsupported expression node " + node.GetType().Name + ".", node);
        }
    }

    /// <summary>A predicate on a primary expression. At XPath 1.0 the primary must be a node-set (§3.3). Kept out of CompileCore so that deep nesting stays within the stack.</summary>
    private FilterExpression CompileFilter(FilterNode fl)
    {
        Expression primary = Compile(fl.Primary);
        if (_context.Level == LanguageLevel.XPath10)
        {
            primary = new XPath10NodeSetExpression(primary);
        }

        return new FilterExpression(primary, CompileAll(fl.Predicates));
    }

    private Expression[] CompileAll(IReadOnlyList<AstNode> nodes)
    {
        var result = new Expression[nodes.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = Compile(nodes[i]);
        }

        return result;
    }

    /// <summary>Pre-evaluates a context-free expression into a constant (design.md Section 8, optimiser). Errors are left to runtime: the expression may sit in a branch that never runs.</summary>
    private Expression Fold(Expression e)
    {
        if (e is ConstantExpression || e.Dependencies != Dependencies.None || e is RangeExpression)
        {
            return e;
        }

        try
        {
            // The folding context carries the static context's collations and base URI, or a collation-sensitive call would fold with the wrong ones.
            var folding = new DynamicContext
            {
                DefaultCollation = _context.DefaultCollation,
                Collations = _context.Collations,
                StaticBaseUri = _context.BaseUri,
            };
            SequenceIterator it = e.Iterate(folding);
            var items = new List<Item>();
            while (it.MoveNext())
            {
                if (items.Count == MaxFoldedItems)
                {
                    return e;
                }

                items.Add(it.Current);
            }

            return new ConstantExpression(items.ToArray());
        }
        catch (XmlZoatException)
        {
            return e;
        }
    }

    private Expression CompileVariable(VarRefNode v)
    {
        int code = _context.ResolveUnprefixedName(v.Name, v);
        for (int i = _scope.Count - 1; i >= 0; i--)
        {
            if (_scope[i].NameCode == code)
            {
                return new VariableReference(_scope[i].Slot, _scope[i].Type);
            }
        }

        for (int i = _globalDefinitions.Count - 1; i >= 0; i--)
        {
            if (_globalCodes[i] == code && IsGlobalVisible(i))
            {
                NoteDependency(_globalDefinitions[i]);
                CheckImportedSignature(_globalDefinitions[i], _globalDefinitions[i].Owner, "$" + v.Name, v);
                return new GlobalVariableReference(i, _globalDefinitions[i].Type);
            }
        }

        for (int i = _context.HostGlobals.Count - 1; i >= 0; i--)
        {
            if (_context.HostGlobalCodes[i] == code)
            {
                return new GlobalVariableReference(i, _context.HostGlobals[i].Type);
            }
        }

        throw _context.StaticError(ErrorCodes.XPST0008, "The variable $" + v.Name + " is not declared.", v);
    }

    private Expression CompileSequence(SequenceNode s)
    {
        if (s.Items.Count == 0)
        {
            return ConstantExpression.Empty;
        }

        return s.Items.Count == 1 ? Compile(s.Items[0]) : new SequenceExpression(CompileAll(s.Items));
    }

    private Expression CompileFunctionCall(FunctionCallNode f)
    {
        string uri = f.Name.HasPrefix ? _context.ResolvePrefix(f.Name.Prefix, f) : _context.DefaultFunctionNamespace;
        Expression[] args = CompileAll(f.Arguments);

        // Constructor functions: xs:T($arg) behaves as `$arg cast as xs:T?` (XPath 2.0 §3.1.5.1).
        if (uri == NamespaceUris.Xs && args.Length == 1 && _context.Level >= LanguageLevel.XPath20)
        {
            // There is no constructor function for a name that is not a concrete atomic type (XPath 2.0 §3.1.5, F&O 1.0 §18).
            if (!BuiltInTypes.TryGetByLocalName(f.Name.Local, out SchemaType? type) || type is not AtomicType target || target.IsAbstract)
            {
                throw _context.StaticError(ErrorCodes.XPST0017, "There is no constructor function xs:" + f.Name.Local + ".", f);
            }

            return new CastExpression(args[0], target, allowsEmpty: true, new CastContext(_context.XsdVersion, _context));
        }

        // An atomic type of an imported schema has a constructor function of the same name (XPath 2.0 §3.1.5.1).
        if (args.Length == 1 && _context.Level >= LanguageLevel.XPath20 && _context.FindImportedType(uri, f.Name.Local) is AtomicType userType && !userType.IsAbstract)
        {
            return new CastExpression(args[0], userType, allowsEmpty: true, new CastContext(_context.XsdVersion, _context));
        }

        if (_context.Functions.TryResolve(uri, f.Name.Local, args.Length, _context.Level, out FunctionDefinition? def))
        {
            // In XQuery the static base URI is that of the module the call is in, so a library function sees its own (XQuery 1.0 §2.1.1).
            if (uri == NamespaceUris.Fn && f.Name.Local == "static-base-uri" && args.Length == 0 && _context.Level == LanguageLevel.XQuery10)
            {
                return _context.BaseUri is { } baseUri ? new ConstantExpression(new StringValue(baseUri, BuiltInTypes.AnyURI)) : new ConstantExpression(Array.Empty<Item>());
            }

            Expression created = def!.Create(args, _context);
            if (created is UserFunctionCall call)
            {
                NoteDependency(call.Function);
                CheckImportedSignature(call.Function, call.Function.Owner, "the function " + f.Name, f);
            }

            return created;
        }

        if (_context.ExtensionFunctions?.Invoke(uri, f.Name.Local, args) is { } extension)
        {
            return extension;
        }

        if (_context.DeferUnknownFunctions)
        {
            return new DeferredErrorExpression(ErrorCodes.XPST0017, "There is no function named " + f.Name + " with " + args.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " arguments in the static context.");
        }

        string known = _context.Functions.HasName(uri, f.Name.Local) ? " with " + args.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " arguments" : string.Empty;
        throw _context.StaticError(ErrorCodes.XPST0017, "There is no function named " + f.Name + known + " in the static context.", f);
    }

    private Expression CompileBinary(BinaryNode b)
    {
        switch (b.Operator)
        {
            case BinaryOperator.Or:
                return new LogicalExpression(isAnd: false, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.And:
                return new LogicalExpression(isAnd: true, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.To:
                return _context.XPath10Compatibility
                    ? new RangeExpression(FirstItem(Compile(b.Left)), FirstItem(Compile(b.Right)))
                    : new RangeExpression(Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Is:
                return new NodeComparison(NodeComparison.BinaryKind.Is, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Precedes:
                return new NodeComparison(NodeComparison.BinaryKind.Precedes, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Follows:
                return new NodeComparison(NodeComparison.BinaryKind.Follows, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Union:
                return new SetExpression(SetExpression.SetKind.Union, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Intersect:
                return new SetExpression(SetExpression.SetKind.Intersect, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Except:
                return new SetExpression(SetExpression.SetKind.Except, Compile(b.Left), Compile(b.Right));
            case BinaryOperator.Add:
            case BinaryOperator.Subtract:
            case BinaryOperator.Multiply:
            case BinaryOperator.Divide:
            case BinaryOperator.IntegerDivide:
            case BinaryOperator.Modulo:
                if (_context.Level == LanguageLevel.XPath10)
                {
                    return new XPath10ArithmeticExpression(MapArithmetic(b.Operator), Compile(b.Left), Compile(b.Right));
                }

                return _context.XPath10Compatibility
                    ? new ArithmeticExpression(MapArithmetic(b.Operator), new CompatibilityOperandExpression(Compile(b.Left)), new CompatibilityOperandExpression(Compile(b.Right)))
                    : new ArithmeticExpression(MapArithmetic(b.Operator), Compile(b.Left), Compile(b.Right));
            default:
                return CompileComparison(b);
        }
    }

    private static CompatibilityArgumentExpression FirstItem(Expression operand) => new CompatibilityArgumentExpression(operand, CompatibilityArgumentExpression.Target.Item, allowsZero: true);

    private static ArithmeticOperator MapArithmetic(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => ArithmeticOperator.Add,
        BinaryOperator.Subtract => ArithmeticOperator.Subtract,
        BinaryOperator.Multiply => ArithmeticOperator.Multiply,
        BinaryOperator.Divide => ArithmeticOperator.Divide,
        BinaryOperator.IntegerDivide => ArithmeticOperator.IntegerDivide,
        _ => ArithmeticOperator.Modulo,
    };

    private static ComparisonOperator MapComparison(BinaryOperator op) => op switch
    {
        BinaryOperator.GeneralEq or BinaryOperator.ValueEq => ComparisonOperator.Eq,
        BinaryOperator.GeneralNe or BinaryOperator.ValueNe => ComparisonOperator.Ne,
        BinaryOperator.GeneralLt or BinaryOperator.ValueLt => ComparisonOperator.Lt,
        BinaryOperator.GeneralLe or BinaryOperator.ValueLe => ComparisonOperator.Le,
        BinaryOperator.GeneralGt or BinaryOperator.ValueGt => ComparisonOperator.Gt,
        _ => ComparisonOperator.Ge,
    };

    private Expression CompileComparison(BinaryNode b)
    {
        Expression left = Compile(b.Left);
        Expression right = Compile(b.Right);
        Expression compared = CompileOrdinaryComparison(b, left, right);
        return _context.XPath10Compatibility && b.Operator is BinaryOperator.GeneralEq or BinaryOperator.GeneralNe or BinaryOperator.GeneralLt or BinaryOperator.GeneralLe or BinaryOperator.GeneralGt or BinaryOperator.GeneralGe
            ? new CompatibilityComparisonExpression(MapComparison(b.Operator), left, right, compared)
            : compared;
    }

    private Expression CompileOrdinaryComparison(BinaryNode b, Expression left, Expression right)
    {
        if (_context.Level == LanguageLevel.XPath10)
        {
            return new XPath10ComparisonExpression(MapComparison(b.Operator), left, right);
        }

        switch (b.Operator)
        {
            case BinaryOperator.GeneralEq:
                return new GeneralComparison(ComparisonOperator.Eq, left, right, _context.DefaultCollation);
            case BinaryOperator.GeneralNe:
                return new GeneralComparison(ComparisonOperator.Ne, left, right, _context.DefaultCollation);
            case BinaryOperator.GeneralLt:
                return new GeneralComparison(ComparisonOperator.Lt, left, right, _context.DefaultCollation);
            case BinaryOperator.GeneralLe:
                return new GeneralComparison(ComparisonOperator.Le, left, right, _context.DefaultCollation);
            case BinaryOperator.GeneralGt:
                return new GeneralComparison(ComparisonOperator.Gt, left, right, _context.DefaultCollation);
            case BinaryOperator.GeneralGe:
                return new GeneralComparison(ComparisonOperator.Ge, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueEq:
                return new ValueComparison(ComparisonOperator.Eq, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueNe:
                return new ValueComparison(ComparisonOperator.Ne, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueLt:
                return new ValueComparison(ComparisonOperator.Lt, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueLe:
                return new ValueComparison(ComparisonOperator.Le, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueGt:
                return new ValueComparison(ComparisonOperator.Gt, left, right, _context.DefaultCollation);
            case BinaryOperator.ValueGe:
                return new ValueComparison(ComparisonOperator.Ge, left, right, _context.DefaultCollation);
            default:
                throw _context.StaticError(ErrorCodes.XPST0003, "Unsupported operator " + b.Operator + ".", b);
        }
    }

    private PathExpression CompilePath(PathNode p)
    {
        // `E//x` is `E/descendant-or-self::node()/child::x`. When the predicates cannot see positions, that
        // is `E/descendant::x`, which needs no intermediate sequence (design.md Section 8, optimiser).
        if (p.Right is AxisStepNode { Axis: AxisKind.Child } child
            && p.Left is PathNode { Right: AxisStepNode { Axis: AxisKind.DescendantOrSelf, Predicates.Count: 0, Test: KindTestNode { Kind: KindTestKind.AnyKind } } } inner)
        {
            Expression step = CompileStep(child, forceDescendant: true);
            if (step is AxisStepExpression { Axis: Axis.Descendant } descendant && !HasPositionalPredicate(descendant))
            {
                return new PathExpression(Compile(inner.Left), descendant);
            }
        }

        return new PathExpression(Compile(p.Left), Compile(p.Right));
    }

    private static bool HasPositionalPredicate(AxisStepExpression step)
    {
        foreach (Expression predicate in step.Predicates)
        {
            if ((predicate.Dependencies & (Dependencies.Position | Dependencies.Last)) != 0 || !IsNeverNumeric(predicate.StaticType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a predicate of this type can never be a number, so it is always tested by effective boolean value.</summary>
    private static bool IsNeverNumeric(SequenceType t) =>
        t.Item is NodeItemType || (t.Item is AtomicItemType a && !IsNumericOrUnknown(a.Type));

    private static bool IsNumericOrUnknown(AtomicType t) =>
        t.IsSameOrDerivedFrom(BuiltInTypes.Decimal) || t.IsSameOrDerivedFrom(BuiltInTypes.Double) || t.IsSameOrDerivedFrom(BuiltInTypes.Float)
        || t == BuiltInTypes.AnyAtomicType;

    private AxisStepExpression CompileStep(AxisStepNode a, bool forceDescendant)
    {
        Axis axis = forceDescendant ? Axis.Descendant : MapAxis(a.Axis);
        NodeKind principal = axis == Axis.Attribute ? NodeKind.Attribute : axis == Axis.Namespace ? NodeKind.Namespace : NodeKind.Element;
        return new AxisStepExpression(axis, CompileTest(a.Test, principal), CompileAll(a.Predicates));
    }

    private static Axis MapAxis(AxisKind kind) => kind switch
    {
        AxisKind.Child => Axis.Child,
        AxisKind.Descendant => Axis.Descendant,
        AxisKind.Attribute => Axis.Attribute,
        AxisKind.Self => Axis.Self,
        AxisKind.DescendantOrSelf => Axis.DescendantOrSelf,
        AxisKind.FollowingSibling => Axis.FollowingSibling,
        AxisKind.Following => Axis.Following,
        AxisKind.Parent => Axis.Parent,
        AxisKind.Ancestor => Axis.Ancestor,
        AxisKind.PrecedingSibling => Axis.PrecedingSibling,
        AxisKind.Preceding => Axis.Preceding,
        AxisKind.AncestorOrSelf => Axis.AncestorOrSelf,
        _ => Axis.Namespace,
    };

    private NodeTest CompileTest(NodeTestNode test, NodeKind principal)
    {
        if (test is NameTestNode n)
        {
            if (n.Prefix is null)
            {
                return new NameTest(principal, -1, null, n.Local);
            }

            if (n.Local is null)
            {
                return new NameTest(principal, -1, _context.ResolvePrefix(n.Prefix, n), null);
            }

            string uri = n.Prefix.Length > 0
                ? _context.ResolvePrefix(n.Prefix, n)
                : principal == NodeKind.Element ? _context.DefaultElementNamespace : string.Empty;
            return new NameTest(principal, NamePool.Shared.Allocate(uri, n.Local), null, null);
        }

        var k = (KindTestNode)test;
        NodeItemType type = CompileKindTest(k);
        return new KindTest(type, IsKindOnly(k));
    }

    private static bool IsKindOnly(KindTestNode k) => k.Kind switch
    {
        KindTestKind.AnyKind or KindTestKind.Text or KindTestKind.Comment => true,
        KindTestKind.Document => k.Inner is null,
        KindTestKind.Element or KindTestKind.Attribute => k.Name is null && k.TypeName is null,
        KindTestKind.ProcessingInstruction => k.PITarget is null,
        _ => false,
    };

    private NodeItemType CompileKindTest(KindTestNode k)
    {
        switch (k.Kind)
        {
            case KindTestKind.AnyKind:
                return (NodeItemType)ItemType.AnyNode;
            case KindTestKind.Text:
                return new NodeItemType(NodeKind.Text, -1, null, null, false, null);
            case KindTestKind.Comment:
                return new NodeItemType(NodeKind.Comment, -1, null, null, false, null);
            case KindTestKind.ProcessingInstruction:
                return new NodeItemType(NodeKind.ProcessingInstruction, -1, k.PITarget, null, false, null);
            case KindTestKind.Document:
                return new NodeItemType(NodeKind.Document, -1, null, null, false, k.Inner is null ? null : CompileKindTest(k.Inner));
            case KindTestKind.Element:
            case KindTestKind.Attribute:
                bool element = k.Kind == KindTestKind.Element;
                int code = k.Name is null ? -1 : element ? _context.ResolveElementName(k.Name.Value, k) : _context.ResolveUnprefixedName(k.Name.Value, k);
                SchemaType? type = k.TypeName is null ? null : ResolveSchemaType(k.TypeName.Value, k);
                if (k.TypeName is { } typeName)
                {
                    NoteSchemaNeed(SchemaNeedKind.Type, ResolveName(typeName, k, defaultElement: true), typeName.Local);
                }

                return new NodeItemType(element ? NodeKind.Element : NodeKind.Attribute, code, null, type, k.Nillable, null);
            default:
                if (k.Name is { HasPrefix: true } declared)
                {
                    // An unbound prefix is XPST0081 before the missing declaration is XPST0008.
                    _context.ResolvePrefix(declared.Prefix, k);
                }

                if (k.Name is { } declaredName)
                {
                    bool schemaElement = k.Kind == KindTestKind.SchemaElement;
                    string declaredUri = schemaElement ? ResolveName(declaredName, k, defaultElement: true) : ResolveName(declaredName, k, defaultElement: false);
                    foreach (IImportedSchema schema in _context.ImportedSchemas)
                    {
                        if ((schemaElement ? schema.CreateElementTest(declaredUri, declaredName.Local) : schema.CreateAttributeTest(declaredUri, declaredName.Local)) is { } schemaTest)
                        {
                            NoteSchemaNeed(schemaElement ? SchemaNeedKind.Element : SchemaNeedKind.Attribute, declaredUri, declaredName.Local);
                            return new NodeItemType(schemaElement ? NodeKind.Element : NodeKind.Attribute, -1, null, null, false, null, schemaTest);
                        }
                    }
                }

                throw _context.StaticError(
                    ErrorCodes.XPST0008,
                    (k.Kind == KindTestKind.SchemaElement ? "schema-element" : "schema-attribute") + "(" + k.Name + ") names a declaration that is not in the in-scope schema components.",
                    k);
        }
    }

    private string ResolveName(LexicalName name, AstNode at, bool defaultElement) =>
        name.HasPrefix ? _context.ResolvePrefix(name.Prefix, at) : defaultElement ? _context.DefaultElementNamespace : string.Empty;

    private SchemaType ResolveSchemaType(LexicalName name, AstNode at)
    {
        string uri = name.HasPrefix ? _context.ResolvePrefix(name.Prefix, at) : _context.DefaultElementNamespace;
        if (uri == NamespaceUris.Xs && BuiltInTypes.TryGetByLocalName(name.Local, out SchemaType? type))
        {
            return type;
        }

        if (_context.FindImportedType(uri, name.Local) is { } imported)
        {
            return imported;
        }

        throw _context.StaticError(ErrorCodes.XPST0008, "The type " + name + " is not in the in-scope schema types.", at);
    }

    private SequenceType CompileSequenceType(SequenceTypeNode t)
    {
        if (t.IsEmptySequence)
        {
            return SequenceType.Empty;
        }

        ItemTypeNode i = t.ItemType!;
        if (!i.IsAnyItem && i.KindTest is null && i.AtomicType is { } atomic)
        {
            _context.ResolveAtomicType(atomic, i);
            NoteSchemaNeed(SchemaNeedKind.Type, ResolveName(atomic, i, defaultElement: true), atomic.Local);
        }

        ItemType item = i.IsAnyItem
            ? ItemType.AnyItem
            : i.KindTest is not null
                ? CompileKindTest(i.KindTest)
                : new AtomicItemType(_context.ResolveAtomicType(i.AtomicType!.Value, i));
        return new SequenceType(
            item,
            allowsZero: t.Occurrence is Occurrence.ZeroOrOne or Occurrence.ZeroOrMore,
            allowsMany: t.Occurrence is Occurrence.ZeroOrMore or Occurrence.OneOrMore);
    }

    private static bool IsStringOrUntyped(SequenceType type) =>
        type.Item is AtomicItemType { Type: AtomicType t } && (t.IsSameOrDerivedFrom(BuiltInTypes.String) || t.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic));

    private Expression CompileTypeOperator(TypeOperatorNode t)
    {
        Expression operand = Compile(t.Operand);
        if (t.Operator is TypeOperator.CastAs or TypeOperator.CastableAs)
        {
            AtomicType target = _context.ResolveAtomicType(t.Type.ItemType!.AtomicType!.Value, t);
            if (target.IsAbstract)
            {
                throw _context.StaticError(ErrorCodes.XPST0080, "Cannot cast to the abstract type " + target.DisplayName + ".", t);
            }

            bool allowsEmpty = t.Type.Occurrence == Occurrence.ZeroOrOne;

            // A string or untyped value can be cast to xs:QName or xs:NOTATION only when it is a string literal, since
            // only then are the in-scope namespaces known (F&O 1.0 §17.1.1).
            if (target.CastPrimitiveCode is TypeCodes.QName or TypeCodes.Notation
                && t.Operand is not LiteralNode
                && IsStringOrUntyped(operand.StaticType))
            {
                if (t.Operator == TypeOperator.CastableAs)
                {
                    return new ConstantExpression(BooleanValue.False);
                }

                throw _context.StaticError(ErrorCodes.XPTY0004, "A value can be cast to " + target.DisplayName + " only from a string literal.", t);
            }

            var cc = new CastContext(_context.XsdVersion, _context);
            return t.Operator == TypeOperator.CastAs
                ? new CastExpression(operand, target, allowsEmpty, cc)
                : new CastableExpression(operand, target, allowsEmpty, cc);
        }

        SequenceType type = CompileSequenceType(t.Type);
        if (t.Operator == TypeOperator.InstanceOf)
        {
            return new InstanceOfExpression(operand, type);
        }

        // A `treat as` that the static type already guarantees is a no-op.
        return operand.StaticType.IsSubtypeOf(type) ? operand : new TreatExpression(operand, type);
    }

    /// <summary>
    /// The imported schemas, in the order of the imports, then the others the host supplied: the in-scope declarations <c>validate</c> uses may be
    /// augmented by the implementation (XQuery 1.0 Appendix C.1). Type names still need an <c>import schema</c>. A prolog's imports precede every
    /// expression of its module, so the list is complete here.
    /// </summary>
    private IReadOnlyList<IImportedSchema> SchemasToValidateAgainst()
    {
        var schemas = new List<IImportedSchema>(_context.ImportedSchemas);
        if (_context.SchemaProvider is { } provider)
        {
            foreach (IImportedSchema supplied in provider.Supplied)
            {
                if (!schemas.Contains(supplied))
                {
                    schemas.Add(supplied);
                }
            }
        }

        return schemas;
    }

    private ConstructionSettings? _constructionSettings;

    private ConstructionSettings ConstructionSettingsForModule() =>
        _constructionSettings ??= new ConstructionSettings
        {
            Strip = !_context.ConstructionPreserve,
            PreserveNamespaces = _context.CopyNamespacesPreserve,
            InheritNamespaces = _context.CopyNamespacesInherit,
            BaseUri = _context.BaseUri,
        };

    /// <summary>A direct or computed node constructor (XQuery 1.0 §3.7). A direct element's namespace declarations are in scope for its own name, attributes and content.</summary>
    private Expression CompileConstructor(ConstructorNode n)
    {
        ConstructionSettings settings = ConstructionSettingsForModule();
        NamespaceScope? saved = n.Namespaces is { Count: > 0 } declared ? _context.PushNamespaces(declared) : null;
        try
        {
            switch (n.Kind)
            {
                case ConstructorKind.Element:
                    CheckDuplicateAttributes(n);
                    return new ElementConstructorExpression(CompileName(n, isAttribute: false), NamespacesOf(n), CompileParts(n), settings);
                case ConstructorKind.Attribute:
                    return new AttributeConstructorExpression(CompileName(n, isAttribute: true), CompileParts(n), settings);
                case ConstructorKind.Text:
                    return new TextConstructorExpression(CompileContent(n), settings);
                case ConstructorKind.Comment:
                    return new CommentConstructorExpression(CompileContent(n), settings);
                case ConstructorKind.Document:
                    return new DocumentConstructorExpression(CompileContent(n), settings);
                default:
                    return new ProcessingInstructionConstructorExpression(n.Target, n.NameExpression is null ? null : Compile(n.NameExpression), CompileContent(n), settings);
            }
        }
        finally
        {
            if (saved is { } scope)
            {
                _context.PopNamespaces(scope);
            }
        }
    }

    /// <summary>Two attributes of a direct element constructor with the same expanded name are a static error (XQuery 1.0 §3.7.1.1).</summary>
    private void CheckDuplicateAttributes(ConstructorNode element)
    {
        if (element.Parts is null)
        {
            return;
        }

        var seen = new HashSet<int>();
        foreach (AstNode part in element.Parts)
        {
            if (part is ConstructorNode { Kind: ConstructorKind.Attribute, Name: { } name } attribute && !seen.Add(_context.ResolveUnprefixedName(name, attribute)))
            {
                throw _context.StaticError(ErrorCodes.XQST0040, "The attribute " + name + " is specified twice.", attribute);
            }
        }
    }

    private NameSpec CompileName(ConstructorNode n, bool isAttribute)
    {
        if (n.Name is { } name)
        {
            int code = isAttribute ? _context.ResolveUnprefixedName(name, n) : _context.ResolveElementName(name, n);
            return NameSpec.Fixed(code, name.Prefix);
        }

        return NameSpec.Computed(Compile(n.NameExpression!), _context.Snapshot(), isAttribute);
    }

    private static KeyValuePair<string, string>[] NamespacesOf(ConstructorNode n)
    {
        var result = new KeyValuePair<string, string>[n.Namespaces?.Count ?? 0];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = n.Namespaces![i];
        }

        return result;
    }

    /// <summary>The content of a computed constructor, or the empty sequence for <c>{}</c>.</summary>
    private Expression CompileContent(ConstructorNode n) => n.Content is null ? ConstantExpression.Empty : Compile(n.Content);

    /// <summary>The content parts of a constructor: the parts of a direct one, or the single expression of a computed one.</summary>
    private Expression[] CompileParts(ConstructorNode n)
    {
        if (n.Parts is { } parts)
        {
            var result = new Expression[parts.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Compile(parts[i]);
            }

            return result;
        }

        return n.Content is null ? Array.Empty<Expression>() : new[] { Compile(n.Content) };
    }

    /// <summary>
    /// A FLWOR expression (XQuery 1.0 §3.8). Each clause's expression is compiled before its variables come
    /// into scope, and every variable that is bound stays in scope for the later clauses and the return.
    /// </summary>
    private FlworExpression CompileFlwor(FlworNode f)
    {
        int mark = _scope.Count;
        var clauses = new List<FlworClause>();
        foreach (FlworClauseNode c in f.Clauses)
        {
            Expression source = Compile(c.Expression);
            SequenceType? declared = c.Type is null ? null : CompileSequenceType(c.Type);
            switch (c.Kind)
            {
                case FlworClauseKind.Where:
                    clauses.Add(FlworClause.Where(source));
                    break;
                case FlworClauseKind.Let:
                    clauses.Add(FlworClause.Let(BindVariable(c.Variable, c, declared ?? source.StaticType), source, declared));
                    break;
                default:
                    SequenceType one = declared is not null
                        ? new SequenceType(declared.Item ?? ItemType.AnyItem, allowsZero: false, allowsMany: false)
                        : new SequenceType(source.StaticType.Item ?? ItemType.AnyItem, allowsZero: false, allowsMany: false);
                    int slot = BindVariable(c.Variable, c, one);
                    int positionSlot = -1;
                    if (c.PositionVariable is { } pv)
                    {
                        if (pv.Prefix == c.Variable.Prefix && pv.Local == c.Variable.Local)
                        {
                            throw _context.StaticError(ErrorCodes.XQST0089, "The variable $" + pv + " is used for both the item and its position.", c);
                        }

                        positionSlot = BindVariable(pv, c, SequenceType.Integer);
                    }

                    clauses.Add(FlworClause.For(slot, positionSlot, source, declared));
                    break;
            }
        }

        FlworOrderSpec[]? order = null;
        if (f.OrderBy is { } specs)
        {
            order = new FlworOrderSpec[specs.Count];
            for (int i = 0; i < order.Length; i++)
            {
                OrderSpecNode s = specs[i];
                ICollation collation = _context.DefaultCollation;
                if (s.Collation is { } uri)
                {
                    collation = FindCollation(uri) ?? throw _context.StaticError(ErrorCodes.XQST0076, "The collation '" + uri + "' is not supported.", s);
                }

                order[i] = new FlworOrderSpec(Compile(s.Expression), s.Descending, s.EmptyGreatest ?? !_context.EmptyLeast, collation);
            }
        }

        Expression result = Compile(f.Return);
        Unbind(mark);
        return new FlworExpression(clauses.ToArray(), order, result);
    }

    /// <summary>
    /// <c>typeswitch</c> (XQuery 1.0 §3.12.1). Each clause's variable is in scope only in that clause's result, and
    /// has the clause's sequence type (the operand's type for <c>default</c>).
    /// </summary>
    private TypeswitchExpression CompileTypeswitch(TypeswitchNode t)
    {
        Expression operand = Compile(t.Operand);
        int count = t.Cases.Count + 1;
        var types = new SequenceType?[count];
        var slots = new int[count];
        var results = new Expression[count];
        for (int i = 0; i < count; i++)
        {
            TypeswitchCaseNode clause = i < t.Cases.Count ? t.Cases[i] : t.Default;
            SequenceType? type = clause.Type is null ? null : CompileSequenceType(clause.Type);
            types[i] = type;
            int mark = _scope.Count;
            slots[i] = clause.Variable is { } variable ? BindVariable(variable, clause, type ?? operand.StaticType) : -1;
            results[i] = Compile(clause.Result);
            Unbind(mark);
        }

        return new TypeswitchExpression(operand, types, slots, results);
    }

    /// <summary>
    /// An extension expression (XQuery 1.0 §3.13). No pragma is recognized, so each is ignored and the enclosed
    /// expression is evaluated; with no enclosed expression there is nothing to evaluate (XQST0079).
    /// </summary>
    private Expression CompileExtension(ExtensionNode e)
    {
        foreach (LexicalName pragma in e.Pragmas)
        {
            // XQuery 1.0 gives an unprefixed pragma name no namespace to resolve in, which is a static error (XPST0081).
            if (!pragma.HasPrefix)
            {
                throw _context.StaticError(ErrorCodes.XPST0081, "The pragma name '" + pragma + "' has no namespace prefix.", e);
            }

            _context.ResolvePrefix(pragma.Prefix, e);
        }

        if (e.Expression is null)
        {
            throw _context.StaticError(ErrorCodes.XQST0079, "The extension expression has no recognized pragma and no enclosed expression.", e);
        }

        return Compile(e.Expression);
    }

    private ICollation? FindCollation(string uri)
    {
        ICollation? found = _context.Collations.Find(uri);
        if (found is null && !Functions.UriResolver.IsAbsolute(uri) && _context.BaseUri is string baseUri && Functions.UriResolver.IsAbsolute(baseUri))
        {
            found = _context.Collations.Find(Functions.UriResolver.Resolve(uri, baseUri));
        }

        return found;
    }

    /// <summary>Brings a variable into scope with the next frame slot and the given static type.</summary>
    private int BindVariable(LexicalName name, AstNode at, SequenceType type)
    {
        int slot = _nextSlot++;
        _maxSlot = Math.Max(_maxSlot, _nextSlot);
        _scope.Add(new ScopeEntry(_context.ResolveUnprefixedName(name, at), slot, type));
        return slot;
    }

    private Expression CompileFor(ForNode f)
    {
        int mark = _scope.Count;
        var bindings = new List<KeyValuePair<int, Expression>>();
        foreach (BindingNode b in f.Bindings)
        {
            Expression source = Compile(b.Source);
            bindings.Add(new KeyValuePair<int, Expression>(Bind(b, source), source));
        }

        Expression result = Compile(f.Body);
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            result = new ForExpression(bindings[i].Key, bindings[i].Value, result);
        }

        Unbind(mark);
        return result;
    }

    private Expression CompileQuantified(QuantifiedNode q)
    {
        int mark = _scope.Count;
        var bindings = new List<KeyValuePair<int, Expression>>();
        var types = new List<SequenceType?>();
        foreach (BindingNode b in q.Bindings)
        {
            Expression source = Compile(b.Source);
            SequenceType? declared = b.Type is null ? null : CompileSequenceType(b.Type);
            types.Add(declared);
            bindings.Add(new KeyValuePair<int, Expression>(Bind(b, source, declared), source));
        }

        Expression result = Compile(q.Condition);
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            result = new QuantifiedExpression(q.Every, bindings[i].Key, bindings[i].Value, result, types[i]);
        }

        Unbind(mark);
        return result;
    }

    /// <summary>Brings a range variable into scope, giving it the next frame slot; its type is one item of the source's item type.</summary>
    private int Bind(BindingNode b, Expression source, SequenceType? declared = null)
    {
        SequenceType st = declared ?? source.StaticType;
        return BindVariable(b.Variable, b, new SequenceType(st.Item ?? ItemType.AnyItem, allowsZero: false, allowsMany: false));
    }

    /// <summary>
    /// Takes variables out of scope. Their slots are not reused: iteration is lazy, so a sibling expression
    /// could otherwise overwrite a slot that an iterator still to be read depends on.
    /// </summary>
    private void Unbind(int scopeMark) => _scope.RemoveRange(scopeMark, _scope.Count - scopeMark);
}
