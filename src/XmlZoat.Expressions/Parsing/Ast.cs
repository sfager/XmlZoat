using System.Collections.Generic;
using XmlZoat.Core.Items;

namespace XmlZoat.Expressions.Parsing;

/// <summary>A lexical QName as written: the prefix is resolved against the static context later.</summary>
internal readonly struct LexicalName
{
    public LexicalName(string prefix, string local)
    {
        Prefix = prefix;
        Local = local;
    }

    public string Prefix { get; }

    public string Local { get; }

    public bool HasPrefix => Prefix.Length > 0;

    public override string ToString() => Prefix.Length == 0 ? Local : Prefix + ":" + Local;
}

/// <summary>Base of the syntax tree. Every node records where it started (design.md Section 8).</summary>
internal abstract class AstNode
{
    public int Line { get; internal set; }

    public int Column { get; internal set; }
}

/// <summary>A numeric or string literal, already converted to its atomic value.</summary>
internal sealed class LiteralNode : AstNode
{
    public LiteralNode(AtomicValue value) => Value = value;

    public AtomicValue Value { get; }
}

/// <summary>A variable reference <c>$name</c>.</summary>
internal sealed class VarRefNode : AstNode
{
    public VarRefNode(LexicalName name) => Name = name;

    public LexicalName Name { get; }
}

/// <summary>The context item expression <c>.</c>.</summary>
internal sealed class ContextItemNode : AstNode
{
}

/// <summary>The comma operator: a sequence of two or more expressions (XPath 2.0 §3.3.1). The empty sequence <c>()</c> has no items.</summary>
internal sealed class SequenceNode : AstNode
{
    public SequenceNode(IReadOnlyList<AstNode> items) => Items = items;

    public IReadOnlyList<AstNode> Items { get; }
}

/// <summary>A function call by lexical name and arity.</summary>
internal sealed class FunctionCallNode : AstNode
{
    public FunctionCallNode(LexicalName name, IReadOnlyList<AstNode> arguments)
    {
        Name = name;
        Arguments = arguments;
    }

    public LexicalName Name { get; }

    public IReadOnlyList<AstNode> Arguments { get; }
}

/// <summary>Binary operators of XPath 2.0 §3.</summary>
internal enum BinaryOperator
{
    Or, And,
    GeneralEq, GeneralNe, GeneralLt, GeneralLe, GeneralGt, GeneralGe,
    ValueEq, ValueNe, ValueLt, ValueLe, ValueGt, ValueGe,
    Is, Precedes, Follows,
    To, Add, Subtract, Multiply, Divide, IntegerDivide, Modulo,
    Union, Intersect, Except,
}

internal sealed class BinaryNode : AstNode
{
    public BinaryNode(BinaryOperator op, AstNode left, AstNode right)
    {
        Operator = op;
        Left = left;
        Right = right;
    }

    public BinaryOperator Operator { get; }

    public AstNode Left { get; }

    public AstNode Right { get; }
}

/// <summary>Unary plus or minus (XPath 2.0 §3.4). A run of signs folds into one node.</summary>
internal sealed class UnaryNode : AstNode
{
    public UnaryNode(bool negate, AstNode operand)
    {
        Negate = negate;
        Operand = operand;
    }

    /// <summary>True when the signs multiply to minus.</summary>
    public bool Negate { get; }

    public AstNode Operand { get; }
}

/// <summary>The root of the context node's tree, from a leading <c>/</c> (XPath 2.0 §3.2).</summary>
internal sealed class RootNode : AstNode
{
}

/// <summary>A path <c>Left/Right</c>. <c>//</c> is expanded to <c>/descendant-or-self::node()/</c> while parsing.</summary>
internal sealed class PathNode : AstNode
{
    public PathNode(AstNode left, AstNode right)
    {
        Left = left;
        Right = right;
    }

    public AstNode Left { get; }

    public AstNode Right { get; }
}

internal enum AxisKind
{
    Child, Descendant, Attribute, Self, DescendantOrSelf, FollowingSibling, Following,
    Parent, Ancestor, PrecedingSibling, Preceding, AncestorOrSelf, Namespace,
}

/// <summary>An axis step with its node test and predicates.</summary>
internal sealed class AxisStepNode : AstNode
{
    public AxisStepNode(AxisKind axis, NodeTestNode test, IReadOnlyList<AstNode> predicates)
    {
        Axis = axis;
        Test = test;
        Predicates = predicates;
    }

    public AxisKind Axis { get; }

    public NodeTestNode Test { get; }

    /// <summary>True when the step was written without an axis (the abbreviated form), so the default axis was chosen.</summary>
    public bool ImplicitAxis { get; init; }

    public IReadOnlyList<AstNode> Predicates { get; }
}

/// <summary>A primary expression followed by predicates (XPath 2.0 §3.3.2).</summary>
internal sealed class FilterNode : AstNode
{
    public FilterNode(AstNode primary, IReadOnlyList<AstNode> predicates)
    {
        Primary = primary;
        Predicates = predicates;
    }

