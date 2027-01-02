using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary><c>xsl:apply-templates</c> (XSLT 2.0 §6): applies the best template rule of a mode to each selected node.</summary>
internal sealed class ApplyTemplatesExpression : Expression, ISequenceWriter
{
    private readonly Expression _select;
    private readonly string? _mode;
    private readonly ModeTable _modes;
    private readonly SortKey[] _sorts;
    private readonly WithParam[] _params;

    public ApplyTemplatesExpression(Expression select, string? mode, ModeTable modes, SortKey[]? sorts = null, WithParam[]? parameters = null)
    {
        _select = select;
        _mode = mode;
        _modes = modes;
        _sorts = sorts ?? Array.Empty<SortKey>();
        _params = parameters ?? Array.Empty<WithParam>();
    }

    public override Expression[] Children => new[] { _select };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var results = new List<Item>();
        Run(context, results, null);
        return SequenceIterator.Of(results.ToArray());
    }

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink) => Run(context, null, sink);

    private void Run(DynamicContext context, List<Item>? results, ConstructionSink? sink)
    {
        Item[] selected = _select.Iterate(context).ToArray();
        if (_sorts.Length > 0)
        {
            selected = Sorter.Sort(context, selected, _sorts);
        }

        ParamArgument[]? arguments = WithParam.Evaluate(_params, context);
        RuleSet rules = _mode is null
            ? (context.Host as TemplateState)?.Rules ?? _modes.Lookup(string.Empty)
            : _modes.Lookup(_mode);
        for (int i = 0; i < selected.Length; i++)
        {
            if (selected[i] is not NodeItem node)
            {
                throw XsltErrors.Error("XTTE0520", "The select expression of xsl:apply-templates returned an item that is not a node.");
            }

            ApplyTo(context, rules, node, i + 1, selected.Length, results, sink, arguments);
        }
    }

    /// <summary>Applies the best rule, or the built-in rule of the node kind (XSLT 2.0 §6.6), to one node.</summary>
    internal static void ApplyTo(DynamicContext context, RuleSet rules, NodeItem node, int position, int size, List<Item>? results, ConstructionSink? sink, ParamArgument[]? arguments = null)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        TemplateRule? rule = rules.Find(context, node);
        if (rule is not null)
        {
            TemplateEntry.Invoke(context, rule.Body, arguments, node, position, size, results, rule, rules, sink);
            return;
        }

        using (context.EnterDepth())
        {
            BuiltIn(context, rules, node, results, sink, arguments);
        }
    }

    /// <summary>The built-in template rule for the kind of <paramref name="node"/> (XSLT 2.0 §6.6).</summary>
    internal static void BuiltIn(DynamicContext context, RuleSet rules, NodeItem node, List<Item>? results, ConstructionSink? sink, ParamArgument[]? arguments)
    {
        if (node.IsAttribute || node.IsNamespace || node.NodeKind == NodeKind.Text)
        {
            string value = node.GetStringValue();
            if (sink is not null)
            {
                sink.Text(value.AsSpan());
            }
            else
            {
                results!.Add(TextNode.Create(value));
            }

            return;
        }

        if (node.NodeKind is NodeKind.Document or NodeKind.Element)
        {
            var children = new List<NodeItem>(NodeAxes.Select(node, Axis.Child));
            for (int i = 0; i < children.Count; i++)
            {
                ApplyTo(context, rules, children[i], i + 1, children.Count, results, sink, arguments);
            }
        }
    }
}

/// <summary>
/// <c>xsl:next-match</c> and <c>xsl:apply-imports</c> (XSLT 2.0 §6.6, §6.7): apply the next best template rule, or the next best one
/// from an imported module, to the context node, in the current mode and with the focus unchanged.
/// </summary>
internal sealed class NextRuleExpression : Expression, ISequenceWriter
{
    private readonly bool _imports;
    private readonly WithParam[] _params;

