using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xslt.Compilation;

namespace XmlZoat.Xslt.Runtime;

/// <summary>Resolves the lexical QNames that the XSLT functions take as string arguments.</summary>
internal static class QNames
{
    /// <summary>
    /// Resolves <paramref name="lexical"/> with the namespaces in scope; an unprefixed name has namespace <paramref name="defaultNamespace"/>.
    /// Returns the Clark name; raises <paramref name="errorCode"/> if it is not a QName or its prefix is not declared.
    /// </summary>
    public static string Resolve(string lexical, INamespaceResolver namespaces, string defaultNamespace, string errorCode, string what)
    {
        string text = lexical.Trim();
        int colon = text.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : text.Substring(0, colon);
        string local = colon < 0 ? text : text.Substring(colon + 1);
        if (!ConstructorSupport.IsNCName(local) || (colon >= 0 && !ConstructorSupport.IsNCName(prefix)))
        {
            throw XsltErrors.Error(errorCode, "The " + what + " '" + lexical + "' is not a lexical QName.");
        }

        string uri = defaultNamespace;
        if (colon >= 0)
        {
            uri = (prefix == "xml" ? XslNamespaces.Xml : namespaces.LookupNamespace(prefix)) ?? throw XsltErrors.Error(errorCode, "The prefix of the " + what + " '" + lexical + "' is not declared.");
        }

        return uri.Length == 0 ? local : "{" + uri + "}" + local;
    }
}

/// <summary>
/// Evaluates an expression that calls <c>current()</c> (XSLT 2.0 §12.4.1): records the context item as it stands when the
/// expression starts, in a frame slot that <see cref="CurrentItemExpression"/> reads, and evaluates the expression in full
/// (so a nested instruction that reuses the slot cannot change what a half-read result refers to).
/// </summary>
internal sealed class CurrentBindingExpression : Expression
{
    private readonly int _slot;
    private readonly Expression _inner;

    public CurrentBindingExpression(int slot, Expression inner)
    {
        _slot = slot;
        _inner = inner;
    }

    public override SequenceType StaticType => _inner.StaticType;

    public override Expression[] Children => new[] { _inner };

    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        context.Variables[_slot] = context.HasFocus ? new SequenceValue(new[] { context.ContextItem }) : default;
        return SequenceIterator.Of(_inner.Iterate(context).ToArray());
    }
}

/// <summary><c>current()</c> (XSLT 2.0 §12.4.1): the item that was the context item when the enclosing expression started.</summary>
internal sealed class CurrentItemExpression : Expression
{
    private readonly int _slot;

    public CurrentItemExpression(int slot) => _slot = slot;

    protected override Dependencies LocalDependencies => Dependencies.Variables;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] items = context.Variables[_slot].Items;
        if (items.Length == 0)
        {
            throw XsltErrors.Error("XTDE1360", "current() was called when there is no context item.");
        }

        return SequenceIterator.Of(items);
    }
}

/// <summary><c>document(uris, base?)</c> (XSLT 2.0 §16.1): the document nodes of the documents at the URIs, in the order the URIs give them.</summary>
internal sealed class DocumentExpression : Expression
{
    private readonly Expression _uris;
    private readonly Expression? _base;
    private readonly string? _staticBase;
    private readonly WhitespaceRules _whitespace;

    public DocumentExpression(Expression uris, Expression? baseNode, string? staticBase, WhitespaceRules whitespace)
    {
        _uris = uris;
        _base = baseNode;
        _staticBase = staticBase;
        _whitespace = whitespace;
    }

    public override SequenceType StaticType => SequenceType.AnyItems;

    public override Expression[] Children => _base is null ? new[] { _uris } : new[] { _uris, _base };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string? baseUri = _staticBase;
        if (_base is not null)
        {
            if (_base.EvaluateItem(context) is not NodeItem baseNode)
            {
                throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The second argument of document() is not a node.");
            }

            baseUri = StandardFunctions.NodeBaseUri(baseNode);
        }

