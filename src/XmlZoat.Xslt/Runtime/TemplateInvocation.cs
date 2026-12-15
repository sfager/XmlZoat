using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary><c>xsl:apply-templates</c> (XSLT 2.0 §6): applies the best template rule of a mode to each selected node.</summary>
internal sealed class ApplyTemplatesExpression : Expression
{
    private readonly Expression _select;
    private readonly string _mode;
    private readonly ModeTable _modes;
    private readonly SortKey[] _sorts;
    private readonly WithParam[] _params;

    public ApplyTemplatesExpression(Expression select, string mode, ModeTable modes, SortKey[]? sorts = null, WithParam[]? parameters = null)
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
        Item[] selected = _select.Iterate(context).ToArray();
        if (_sorts.Length > 0)
        {
            selected = Sorter.Sort(context, selected, _sorts);
        }

        ParamArgument[]? arguments = WithParam.Evaluate(_params, context);
        var results = new List<Item>();
        RuleSet rules = _modes.Get(_mode);
        for (int i = 0; i < selected.Length; i++)
        {
            if (selected[i] is not NodeItem node)
            {
                throw XsltErrors.Error("XTTE0520", "The select expression of xsl:apply-templates returned an item that is not a node.");
            }

            ApplyTo(context, rules, node, i + 1, selected.Length, results, arguments);
        }

        return SequenceIterator.Of(results.ToArray());
    }

    /// <summary>Applies the best rule, or the built-in rule of the node kind (XSLT 2.0 §6.6), to one node.</summary>
    internal static void ApplyTo(DynamicContext context, RuleSet rules, NodeItem node, int position, int size, List<Item> results, ParamArgument[]? arguments = null)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        TemplateRule? rule = rules.Find(context, node);
        if (rule is not null)
        {
            TemplateEntry.Invoke(context, rule.Body, arguments, node, position, size, results);
            return;
        }

        using (context.EnterDepth())
        {
            BuiltIn(context, rules, node, results);
        }
    }

    private static void BuiltIn(DynamicContext context, RuleSet rules, NodeItem node, List<Item> results)
    {
        if (node.IsAttribute || node.IsNamespace || node.NodeKind == NodeKind.Text)
        {
            results.Add(TextNode.Create(node.GetStringValue()));
            return;
        }

        if (node.NodeKind is NodeKind.Document or NodeKind.Element)
        {
            var children = new List<NodeItem>(NodeAxes.Select(node, Axis.Child));
            for (int i = 0; i < children.Count; i++)
            {
                ApplyTo(context, rules, children[i], i + 1, children.Count, results);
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
        builder.Text(value.AsSpan());
        return NodeItem.Root(builder.Build());
    }
}

/// <summary><c>xsl:value-of</c> (XSLT 2.0 §11.4.2): the items joined with the separator, as one text node.</summary>
internal sealed class ValueOfExpression : Expression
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

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string separator = _defaultSeparator;
        if (_separator is not null)
        {
            separator = _separator.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        }

        string text = Join(context, _content, separator);

        // A zero-length text node is not part of the result (XDM: text nodes are never empty in a tree).
        return text.Length == 0 ? SequenceIterator.Empty : SequenceIterator.Of(new Item[] { TextNode.Create(text) });
    }

    /// <summary>The atomized items of <paramref name="content"/> joined with <paramref name="separator"/> (XSLT 2.0 §11.4.2).</summary>
    public static string Join(DynamicContext context, Expression content, string separator)
    {
        var sb = new System.Text.StringBuilder();
        SequenceIterator items = Sequences.Atomize(content.Iterate(context));
        bool first = true;
        while (items.MoveNext())
        {
            if (!first)
            {
                sb.Append(separator);
            }

            sb.Append(items.Current.GetStringValue());
            first = false;
        }

        return sb.ToString();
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
