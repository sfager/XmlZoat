using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// One alternative of a match pattern (XSLT 2.0 §5.5.2). A path pattern is matched from the node upwards by
/// <see cref="PatternMatcher"/>. For any other, a node matches if, for some ancestor-or-self of the node as the context
/// item, the pattern evaluated as an expression selects the node.
/// </summary>
internal sealed class PatternAlternative
{
    private readonly Expression _expression;
    private readonly int _slotCount;
    private readonly PatternMatcher? _matcher;
    private readonly int _currentSlot;

    public PatternAlternative(Expression expression, int slotCount, double defaultPriority, int currentSlot = -1)
    {
        _currentSlot = currentSlot;
        _expression = expression;
        _slotCount = slotCount;
        DefaultPriority = defaultPriority;
        _matcher = PatternMatcher.Create(expression);
    }

    /// <summary>The priority of the pattern when the template has no <c>priority</c> attribute (§6.4).</summary>
    public double DefaultPriority { get; }

    /// <summary>False only if the node at <paramref name="index"/> of <paramref name="tree"/>, not an attribute or namespace node, cannot match.</summary>
    public bool CouldMatchTreeNode(TinyTree tree, int index) => _matcher?.CouldMatchTreeNode(tree, index) ?? true;

    /// <summary>False only if no attribute node can match.</summary>
    public bool CouldMatchAttributes => _matcher?.CouldMatchAttributes ?? true;

    public bool Matches(DynamicContext context, NodeItem node)
    {
        if (_matcher is not null)
        {
            if (!_matcher.CouldMatch(node))
            {
                return false;
            }

            try
            {
                return _matcher.Matches(_matcher.HasPredicates ? CreateFrame(context, node) : null, node);
            }
            catch (XmlZoatException e) when (e.ErrorCode.LocalName == "XPDY0050")
            {
                // A predicate that starts at the root, evaluated in a tree with no document node (§5.5.4).
                return false;
            }
        }

        DynamicContext frame = CreateFrame(context, node);
        for (NodeItem? candidate = node; candidate is not null; candidate = candidate.Parent)
        {
            frame.SetFocus(candidate, 1, 1);
            try
            {
                SequenceIterator selected = _expression.Iterate(frame);
                while (selected.MoveNext())
                {
                    if (selected.Current is NodeItem found && found.Equals(node))
                    {
                        return true;
                    }
                }
            }
            catch (XmlZoatException e) when (e.ErrorCode.LocalName == "XPDY0050")
            {
                // A pattern that starts at the root, evaluated for a node in a tree with no document node, does not match (match-178, 183 and 190; inferred from the suite).
            }
        }

        return false;
    }

    private DynamicContext CreateFrame(DynamicContext context, NodeItem node)
    {
        DynamicContext frame = context.CreateFrame(_slotCount);

        // current() in a pattern is the node being matched (XSLT 2.0 §12.4.1).
        if (_currentSlot >= 0)
        {
            frame.Variables[_currentSlot] = new SequenceValue(new Item[] { node });
        }

        return frame;
    }
}

/// <summary>A template rule: one pattern alternative of one <c>xsl:template</c> in one mode.</summary>
internal sealed class TemplateRule
{
    public TemplateRule(PatternAlternative pattern, double priority, int precedence, int importFloor, int order, int sequence, TemplateBody body, bool explicitPriority = false)
    {
        ExplicitPriority = explicitPriority;
        ImportFloor = importFloor;
        Sequence = sequence;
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

    /// <summary>Rules with a precedence above this and below <see cref="Precedence"/> come from modules imported by the module of this rule (used by <c>xsl:apply-imports</c>).</summary>
    public int ImportFloor { get; }

    /// <summary>A unique, ascending number that makes the ordering of rules total.</summary>
    public int Sequence { get; }

    /// <summary>True if the template has a <c>priority</c> attribute: its union pattern is then one rule, which <c>xsl:next-match</c> does not reach again through another alternative.</summary>
    public bool ExplicitPriority { get; }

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
    /// <summary>Used for a mode that has no rules and so was never created.</summary>
    public static readonly RuleSet Empty = new(string.Empty);

    public RuleSet(string name) => Name = name;

    /// <summary>The mode, as its Clark name; empty for the default mode.</summary>
    public string Name { get; }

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
            if (c != 0)
            {
                return c;
            }

            c = b.Order.CompareTo(a.Order);
            return c != 0 ? c : b.Sequence.CompareTo(a.Sequence);
        });
    }

    /// <summary>The best rule ranking below <paramref name="current"/> that matches the node: what <c>xsl:next-match</c> selects (XSLT 2.0 §6.7).</summary>
    public TemplateRule? FindAfter(DynamicContext context, NodeItem node, TemplateRule current)
    {
        int i = Array.IndexOf(_sorted, current);
        for (i++; i > 0 && i < _sorted.Length; i++)
        {
            // With an explicit priority the alternatives of a union pattern are one rule, which has already been used.
            if (current.ExplicitPriority && ReferenceEquals(_sorted[i].Body, current.Body))
            {
                continue;
            }

            if (_sorted[i].Pattern.Matches(context, node))
            {
                return _sorted[i];
            }
        }

        return null;
    }

    /// <summary>The best rule from a module imported by the module of <paramref name="current"/> that matches the node: what <c>xsl:apply-imports</c> selects (XSLT 2.0 §6.6).</summary>
    public TemplateRule? FindImported(DynamicContext context, NodeItem node, TemplateRule current)
    {
        foreach (TemplateRule rule in _sorted)
        {
            if (rule.Precedence > current.ImportFloor && rule.Precedence < current.Precedence && rule.Pattern.Matches(context, node))
            {
                return rule;
            }
        }

        return null;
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
            _modes[mode] = set = new RuleSet(mode);
        }

        return set;
    }

    /// <summary>The rules of a mode at run time; a mode nothing was declared for has none. Never changes the table, so executables stay immutable.</summary>
    public RuleSet Lookup(string mode) => _modes.TryGetValue(mode, out RuleSet? set) ? set : RuleSet.Empty;

    /// <summary>Whether any template or apply-templates named <paramref name="mode"/>.</summary>
    public bool Contains(string mode) => _modes.ContainsKey(mode);

    public IEnumerable<RuleSet> All => _modes.Values;
}