        Item[] uris = _uris.Iterate(context).ToArray();
        var result = new List<Item>();
        var seen = new HashSet<NodeItem>();
        foreach (Item item in uris)
        {
            string reference;
            string? relativeTo = baseUri;
            if (item is NodeItem node)
            {
                reference = node.GetStringValue();
                if (_base is null)
                {
                    relativeTo = StandardFunctions.NodeBaseUri(node);
                }
            }
            else
            {
                reference = Sequences.Atomize(item).GetStringValue();
            }

            NodeItem? loaded = Load(context, reference, relativeTo);
            if (loaded is not null && seen.Add(loaded))
            {
                result.Add(loaded);
            }
        }

        return SequenceIterator.Of(result.ToArray());
    }

    private NodeItem? Load(DynamicContext context, string reference, string? baseUri)
    {
        string fragment = string.Empty;
        string uri = reference;
        int hash = uri.IndexOf('#');
        if (hash >= 0)
        {
            fragment = uri.Substring(hash + 1);
            uri = uri.Substring(0, hash);
        }

        string absolute;
        if (UriResolver.IsAbsolute(uri))
        {
            absolute = uri;
        }
        else if (baseUri is not null && UriResolver.IsAbsolute(baseUri))
        {
            absolute = uri.Length == 0 ? baseUri : UriResolver.Resolve(uri, baseUri);
        }
        else
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODC0002, "The relative URI '" + reference + "' cannot be resolved because there is no base URI.");
        }

        // An error from fn:doc is signalled, as XSLT 2.0 §16.1 allows (it also allows ignoring the URI).
        NodeItem? document = StandardFunctions.LoadDocument(context, absolute, failIfMissing: true);

        if (document is null)
        {
            return null;
        }

        RunState state = RunState.Of(context);
        if (!state.Stripped.TryGetValue(document, out NodeItem? stripped))
        {
            stripped = _whitespace.Apply(document);
            state.Stripped[document] = stripped;
        }

        if (stripped is null || fragment.Length == 0)
        {
            return stripped;
        }

        // A fragment identifier names the element with that ID (XSLT 2.0 §16.1).
        foreach (NodeItem candidate in NodeAxes.Select(stripped, Axis.DescendantOrSelf))
        {
            if (candidate.NodeKind == NodeKind.Element)
            {
                foreach (NodeItem attribute in NodeAxes.Select(candidate, Axis.Attribute))
                {
                    if (attribute.LocalName == "id" && attribute.NamespaceUri.Length == 0 && attribute.GetStringValue() == fragment)
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }
}

/// <summary><c>generate-id(node?)</c> (XSLT 2.0 §16.6): a string that is the same for the same node and different for different nodes, and is an NCName.</summary>
internal sealed class GenerateIdExpression : Expression
{
    private readonly Expression? _node;

    public GenerateIdExpression(Expression? node) => _node = node;

    public override SequenceType StaticType => Sig.String;

    public override Expression[] Children => _node is null ? Array.Empty<Expression>() : new[] { _node };

    protected override Dependencies LocalDependencies => _node is null ? Dependencies.ContextItem : Dependencies.None;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        NodeItem? node;
        if (_node is null)
        {
            node = context.HasFocus ? context.ContextItem as NodeItem : null;
            if (node is null)
            {
                throw XsltErrors.Error("XTTE1210", "generate-id() was called when the context item is not a node.");
            }
        }
        else
        {
            Item? item = _node.EvaluateItem(context);
            if (item is null)
            {
                return SequenceIterator.Of(new Item[] { StringValue.Of(string.Empty) });
            }

            node = item as NodeItem ?? throw XsltErrors.Error("XTTE1210", "The argument of generate-id() is not a node.");
        }

        return SequenceIterator.Of(new Item[] { StringValue.Of(IdOf(node)) });
    }

    /// <summary>The identifier of a node: its tree, then its kind and position in the tree.</summary>
    public static string IdOf(NodeItem node)
    {
        string tree = node.Tree.Sequence.ToString(CultureInfo.InvariantCulture);
        string index = node.Index.ToString(CultureInfo.InvariantCulture);
        if (node.IsAttribute)
        {
            return "t" + tree + "a" + index;
        }

        if (node.IsNamespace)
        {
            return "t" + tree + "n" + node.AnchorNode.ToString(CultureInfo.InvariantCulture) + "_" + index;
        }

        return "t" + tree + "e" + index;
    }
}