    public AstNode Primary { get; }

    public IReadOnlyList<AstNode> Predicates { get; }
}

/// <summary>A node test: a name test or a kind test.</summary>
internal abstract class NodeTestNode : AstNode
{
}

/// <summary>A name test: <c>name</c>, <c>prefix:*</c>, <c>*:local</c> or <c>*</c>.</summary>
internal sealed class NameTestNode : NodeTestNode
{
    public NameTestNode(string? prefix, string? local)
    {
        Prefix = prefix;
        Local = local;
    }

    /// <summary>The prefix, empty when none was written, or null for the <c>*:local</c> and <c>*</c> forms.</summary>
    public string? Prefix { get; }

    /// <summary>The local name, or null for <c>prefix:*</c> and <c>*</c>.</summary>
    public string? Local { get; }

    public bool IsAnyName => Prefix is null && Local is null;
}

internal enum KindTestKind
{
    AnyKind, Document, Element, Attribute, SchemaElement, SchemaAttribute, ProcessingInstruction, Comment, Text,
}

/// <summary>A kind test (XPath 2.0 §2.5.3).</summary>
internal sealed class KindTestNode : NodeTestNode
{
    public KindTestNode(KindTestKind kind) => Kind = kind;

    public KindTestKind Kind { get; }

    /// <summary>For element/attribute tests: the name, or null for none or a wildcard. For schema tests: the declaration name.</summary>
    public LexicalName? Name { get; init; }

    /// <summary>For element/attribute tests: the type name.</summary>
    public LexicalName? TypeName { get; init; }

    /// <summary>For an element test with a type name: whether the type name ended with <c>?</c> (nillable allowed).</summary>
    public bool Nillable { get; init; }

    /// <summary>For <c>processing-instruction(target)</c>: the target.</summary>
    public string? PITarget { get; init; }

    /// <summary>For <c>document-node(element(...))</c>: the element test.</summary>
    public KindTestNode? Inner { get; init; }
}

internal enum Occurrence
{
    ExactlyOne,
    ZeroOrOne,
    ZeroOrMore,
    OneOrMore,
}

/// <summary>An item type: <c>item()</c>, a kind test or an atomic type name.</summary>
internal sealed class ItemTypeNode : AstNode
{
    public bool IsAnyItem { get; init; }

    public KindTestNode? KindTest { get; init; }

    public LexicalName? AtomicType { get; init; }
}

/// <summary>A sequence type: <c>empty-sequence()</c> or an item type with an occurrence indicator.</summary>
internal sealed class SequenceTypeNode : AstNode
{
    public bool IsEmptySequence { get; init; }

    public ItemTypeNode? ItemType { get; init; }

    public Occurrence Occurrence { get; init; }
}

internal enum TypeOperator
{
    InstanceOf, TreatAs, CastableAs, CastAs,
}

/// <summary><c>instance of</c>, <c>treat as</c>, <c>castable as</c> and <c>cast as</c>. The cast forms take a single type with optional <c>?</c>.</summary>
internal sealed class TypeOperatorNode : AstNode
{
    public TypeOperatorNode(TypeOperator op, AstNode operand, SequenceTypeNode type)
    {
        Operator = op;
        Operand = operand;
        Type = type;
    }

    public TypeOperator Operator { get; }

    public AstNode Operand { get; }

    public SequenceTypeNode Type { get; }
}

/// <summary>One <c>$var in expr</c> binding of a <c>for</c> or quantified expression.</summary>
internal sealed class BindingNode : AstNode
{
    public BindingNode(LexicalName variable, AstNode source)
    {
        Variable = variable;
        Source = source;
    }

    /// <summary>The declared type of each item (XQuery 1.0 §3.8.1, §3.11), or null.</summary>
    public SequenceTypeNode? Type { get; init; }

    public LexicalName Variable { get; }

    public AstNode Source { get; }
}

internal sealed class ForNode : AstNode
{
    public ForNode(IReadOnlyList<BindingNode> bindings, AstNode body)
    {
        Bindings = bindings;
        Body = body;
    }

    public IReadOnlyList<BindingNode> Bindings { get; }

    public AstNode Body { get; }
}

internal sealed class QuantifiedNode : AstNode
{
    public QuantifiedNode(bool every, IReadOnlyList<BindingNode> bindings, AstNode condition)
    {
        Every = every;
        Bindings = bindings;
        Condition = condition;
    }

    public bool Every { get; }

    public IReadOnlyList<BindingNode> Bindings { get; }

    public AstNode Condition { get; }
}

internal sealed class IfNode : AstNode
{
    public IfNode(AstNode condition, AstNode then, AstNode otherwise)
    {
        Condition = condition;
        Then = then;
        Else = otherwise;
    }

    public AstNode Condition { get; }

    public AstNode Then { get; }

    public AstNode Else { get; }
}