    public NextRuleExpression(bool imports, WithParam[] parameters)
    {
        _imports = imports;
        _params = parameters;
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var results = new List<Item>();
        Run(context, results, null);
        return SequenceIterator.Of(results.ToArray());
    }

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink) => Run(context, null, sink);

    private void Run(DynamicContext context, List<Item>? results, ConstructionSink? sink)
    {
        string name = _imports ? "xsl:apply-imports" : "xsl:next-match";
        if (context.Host is not TemplateState { Rule: { } current, Rules: { } rules })
        {
            throw XsltErrors.Error("XTDE0560", name + " was evaluated when there is no current template rule.");
        }

        if (!context.HasFocus || context.ContextItem is not NodeItem node)
        {
            throw XsltErrors.Error("XTTE0510", name + " needs a node as the context item.");
        }

        ParamArgument[]? arguments = WithParam.Evaluate(_params, context);
        TemplateRule? next = _imports ? rules.FindImported(context, node, current) : rules.FindAfter(context, node, current);
        if (next is not null)
        {
            TemplateEntry.Invoke(context, next.Body, arguments, node, context.Position, context.Size, results, next, rules, sink);
        }
        else
        {
            using (context.EnterDepth())
            {
                ApplyTemplatesExpression.BuiltIn(context, rules, node, results, sink, arguments);
            }
        }
    }
}

/// <summary>Makes text nodes for the built-in rules and <c>xsl:value-of</c>.</summary>
internal static class TextNode
{
    public static NodeItem Create(string value)
    {
        var builder = new TreeBuilder(fragment: true, null);
        if (value.Length == 0)
        {
            builder.EmptyTextNode();
        }
        else
        {
            builder.Text(value.AsSpan());
        }

        return NodeItem.Root(builder.Build());
    }
}

/// <summary><c>xsl:value-of</c> (XSLT 2.0 §11.4.2): the items joined with the separator, as one text node.</summary>
internal sealed class ValueOfExpression : Expression, ISequenceWriter
{
    private readonly Expression _content;
    private readonly Expression? _separator;
    private readonly string _defaultSeparator;

    public ValueOfExpression(Expression content, Expression? separator, string defaultSeparator)
    {
        _content = content;
        _separator = separator;
        _defaultSeparator = defaultSeparator;
    }

    public override Expression[] Children => _separator is null ? new[] { _content } : new[] { _content, _separator };

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink) => sink.Text(Value(context).AsSpan());

    private string Value(DynamicContext context)
    {
        string separator = _defaultSeparator;
        if (_separator is not null)
        {
            separator = _separator.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        }

        return Join(context, _content, separator);
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string text = Value(context);

        // A zero-length text node is not part of the result (XDM: text nodes are never empty in a tree).
        return text.Length == 0 ? SequenceIterator.Empty : SequenceIterator.Of(new Item[] { TextNode.Create(text) });
    }

    /// <summary>
    /// The string value of simple content (XSLT 2.0 §5.7.2): zero-length text nodes are discarded, adjacent text nodes are merged, the sequence is
    /// atomized and the strings are joined with <paramref name="separator"/>. It applies to <c>select</c> as to content (treat-as-0101).
    /// </summary>
    public static string Join(DynamicContext context, Expression content, string separator)
    {
        var sb = new System.Text.StringBuilder();
        SequenceIterator items = content.Iterate(context);
        bool first = true;
        bool previousText = false;
        while (items.MoveNext())
        {
            Item item = items.Current;
            if (item is NodeItem { NodeKind: NodeKind.Text, IsAttribute: false, IsNamespace: false } textNode)
            {
                string value = textNode.GetStringValue();
                if (value.Length == 0)
                {
                    continue;
                }

                if (!first && !previousText)
                {
                    sb.Append(separator);
                }

                sb.Append(value);
                previousText = true;
                first = false;
                continue;
            }

            previousText = false;
            if (item is not NodeItem)
            {
                Append(item);
                continue;
            }

            // Atomizing a node may give several values (a list type) or none.
            SequenceIterator atoms = Sequences.Atomize(SequenceIterator.Of(new[] { item }));
            while (atoms.MoveNext())
            {
                Append(atoms.Current);
            }
        }

        return sb.ToString();

        void Append(Item atom)
        {
            if (!first)
            {
                sb.Append(separator);
            }

            sb.Append(atom.GetStringValue());
            first = false;
        }
    }
}
/// <summary>The implicit <c>select="child::node()"</c> of <c>xsl:apply-templates</c>: the context item must be a node (XSLT 2.0 §6.1).</summary>
internal sealed class ImplicitSelectExpression : Expression
{
    private readonly Expression _children;

    public ImplicitSelectExpression(Expression children) => _children = children;

    public override Expression[] Children => new[] { _children };

    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        if (!context.HasFocus || context.ContextItem is not NodeItem)
        {
            throw XsltErrors.Error("XTTE0510", "xsl:apply-templates without a select attribute needs a node as the context item.");
        }

        return _children.Iterate(context);
    }
}