/// <summary><c>system-property(name)</c> (XSLT 2.0 §16.6.1).</summary>
internal sealed class SystemPropertyExpression : Expression
{
    private readonly Expression _name;
    private readonly INamespaceResolver _namespaces;
    private readonly bool _xslt10;

    public SystemPropertyExpression(Expression name, INamespaceResolver namespaces, bool xslt10 = false)
    {
        _xslt10 = xslt10;
        _name = name;
        _namespaces = namespaces;
    }

    public override SequenceType StaticType => Sig.String;

    public override Expression[] Children => new[] { _name };

    protected override Dependencies LocalDependencies => Dependencies.None;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string key = QNames.Resolve(_name.EvaluateItem(context)?.GetStringValue() ?? string.Empty, _namespaces, string.Empty, "XTDE1390", "system property name");
        return SequenceIterator.Of(new Item[] { StringValue.Of(_xslt10 && key == "{" + XslNamespaces.Xsl + "}version" ? "1" : Value(key)) });
    }

    /// <summary>The value of a system property; the empty string if there is no such property.</summary>
    public static string Value(string clarkName)
    {
        switch (clarkName)
        {
            case "{" + XslNamespaces.Xsl + "}version":
                return "2.0";
            case "{" + XslNamespaces.Xsl + "}vendor":
                return "XmlZoat";
            case "{" + XslNamespaces.Xsl + "}vendor-url":
                return "https://github.com/sfager/xmlzoat";
            case "{" + XslNamespaces.Xsl + "}product-name":
                return "XmlZoat";
            case "{" + XslNamespaces.Xsl + "}product-version":
                return typeof(SystemPropertyExpression).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            case "{" + XslNamespaces.Xsl + "}is-schema-aware":
                return "no";
            case "{" + XslNamespaces.Xsl + "}supports-serialization":
                return "yes";
            case "{" + XslNamespaces.Xsl + "}supports-backwards-compatibility":
                return "yes";
            case "{" + XslNamespaces.Xsl + "}supports-namespace-axis":
                return "yes";
            default:
                return string.Empty;
        }
    }
}

/// <summary><c>function-available</c>, <c>element-available</c> and <c>type-available</c> (XSLT 2.0 §18).</summary>
internal sealed class AvailabilityExpression : Expression
{
    public enum Kind
    {
        Function,
        Element,
        Type,
    }

    private readonly Kind _kind;
    private readonly Expression _name;
    private readonly Expression? _arity;
    private readonly INamespaceResolver _namespaces;
    private readonly string _defaultNamespace;
    private readonly FunctionLibrary _functions;
    private readonly LanguageLevel _level;
    private readonly Func<string, string, SchemaType?>? _findImportedType;

