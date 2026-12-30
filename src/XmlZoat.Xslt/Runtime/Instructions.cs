using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xslt.Compilation;

namespace XmlZoat.Xslt.Runtime;

/// <summary><c>xsl:for-each</c> (XSLT 2.0 §8): evaluates the body once for each item of the selected sequence, in the order the sort keys give.</summary>
internal sealed class ForEachExpression : Expression
{
    private readonly Expression _select;
    private readonly SortKey[] _sorts;
    private readonly Expression _body;

    public ForEachExpression(Expression select, SortKey[] sorts, Expression body)
    {
        _select = select;
        _sorts = sorts;
        _body = body;
    }

    public override Expression[] Children => new[] { _select, _body };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] items = _select.Iterate(context).ToArray();
        if (_sorts.Length > 0)
        {
            items = Sorter.Sort(context, items, _sorts);
        }

        var results = new List<Item>();
        DynamicContext.SavedFocus saved = context.SaveFocus();
        object? savedHost = context.Host;

        // The current template rule is null while the body runs, so xsl:next-match and xsl:apply-imports are errors there (XSLT 2.0 §6.7).
        if (savedHost is TemplateState { Rule: not null } state)
        {
            context.Host = state.WithoutRule();
        }

        try
        {
            for (int i = 0; i < items.Length; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                context.SetFocus(items[i], i + 1, items.Length);
                SequenceIterator body = _body.Iterate(context);
                while (body.MoveNext())
                {
                    results.Add(body.Current);
                }
            }
        }
        finally
        {
            context.RestoreFocus(saved);
            context.Host = savedHost;
        }

        return SequenceIterator.Of(results.ToArray());
    }
}

/// <summary><c>xsl:copy-of</c> (XSLT 2.0 §11.9.2): a deep copy of each selected node; atomic values are returned as they are.</summary>
internal sealed class CopyOfExpression : Expression, IConstructionMode
{
    private readonly Expression _select;
    private readonly ConstructionSettings _settings;
    private readonly bool _preservesTypes;

    public CopyOfExpression(Expression select, ConstructionSettings settings, bool preservesTypes = false)
    {
        _select = select;
        _settings = settings;
        _preservesTypes = preservesTypes;
    }

    public override Expression[] Children => new[] { _select };

    /// <inheritdoc />
    public bool StripIn(ConstructionSink sink) => _settings.Strip;

    /// <summary>
    /// With validation="preserve", copying an attribute whose typed value has a QName or NOTATION, or an element that has one, without its namespaces
    /// (copy-namespaces="no") is a type error, since the value depends on the namespace context (error-0950a and b; the condition is quoted in their comments).
    /// </summary>
    private void CheckNamespaceSensitive(NodeItem node)
    {
        if (!_preservesTypes || node.Tree.Annotations is null || (!node.IsAttribute && _settings.PreserveNamespaces))
        {
            return;
        }

        if (HasNamespaceSensitiveContent(node))
        {
            throw XsltErrors.Error("XTTE0950", "A node with a QName or NOTATION in its typed value is copied with validation=\"preserve\" without its namespace context.");
        }
    }

