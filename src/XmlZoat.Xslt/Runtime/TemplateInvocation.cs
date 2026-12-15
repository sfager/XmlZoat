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

    public ApplyTemplatesExpression(Expression select, string mode, ModeTable modes)
    {
        _select = select;
        _mode = mode;
        _modes = modes;
    }

    public override Expression[] Children => new[] { _select };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var nodes = new List<NodeItem>();
        SequenceIterator selected = _select.Iterate(context);
        while (selected.MoveNext())
        {
            if (selected.Current is not NodeItem node)
            {
                throw ErrorCodes.CreateException(
                    new XdmQName("err", XmlZoat.Core.Names.NamespaceUris.Err, "XTTE0510"),
                    "The select expression of xsl:apply-templates returned an item that is not a node.");
            }

            nodes.Add(node);
        }

        var results = new List<Item>();
        RuleSet rules = _modes.Get(_mode);
        for (int i = 0; i < nodes.Count; i++)
        {
            ApplyTo(context, rules, nodes[i], i + 1, nodes.Count, results);
        }

        return SequenceIterator.Of(results.ToArray());
    }

    /// <summary>Applies the best rule, or the built-in rule of the node kind (XSLT 2.0 §6.6), to one node.</summary>
    internal static void ApplyTo(DynamicContext context, RuleSet rules, NodeItem node, int position, int size, List<Item> results)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        TemplateRule? rule = rules.Find(context, node);
        using (context.EnterDepth())
        {
            if (rule is not null)
            {
                DynamicContext frame = context.CreateFrame(rule.Body.SlotCount);
                frame.SetFocus(node, position, size);
                SequenceIterator body = rule.Body.Expression.Iterate(frame);
                while (body.MoveNext())
                {
                    results.Add(body.Current);
                }

                return;
            }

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

        var sb = new System.Text.StringBuilder();
        SequenceIterator items = Sequences.Atomize(_content.Iterate(context));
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

        // A zero-length text node is not part of the result (XDM: text nodes are never empty in a tree).
        return sb.Length == 0 ? SequenceIterator.Empty : SequenceIterator.Of(new Item[] { TextNode.Create(sb.ToString()) });
    }
}