    public AvailabilityExpression(Kind kind, Expression name, Expression? arity, INamespaceResolver namespaces, string defaultNamespace, FunctionLibrary functions, LanguageLevel level, Func<string, string, SchemaType?>? findImportedType = null)
    {
        _findImportedType = findImportedType;
        _kind = kind;
        _name = name;
        _arity = arity;
        _namespaces = namespaces;
        _defaultNamespace = defaultNamespace;
        _functions = functions;
        _level = level;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => _arity is null ? new[] { _name } : new[] { _name, _arity };

    protected override Dependencies LocalDependencies => Dependencies.None;

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(new Item[] { BooleanValue.Of(Evaluate(context)) });

    public override bool EffectiveBooleanValue(DynamicContext context) => Evaluate(context);

    private bool Evaluate(DynamicContext context)
    {
        string lexical = _name.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        switch (_kind)
        {
            case Kind.Element:
                return IsInstruction(QNames.Resolve(lexical, _namespaces, _defaultNamespace, "XTDE1440", "element name"));
            case Kind.Type:
                return IsType(QNames.Resolve(lexical, _namespaces, string.Empty, "XTDE1428", "type name"), _findImportedType);
            default:
                return IsFunction(context, QNames.Resolve(lexical, _namespaces, NamespaceUris.Fn, "XTDE1400", "function name"));
        }
    }

    private bool IsFunction(DynamicContext context, string clarkName)
    {
        string uri = string.Empty;
        string local = clarkName;
        if (clarkName.Length > 0 && clarkName[0] == '{')
        {
            int end = clarkName.IndexOf('}');
            uri = clarkName.Substring(1, end - 1);
            local = clarkName.Substring(end + 1);
        }

        if (_arity is null)
        {
            if (uri == NamespaceUris.Xs)
            {
                return BuiltInTypes.TryGetByLocalName(local, out SchemaType? constructor) && constructor is AtomicType { IsAbstract: false };
            }

            return _functions.HasName(uri, local);
        }

        int arity = (int)((NumericValue)_arity.EvaluateItem(context)!).ToDouble();
        if (uri == NamespaceUris.Xs && arity == 1)
        {
            return BuiltInTypes.TryGetByLocalName(local, out SchemaType? type) && type is AtomicType { IsAbstract: false };
        }

        return _functions.TryResolve(uri, local, arity, _level, out _);
    }

    /// <summary>A built-in type of the xs namespace, or a user-defined type of an imported schema (XSLT 2.0 §18.2).</summary>
    private static bool IsType(string clarkName, Func<string, string, SchemaType?>? findImportedType)
    {
        const string xs = "{" + NamespaceUris.Xs + "}";
        if (clarkName.StartsWith(xs, StringComparison.Ordinal))
        {
            return BuiltInTypes.TryGetByLocalName(clarkName.Substring(xs.Length), out _);
        }

        if (findImportedType is null)
        {
            return false;
        }

        string uri = string.Empty;
        string local = clarkName;
        if (clarkName.Length > 0 && clarkName[0] == '{')
        {
            int end = clarkName.IndexOf('}');
            uri = clarkName.Substring(1, end - 1);
            local = clarkName.Substring(end + 1);
        }

        return findImportedType(uri, local) is not null;
    }

    /// <summary>The instruction elements this processor supports (XSLT 2.0 §6 to §17), as expanded names. Each slice that adds an instruction adds it here.</summary>
    private static readonly HashSet<string> Instructions = new(StringComparer.Ordinal)
    {
        "{" + XslNamespaces.Xsl + "}apply-imports",
        "{" + XslNamespaces.Xsl + "}apply-templates",
        "{" + XslNamespaces.Xsl + "}attribute",
        "{" + XslNamespaces.Xsl + "}call-template",
        "{" + XslNamespaces.Xsl + "}choose",
        "{" + XslNamespaces.Xsl + "}comment",
        "{" + XslNamespaces.Xsl + "}copy",
        "{" + XslNamespaces.Xsl + "}copy-of",
        "{" + XslNamespaces.Xsl + "}document",
        "{" + XslNamespaces.Xsl + "}element",
        "{" + XslNamespaces.Xsl + "}for-each-group",
        "{" + XslNamespaces.Xsl + "}analyze-string",
        "{" + XslNamespaces.Xsl + "}perform-sort",
        "{" + XslNamespaces.Xsl + "}result-document",
        "{" + XslNamespaces.Xsl + "}number",
        "{" + XslNamespaces.Xsl + "}fallback",
        "{" + XslNamespaces.Xsl + "}for-each",
        "{" + XslNamespaces.Xsl + "}if",
        "{" + XslNamespaces.Xsl + "}message",
        "{" + XslNamespaces.Xsl + "}namespace",
        "{" + XslNamespaces.Xsl + "}next-match",
        "{" + XslNamespaces.Xsl + "}processing-instruction",
        "{" + XslNamespaces.Xsl + "}sequence",
        "{" + XslNamespaces.Xsl + "}text",
        "{" + XslNamespaces.Xsl + "}value-of",
        "{" + XslNamespaces.Xsl + "}variable",
        "{" + XslNamespaces.Xsl + "}function",
        "{" + XslNamespaces.Xsl + "}key",
        "{" + XslNamespaces.Xsl + "}param",
        "{" + XslNamespaces.Xsl + "}template",
    };

    private static bool IsInstruction(string clarkName) => Instructions.Contains(clarkName);
}

/// <summary>
/// <c>fn:doc(uri)</c> in a stylesheet (F&amp;O 1.0 §15.5.4): the document at the URI, resolved against the base URI of the
/// stylesheet element that calls it, with <c>xsl:strip-space</c> applied as for any source document (XSLT 2.0 §4.3).
/// </summary>
internal sealed class StylesheetDocExpression : Expression
{
    private readonly Expression _uri;
    private readonly string? _staticBase;
    private readonly WhitespaceRules _whitespace;