    private static bool HasNamespaceSensitiveContent(NodeItem node)
    {
        TreeAnnotations? annotations = node.Tree.Annotations;
        if (annotations is null || node.IsNamespace)
        {
            return false;
        }

        if (node.IsAttribute)
        {
            return ContainsQName(annotations.AttributeValue(node.Index));
        }

        if (node.NodeKind == NodeKind.Element)
        {
            if (ContainsQName(annotations.ElementValue(node.Index)))
            {
                return true;
            }

            foreach (NodeItem attribute in NodeAxes.Select(node, Axis.Attribute))
            {
                if (HasNamespaceSensitiveContent(attribute))
                {
                    return true;
                }
            }
        }

        if (node.NodeKind is NodeKind.Element or NodeKind.Document)
        {
            foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
            {
                if (child.NodeKind == NodeKind.Element && HasNamespaceSensitiveContent(child))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsQName(AtomicValue[]? values)
    {
        if (values is not null)
        {
            foreach (AtomicValue value in values)
            {
                if (value is QNameValue)
                {
                    return true;
                }
            }
        }

        return false;
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override void Process(DynamicContext context, IXdmEventSink output)
    {
        if (output is ConstructionSink sink)
        {
            bool strip = sink.Strip;
            sink.Strip = _settings.Strip;
            try
            {
                base.Process(context, output);
            }
            finally
            {
                sink.Strip = strip;
            }
        }
        else
        {
            base.Process(context, output);
        }
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var results = new List<Item>();
        SequenceIterator items = _select.Iterate(context);
        while (items.MoveNext())
        {
            if (items.Current is NodeItem node)
            {
                CheckNamespaceSensitive(node);
                results.Add(Copy(node, _settings));
            }
            else
            {
                results.Add(items.Current);
            }
        }

        return SequenceIterator.Of(results.ToArray());
    }

    /// <summary>A deep copy of <paramref name="node"/> that has no parent.</summary>
    public static NodeItem Copy(NodeItem node, ConstructionSettings settings)
    {
        var builder = new TreeBuilder(fragment: true, node.NodeKind is NodeKind.Document or NodeKind.Element ? settings.BaseUri : null) { ReplaceDuplicateAttributes = true };
        var sink = new ConstructionSink(builder, settings);
        if (node.NodeKind == NodeKind.Document && !node.IsAttribute && !node.IsNamespace)
        {
            sink.StartDocument(node.Tree.DocumentUri);
            sink.CopyNode(node);
            sink.EndDocument();
        }
        else
        {
            sink.CopyNode(node);
        }

        return sink.Finish(builder)!;
    }
}

/// <summary><c>xsl:copy</c> (XSLT 2.0 §11.9.1): a shallow copy of the context item, with the instruction's content as the content of the copy.</summary>
internal sealed class CopyExpression : ConstructorExpression
{
    private readonly Expression _body;
    private readonly bool _copyNamespaces;

    public CopyExpression(Expression body, ConstructionSettings settings, bool copyNamespaces)
        : base(NodeKind.Element, settings)
    {
        _body = body;
        _copyNamespaces = copyNamespaces;
    }

    public override Expression[] Children => new[] { _body };

    public override Item? EvaluateItem(DynamicContext context)
    {
        Item item = FocusItem(context);
        return item is NodeItem ? base.EvaluateItem(context) : item;
    }

    private static Item FocusItem(DynamicContext context) =>
        context.HasFocus ? context.ContextItem : throw XsltErrors.Error("XTTE0945", "xsl:copy is evaluated with no context item.");

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        Item item = FocusItem(context);
        if (item is not NodeItem node)
        {
            sink.Text(item.GetStringValue().AsSpan());
            return;
        }

        if (node.IsAttribute)
        {
            sink.Attribute(node.NameCode, node.Prefix, node.GetStringValue(), node.TypeCode);
            return;
        }

        if (node.IsNamespace)
        {
            sink.DeclareNamespace(NamePool.Shared.GetLocalName(node.NameCode), node.GetStringValue());
            return;
        }

        switch (node.NodeKind)
        {
            case NodeKind.Document:
                sink.StartDocument(node.Tree.DocumentUri);
                ConstructorSupport.WriteContent(_body, context, sink);
                sink.EndDocument();
                break;
            case NodeKind.Element:
                // A shallow copy has new content, so under preserve it is xs:anyType whatever the original was (XSLT 2.0 §19.2.1.1).
                sink.StartElement(node.NameCode, node.Prefix, TypeCodes.AnyType);
                if (_copyNamespaces)
                {
                    CopyNamespaces(node, sink);
                }

                ConstructorSupport.WriteContent(_body, context, sink);
                sink.EndElement();
                break;
            case NodeKind.Text:
                sink.Text(node.GetStringValue().AsSpan());
                break;
            case NodeKind.Comment:
                sink.Comment(node.GetStringValue());
                break;
            case NodeKind.ProcessingInstruction:
                sink.ProcessingInstruction(NamePool.Shared.GetLocalName(node.NameCode), node.GetStringValue());
                break;
        }
    }

    /// <summary>The namespace nodes of the source element, outermost binding first (§11.9.1: copied unless <c>copy-namespaces="no"</c>).</summary>
    private static void CopyNamespaces(NodeItem element, ConstructionSink sink)
    {
        TinyTree tree = element.Tree;
        var chain = new List<int>();
        for (int p = element.Index; p >= 0; p = tree.Parent(p))
        {
            chain.Add(p);
        }

        for (int a = chain.Count - 1; a >= 0; a--)
        {
            IndexRange ns = tree.NamespaceBindings(chain[a]);
            for (int n = ns.First; n < ns.End; n++)
            {
                sink.Namespace(tree.NsPrefix[n], tree.NsUri[n]);
            }
        }
    }
}

/// <summary>How <c>xsl:element</c> and <c>xsl:attribute</c> compute a name from a lexical QName and an optional namespace (XSLT 2.0 §11.2, §11.3).</summary>
internal sealed class XslName
{
    private readonly Expression _name;
    private readonly Expression? _namespace;
    private readonly IReadOnlyDictionary<string, string> _scope;
    private readonly bool _isAttribute;

    public XslName(Expression name, Expression? namespaceExpression, IReadOnlyDictionary<string, string> scope, bool isAttribute)
    {
        _name = name;
        _namespace = namespaceExpression;
        _scope = scope;
        _isAttribute = isAttribute;
    }

    public IEnumerable<Expression> Expressions
    {
        get
        {
            yield return _name;
            if (_namespace is not null)
            {
                yield return _namespace;
            }
        }
    }

    public void Resolve(DynamicContext context, out int nameCode, out string prefix)
    {
        string lexical = (_name.EvaluateItem(context)?.GetStringValue() ?? string.Empty).Trim();
        if (_isAttribute && _namespace is null && lexical == "xmlns")
        {
            throw XsltErrors.Error("XTDE0855", "An attribute cannot be named xmlns.");
        }

        string badName = _isAttribute ? "XTDE0850" : "XTDE0820";
        string badPrefix = _isAttribute ? "XTDE0860" : "XTDE0830";
        int colon = lexical.IndexOf(':');
        prefix = colon < 0 ? string.Empty : lexical.Substring(0, colon);
        string local = colon < 0 ? lexical : lexical.Substring(colon + 1);
        if (!ConstructorSupport.IsNCName(local) || (colon >= 0 && !ConstructorSupport.IsNCName(prefix)))
        {
            throw XsltErrors.Error(badName, "'" + lexical + "' is not a valid QName.");
        }

        string uri;
        if (_namespace is not null)
        {
            uri = (_namespace.EvaluateItem(context)?.GetStringValue() ?? string.Empty).Trim();
            if (uri.Length == 0)
            {
                prefix = string.Empty;
            }
        }
        else if (colon >= 0)
        {
            if (prefix == "xml")
            {
                uri = NamespaceUris.Xml;
            }
            else if (!_scope.TryGetValue(prefix, out string? found))
            {
                throw XsltErrors.Error(badPrefix, "The prefix of the name '" + lexical + "' is not declared.");
            }
            else
            {
                uri = found;
            }
        }
        else
        {
            uri = !_isAttribute && _scope.TryGetValue(string.Empty, out string? defaultNamespace) ? defaultNamespace : string.Empty;
        }

        if (_isAttribute && prefix.Length == 0 && local == "xmlns" && uri.Length == 0)
        {
            throw XsltErrors.Error(badName, "An attribute cannot be named xmlns.");
        }

        nameCode = NamePool.Shared.Allocate(uri, local);
    }
}

/// <summary><c>xsl:element</c> (XSLT 2.0 §11.2).</summary>
internal sealed class XslElementExpression : ConstructorExpression
{
    private readonly XslName _name;
    private readonly Expression _content;

    public XslElementExpression(XslName name, Expression content, ConstructionSettings settings)
        : base(NodeKind.Element, settings)
    {
        _name = name;
        _content = content;
    }

    public override Expression[] Children
    {
        get
        {
            var all = new List<Expression>(_name.Expressions) { _content };
            return all.ToArray();
        }
    }

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        _name.Resolve(context, out int nameCode, out string prefix);
        string uri = NamePool.Shared.GetNamespaceUri(nameCode);
        if (prefix == "xmlns" || uri == NamespaceUris.Xmlns || ((prefix == "xml") != (uri == NamespaceUris.Xml)))
        {
            throw XsltErrors.Error("XTDE0820", "The element name uses a reserved prefix or namespace.");
        }

        sink.StartElement(nameCode, prefix, TypeCodes.AnyType);
        ConstructorSupport.WriteContent(_content, context, sink);
        sink.EndElement();
    }
}

/// <summary><c>xsl:attribute</c> (XSLT 2.0 §11.3).</summary>
internal sealed class XslAttributeExpression : ConstructorExpression
{
    private readonly XslName _name;
    private readonly Expression _content;
    private readonly Expression? _separator;
    private readonly string _defaultSeparator;

    public XslAttributeExpression(XslName name, Expression content, Expression? separator, string defaultSeparator, ConstructionSettings settings)
        : base(NodeKind.Attribute, settings)
    {
        _name = name;
        _content = content;
        _separator = separator;
        _defaultSeparator = defaultSeparator;
    }

    public override Expression[] Children
    {
        get
        {
            var all = new List<Expression>(_name.Expressions) { _content };
            return all.ToArray();
        }
    }

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        _name.Resolve(context, out int nameCode, out string prefix);
        string separator = _separator is null ? _defaultSeparator : _separator.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string value = ValueOfExpression.Join(context, _content, separator);
        if (NamePool.Shared.GetNamespaceUri(nameCode) == NamespaceUris.Xmlns)
        {
            throw XsltErrors.Error("XTDE0850", "An attribute cannot be in the xmlns namespace.");
        }

        sink.Attribute(nameCode, prefix, value, TypeCodes.UntypedAtomic);
    }
}

/// <summary><c>xsl:comment</c> (XSLT 2.0 §11.7).</summary>
internal sealed class XslCommentExpression : ConstructorExpression
{
    private readonly Expression _content;
    private readonly string _defaultSeparator;

