using System.Collections.Generic;

namespace XmlZoat.Expressions.Parsing;

/// <summary>A main module: the version declaration, the prolog and the query body (XQuery 1.0 §4, A.1.1).</summary>
internal sealed class ModuleNode : AstNode
{
    public ModuleNode(string? version, string? encoding, IReadOnlyList<PrologDeclNode> declarations, AstNode? body)
    {
        Version = version;
        Encoding = encoding;
        Declarations = declarations;
        Body = body;
    }

    /// <summary>The declared version, or null if there is no version declaration.</summary>
    public string? Version { get; }

    public string? Encoding { get; }

    public IReadOnlyList<PrologDeclNode> Declarations { get; }

    /// <summary>The query body; null for a library module.</summary>
    public AstNode? Body { get; }

    /// <summary>The prefix of a library module's <c>module namespace</c> declaration, or null for a main module.</summary>
    public string? TargetPrefix { get; init; }

    /// <summary>The target namespace of a library module, or null for a main module.</summary>
    public string? TargetNamespace { get; init; }

    public bool IsLibrary => TargetNamespace is not null;
}

/// <summary>One declaration of a prolog.</summary>
internal abstract class PrologDeclNode : AstNode
{
}

/// <summary><c>declare namespace p = "uri"</c> (XQuery 1.0 §4.12).</summary>
internal sealed class NamespaceDeclNode : PrologDeclNode
{
    public NamespaceDeclNode(string prefix, string uri)
    {
        Prefix = prefix;
        Uri = uri;
    }

    public string Prefix { get; }

    public string Uri { get; }
}

/// <summary><c>declare default element|function namespace "uri"</c> (XQuery 1.0 §4.13).</summary>
internal sealed class DefaultNamespaceDeclNode : PrologDeclNode
{
    public DefaultNamespaceDeclNode(bool isElement, string uri)
    {
        IsElement = isElement;
        Uri = uri;
    }

    public bool IsElement { get; }

    public string Uri { get; }
}

internal enum SetterKind
{
    BoundarySpace,
    BaseUri,
    DefaultCollation,
    Construction,
    Ordering,
    EmptyOrder,
    CopyNamespaces,
}

/// <summary>
/// A setter of the prolog (XQuery 1.0 §4.3–4.9). <see cref="Value"/> is the word or URI; a
/// copy-namespaces declaration keeps its two words in <see cref="Value"/> and <see cref="Second"/>.
/// </summary>
internal sealed class SetterDeclNode : PrologDeclNode
{
    public SetterDeclNode(SetterKind kind, string value, string? second = null)
    {
        Kind = kind;
        Value = value;
        Second = second;
    }

    public SetterKind Kind { get; }

    public string Value { get; }

    public string? Second { get; }
}

/// <summary><c>declare option name "value"</c> (XQuery 1.0 §4.16).</summary>
internal sealed class OptionDeclNode : PrologDeclNode
{
    public OptionDeclNode(LexicalName name, string value)
    {
        Name = name;
        Value = value;
    }

    public LexicalName Name { get; }

    public string Value { get; }
}

/// <summary><c>declare variable $v as T := e</c> or <c>external</c> (XQuery 1.0 §4.14).</summary>
internal sealed class VarDeclNode : PrologDeclNode
{
    public VarDeclNode(LexicalName name, SequenceTypeNode? type, AstNode? value)
    {
        Name = name;
        Type = type;
        Value = value;
    }

    public LexicalName Name { get; }

    public SequenceTypeNode? Type { get; }

    /// <summary>The initializing expression; null for an external variable.</summary>
    public AstNode? Value { get; }
}

/// <summary>A parameter of a function declaration.</summary>
internal sealed class ParamNode : AstNode
{
    public ParamNode(LexicalName name, SequenceTypeNode? type)
    {
        Name = name;
        Type = type;
    }

    public LexicalName Name { get; }

    public SequenceTypeNode? Type { get; }
}

/// <summary><c>declare function f($p as T) as R { body }</c> or <c>external</c> (XQuery 1.0 §4.15).</summary>
internal sealed class FunctionDeclNode : PrologDeclNode
{
    public FunctionDeclNode(LexicalName name, IReadOnlyList<ParamNode> parameters, SequenceTypeNode? returnType, AstNode? body)
    {
        Name = name;
        Parameters = parameters;
        ReturnType = returnType;
        Body = body;
    }

    public LexicalName Name { get; }

    public IReadOnlyList<ParamNode> Parameters { get; }

    public SequenceTypeNode? ReturnType { get; }

    /// <summary>The body; null for an external function.</summary>
    public AstNode? Body { get; }
}

/// <summary><c>import schema</c> or <c>import module</c> with its optional prefix and location hints (XQuery 1.0 §4.10, §4.11).</summary>
internal sealed class ImportDeclNode : PrologDeclNode
{
    public ImportDeclNode(bool isSchema, string? prefix, bool defaultElementNamespace, string uri, IReadOnlyList<string> locations)
    {
        IsSchema = isSchema;
        Prefix = prefix;
        DefaultElementNamespace = defaultElementNamespace;
        Uri = uri;
        Locations = locations;
    }

    public bool IsSchema { get; }

    /// <summary>The prefix bound to the imported namespace, or null.</summary>
    public string? Prefix { get; }

    /// <summary>Whether a schema import is <c>default element namespace</c>.</summary>
    public bool DefaultElementNamespace { get; }