    public StylesheetDocExpression(Expression uri, string? staticBase, WhitespaceRules whitespace)
    {
        _uri = uri;
        _staticBase = staticBase;
        _whitespace = whitespace;
    }

    public override SequenceType StaticType => new(ItemType.AnyNode, allowsZero: true, allowsMany: false);

    public override Expression[] Children => new[] { _uri };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? argument = _uri.EvaluateItem(context);
        if (argument is null)
        {
            return SequenceIterator.Empty;
        }

        string reference = argument.GetStringValue();
        string absolute = reference;
        if (!UriResolver.IsAbsolute(reference) && _staticBase is not null && UriResolver.IsAbsolute(_staticBase) && !reference.StartsWith("#", StringComparison.Ordinal))
        {
            absolute = UriResolver.Resolve(reference, _staticBase);
        }

        NodeItem? document = StandardFunctions.LoadDocument(context, absolute, failIfMissing: true);
        if (document is null)
        {
            return SequenceIterator.Empty;
        }

        RunState state = RunState.Of(context);
        if (!state.Stripped.TryGetValue(document, out NodeItem? stripped))
        {
            stripped = _whitespace.Apply(document);
            state.Stripped[document] = stripped;
        }

        return stripped is null ? SequenceIterator.Empty : SequenceIterator.Of(new Item[] { stripped });
    }
}

/// <summary>
/// <c>unparsed-entity-uri</c> and <c>unparsed-entity-public-id</c> (XSLT 2.0 §16.6.3, §16.6.4; XSLT 1.0 §12.4): the system or public identifier of
/// the unparsed entity the DTD of the context node's document declared with that name, or the zero-length string if there is none. The
/// context is checked, because it is an error to call them with no context node or outside a document (XTDE1370, XTDE1380).
/// </summary>
internal sealed class UnparsedEntityExpression : Expression
{
    private readonly Expression _name;
    private readonly string _errorCode;
    private readonly bool _publicId;

    public UnparsedEntityExpression(Expression name, string errorCode)
    {
        _name = name;
        _errorCode = errorCode;
        _publicId = errorCode == "XTDE1380";
    }

    public override SequenceType StaticType => Sig.String;

    public override Expression[] Children => new[] { _name };

    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (!context.HasFocus || context.ContextItem is not NodeItem node || node.Tree.Kind(0) != NodeKind.Document)
        {
            throw XsltErrors.Error(_errorCode, "The function was called with no context node, or the root of the context node's tree is not a document node.");
        }

        string name = _name.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string result = string.Empty;
        if (node.Tree.Dtd is { } dtd && dtd.UnparsedEntities.TryGetValue(name, out UnparsedEntityInfo? entity))
        {
            result = (_publicId ? entity.PublicId : entity.SystemId) ?? string.Empty;
        }

        return SequenceIterator.Of(new Item[] { StringValue.Of(result) });
    }
}
