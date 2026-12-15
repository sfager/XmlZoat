using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// One alternative of a match pattern (XSLT 2.0 §5.5.2). A node matches if, for some ancestor-or-self of the node
/// as the context item, the pattern evaluated as an expression selects the node; a pattern that is a single step
/// with no predicates is decided from the node alone.
/// </summary>
internal sealed class PatternAlternative
{
    private readonly Expression _expression;
    private readonly int _slotCount;
    private readonly AxisStepExpression? _simple;

    public PatternAlternative(Expression expression, int slotCount, double defaultPriority)
    {
        _expression = expression;
        _slotCount = slotCount;
        DefaultPriority = defaultPriority;
        if (expression is AxisStepExpression { Predicates.Length: 0 } step && step.Axis is Axis.Child or Axis.Attribute)
        {
            _simple = step;
        }
    }

    /// <summary>The priority of the pattern when the template has no <c>priority</c> attribute (§6.4).</summary>
    public double DefaultPriority { get; }

    public bool Matches(DynamicContext context, NodeItem node)
    {
        if (_simple is not null)
        {
            // child::test matches a node that is not an attribute; attribute::test matches an attribute.
            bool attribute = node.IsAttribute;
            if (_simple.Axis == Axis.Attribute ? !attribute : attribute || node.IsNamespace || node.NodeKind == NodeKind.Document)
            {
                return false;
            }

            return _simple.Test.Matches(node);
        }

        DynamicContext frame = context.CreateFrame(_slotCount);
        for (NodeItem? candidate = node; candidate is not null; candidate = candidate.Parent)
        {
            frame.SetFocus(candidate, 1, 1);
            SequenceIterator selected = _expression.Iterate(frame);
            while (selected.MoveNext())
            {
                if (selected.Current is NodeItem found && found.Equals(node))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>A template rule: one pattern alternative of one <c>xsl:template</c> in one mode.</summary>
internal sealed class TemplateRule
{
    public TemplateRule(PatternAlternative pattern, double priority, int precedence, int order, TemplateBody body)
    {
        Pattern = pattern;
        Priority = priority;
        Precedence = precedence;
        Order = order;
        Body = body;
    }

    public PatternAlternative Pattern { get; }

    public double Priority { get; }

    /// <summary>The import precedence of the stylesheet module; higher wins.</summary>
    public int Precedence { get; }

    /// <summary>The position in the stylesheet, so that among equals the last rule wins (the recovery XSLT 2.0 §6.4 allows for a conflict).</summary>
    public int Order { get; }

    public TemplateBody Body { get; }
}

/// <summary>The compiled content of a template and the frame size it needs.</summary>
internal sealed class TemplateBody
{
    public TemplateBody(Expression expression, int slotCount, TemplateParam[]? parameters = null)
    {
        Expression = expression;
        SlotCount = slotCount;
        Params = parameters ?? Array.Empty<TemplateParam>();
    }

    public Expression Expression { get; }

    public int SlotCount { get; }

    /// <summary>The <c>xsl:param</c> declarations, in order; each is bound before the body runs.</summary>
    public TemplateParam[] Params { get; }
}

/// <summary>The template rules of one mode, best first.</summary>
internal sealed class RuleSet
{
    private readonly List<TemplateRule> _rules = new();
    private TemplateRule[] _sorted = Array.Empty<TemplateRule>();

    public void Add(TemplateRule rule) => _rules.Add(rule);

    /// <summary>Orders the rules: higher import precedence first, then higher priority, then later in the stylesheet.</summary>
    public void Freeze()
    {
        _sorted = _rules.ToArray();
        Array.Sort(_sorted, (a, b) =>
        {
            int c = b.Precedence.CompareTo(a.Precedence);
            if (c != 0)
            {
                return c;
            }

            c = b.Priority.CompareTo(a.Priority);
            return c != 0 ? c : b.Order.CompareTo(a.Order);
        });
    }

    /// <summary>The best rule whose pattern matches the node, or null if only the built-in rule applies.</summary>
    public TemplateRule? Find(DynamicContext context, NodeItem node)
    {
        foreach (TemplateRule rule in _sorted)
        {
            if (rule.Pattern.Matches(context, node))
            {
                return rule;
            }
        }

        return null;
    }
}

/// <summary>The modes of a stylesheet, by name; the default mode has the empty name.</summary>
internal sealed class ModeTable
{
    private readonly Dictionary<string, RuleSet> _modes = new(StringComparer.Ordinal);

    public RuleSet Get(string mode)
    {
        if (!_modes.TryGetValue(mode, out RuleSet? set))
        {
            _modes[mode] = set = new RuleSet();
        }

        return set;
    }

    public IEnumerable<RuleSet> All => _modes.Values;
}