    public XslCommentExpression(Expression content, string defaultSeparator, ConstructionSettings settings)
        : base(NodeKind.Comment, settings)
    {
        _content = content;
        _defaultSeparator = defaultSeparator;
    }

    public override Expression[] Children => new[] { _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        string text = ValueOfExpression.Join(context, _content, _defaultSeparator);
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            sb.Append(text[i]);
            if (text[i] == '-' && (i + 1 == text.Length || text[i + 1] == '-'))
            {
                sb.Append(' ');
            }
        }

        sink.Comment(sb.ToString());
    }
}

/// <summary><c>xsl:processing-instruction</c> (XSLT 2.0 §11.8).</summary>
internal sealed class XslProcessingInstructionExpression : ConstructorExpression
{
    private readonly Expression _name;
    private readonly Expression _content;
    private readonly string _defaultSeparator;

    public XslProcessingInstructionExpression(Expression name, Expression content, string defaultSeparator, ConstructionSettings settings)
        : base(NodeKind.ProcessingInstruction, settings)
    {
        _name = name;
        _content = content;
        _defaultSeparator = defaultSeparator;
    }

    public override Expression[] Children => new[] { _name, _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        string target = (_name.EvaluateItem(context)?.GetStringValue() ?? string.Empty).Trim();
        if (!ConstructorSupport.IsNCName(target) || string.Equals(target, "xml", StringComparison.OrdinalIgnoreCase))
        {
            throw XsltErrors.Error("XTDE0890", "'" + target + "' is not a valid processing instruction target.");
        }

        string data = ValueOfExpression.Join(context, _content, _defaultSeparator).TrimStart(' ', '\t', '\r', '\n');
        sink.ProcessingInstruction(target, data.Replace("?>", "? >"));
    }
}