    public string Uri { get; }

    public IReadOnlyList<string> Locations { get; }
}

internal enum FlworClauseKind
{
    For,
    Let,
    Where,
}

/// <summary>One clause of a FLWOR expression: <c>for</c>, <c>let</c> or <c>where</c> (XQuery 1.0 §3.8).</summary>
internal sealed class FlworClauseNode : AstNode
{
    public FlworClauseNode(FlworClauseKind kind, AstNode expression)
    {
        Kind = kind;
        Expression = expression;
    }

    public FlworClauseKind Kind { get; }

    /// <summary>The binding sequence of a for or let clause, or the condition of a where clause.</summary>
    public AstNode Expression { get; }

    public LexicalName Variable { get; init; }

    public LexicalName? PositionVariable { get; init; }

    public SequenceTypeNode? Type { get; init; }
}

/// <summary>One sort key of an <c>order by</c> clause (XQuery 1.0 §3.8.3).</summary>
internal sealed class OrderSpecNode : AstNode
{
    public OrderSpecNode(AstNode expression) => Expression = expression;

    public AstNode Expression { get; }

    public bool Descending { get; init; }

    /// <summary>True for <c>empty greatest</c>, false for <c>empty least</c>, null when the prolog's default applies.</summary>
    public bool? EmptyGreatest { get; init; }

    public string? Collation { get; init; }
}

/// <summary>A FLWOR expression (XQuery 1.0 §3.8).</summary>
internal sealed class FlworNode : AstNode
{
    public FlworNode(IReadOnlyList<FlworClauseNode> clauses, IReadOnlyList<OrderSpecNode>? orderBy, AstNode result)
    {
        Clauses = clauses;
        OrderBy = orderBy;
        Return = result;
    }

    public IReadOnlyList<FlworClauseNode> Clauses { get; }

    public IReadOnlyList<OrderSpecNode>? OrderBy { get; }

    public AstNode Return { get; }
}

internal enum ConstructorKind
{
    Element,
    Attribute,
    Text,
    Comment,
    ProcessingInstruction,
    Document,
}

/// <summary>
/// A node constructor, direct or computed (XQuery 1.0 §3.7). A computed constructor has one content
/// expression; a direct one lists its content parts (literal text, enclosed expressions and nested constructors).
/// </summary>
internal sealed class ConstructorNode : AstNode
{
    public ConstructorNode(ConstructorKind kind) => Kind = kind;

    public ConstructorKind Kind { get; }

    /// <summary>Whether this is a direct constructor written in the content of another, not one in an enclosed expression (XQuery 1.0 §3.7.1.3).</summary>
    public bool IsNestedDirect { get; set; }

    /// <summary>The name written in the query, for element and attribute constructors.</summary>
    public LexicalName? Name { get; init; }

    /// <summary>The expression that computes the name (<c>element {name} {content}</c>).</summary>
    public AstNode? NameExpression { get; init; }

    /// <summary>The target written in the query of a processing instruction.</summary>
    public string? Target { get; init; }

    /// <summary>The content expression of a computed constructor, or null for <c>{}</c>.</summary>
    public AstNode? Content { get; init; }

    /// <summary>The content parts of a direct constructor, or the value parts of a direct attribute.</summary>
    public IReadOnlyList<AstNode>? Parts { get; init; }

    /// <summary>The namespace declarations of a direct element constructor, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>>? Namespaces { get; init; }
}

/// <summary>One <c>case</c> clause of a typeswitch (XQuery 1.0 §3.12): an optional variable, a sequence type and a result.</summary>
internal sealed class TypeswitchCaseNode : AstNode
{
    public TypeswitchCaseNode(LexicalName? variable, SequenceTypeNode? type, AstNode result)
    {
        Variable = variable;
        Type = type;
        Result = result;
    }

    public LexicalName? Variable { get; }

    /// <summary>The type to match, or null for the <c>default</c> clause.</summary>
    public SequenceTypeNode? Type { get; }

    public AstNode Result { get; }
}

/// <summary><c>typeswitch (operand) case ... default ...</c> (XQuery 1.0 §3.12.1).</summary>
internal sealed class TypeswitchNode : AstNode
{
    public TypeswitchNode(AstNode operand, IReadOnlyList<TypeswitchCaseNode> cases, TypeswitchCaseNode defaultCase)
    {
        Operand = operand;
        Cases = cases;
        Default = defaultCase;
    }

    public AstNode Operand { get; }

    public IReadOnlyList<TypeswitchCaseNode> Cases { get; }

    public TypeswitchCaseNode Default { get; }
}

/// <summary>An extension expression: one or more pragmas and an optional enclosed expression (XQuery 1.0 §3.13).</summary>
internal sealed class ExtensionNode : AstNode
{
    public ExtensionNode(IReadOnlyList<LexicalName> pragmas, AstNode? expression)
    {
        Pragmas = pragmas;
        Expression = expression;
    }

    public IReadOnlyList<LexicalName> Pragmas { get; }

    public AstNode? Expression { get; }
}

/// <summary><c>validate [strict|lax] { expr }</c> (XQuery 1.0 §3.14).</summary>
internal sealed class ValidateNode : AstNode
{
    public ValidateNode(bool strict, AstNode operand)
    {
        Strict = strict;
        Operand = operand;
    }

    public bool Strict { get; }

    public AstNode Operand { get; }
}