/// <summary><c>xsl:namespace</c> (XSLT 2.0 §11.6): a namespace node for the element being constructed.</summary>
internal sealed class XslNamespaceExpression : ConstructorExpression
{
    private readonly Expression _name;
    private readonly Expression _content;
    private readonly string _defaultSeparator;

    public XslNamespaceExpression(Expression name, Expression content, string defaultSeparator, ConstructionSettings settings)
        : base(NodeKind.Namespace, settings)
    {
        _name = name;
        _content = content;
        _defaultSeparator = defaultSeparator;
    }

    public override Expression[] Children => new[] { _name, _content };

    public override void Construct(DynamicContext context, ConstructionSink sink)
    {
        string prefix = (_name.EvaluateItem(context)?.GetStringValue() ?? string.Empty).Trim();
        if (prefix.Length > 0 && (!ConstructorSupport.IsNCName(prefix) || prefix == "xmlns"))
        {
            throw XsltErrors.Error("XTDE0920", "'" + prefix + "' is not a valid namespace prefix.");
        }

        if (!sink.StartTagOpen && !sink.Standalone)
        {
            throw XsltErrors.Error("XTDE0410", "A namespace node cannot follow other content of an element.");
        }

        string uri = ValueOfExpression.Join(context, _content, _defaultSeparator);
        if (prefix.Length > 0 && uri.Length == 0)
        {
            throw XsltErrors.Error("XTDE0930", "A namespace node with a prefix needs a non-empty URI.");
        }

        if (prefix == "xml" != (uri == NamespaceUris.Xml))
        {
            throw XsltErrors.Error("XTDE0925", "The prefix xml and the XML namespace must be used only together.");
        }

        if (uri == NamespaceUris.Xmlns)
        {
            throw XsltErrors.Error("XTDE0905", "A namespace node cannot have the string value " + NamespaceUris.Xmlns + ".");
        }

        sink.DeclareNamespace(prefix, uri);
    }
}

/// <summary><c>xsl:message</c> (XSLT 2.0 §17): hands the content to the message handler, and stops the transformation if it terminates.</summary>
internal sealed class MessageExpression : Expression
{
    private readonly Expression _content;
    private readonly Expression? _terminate;

    public MessageExpression(Expression content, Expression? terminate)
    {
        _content = content;
        _terminate = terminate;
    }

    public override Expression[] Children => _terminate is null ? new[] { _content } : new[] { _content, _terminate };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] content = _content.Iterate(context).ToArray();
        context.TraceHandler?.Invoke("xsl:message", content);
        if (_terminate is not null)
        {
            string value = (_terminate.EvaluateItem(context)?.GetStringValue() ?? "no").Trim();
            if (value is "yes" or "true" or "1")
            {
                throw XsltErrors.Error("XTMM9000", "Processing terminated by xsl:message.");
            }

            if (value is not ("no" or "false" or "0"))
            {
                throw XsltErrors.Error("XTDE0030", "The terminate value '" + value + "' is not yes or no.");
            }
        }

        return SequenceIterator.Empty;
    }
}

/// <summary><c>xsl:call-template</c> (XSLT 2.0 §10.1): evaluates a named template in the focus of the caller.</summary>
internal sealed class CallTemplateExpression : Expression
{
    private readonly string _name;
    private readonly Dictionary<string, NamedTemplate> _templates;
    private readonly WithParam[] _params;

    public CallTemplateExpression(string name, Dictionary<string, NamedTemplate> templates, WithParam[] parameters)
    {
        _name = name;
        _templates = templates;
        _params = parameters;
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (!_templates.TryGetValue(_name, out NamedTemplate? template))
        {
            throw XsltErrors.Error("XTDE0040", "There is no template named " + _name + ".");
        }

        var results = new List<Item>();
        TemplateEntry.Invoke(context, template.Body, WithParam.Evaluate(_params, context), null, 0, 0, results);
        return SequenceIterator.Of(results.ToArray());
    }
}

/// <summary><c>xsl:perform-sort</c> (XSLT 2.0 §13.2): returns the items of its select or content, sorted by the keys; the keys see each item as the context item.</summary>
internal sealed class PerformSortExpression : Expression
{
    private readonly Expression _input;
    private readonly SortKey[] _sorts;

    public PerformSortExpression(Expression input, SortKey[] sorts)
    {
        _input = input;
        _sorts = sorts;
    }

    public override Expression[] Children => new[] { _input };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(Sorter.Sort(context, _input.Iterate(context).ToArray(), _sorts));
}
