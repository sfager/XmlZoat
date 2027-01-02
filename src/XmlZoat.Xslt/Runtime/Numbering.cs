using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// A pattern (XSLT 2.0 §5.5.2) that is evaluated as an expression in the frame of the instruction that holds it, so it sees local variables:
/// a node matches if the expression selects it with some ancestor-or-self as the context item. The captured substrings of
/// <c>xsl:analyze-string</c> are empty inside it (§15.2).
/// </summary>
internal sealed class ScopedPattern
{
    private readonly Expression? _expression;
    private readonly PatternAlternative[]? _alternatives;

    /// <summary>A pattern that is evaluated in the frame of the instruction, so it can use local variables.</summary>
    public ScopedPattern(Expression expression) => _expression = expression;

    /// <summary>A pattern compiled on its own, which has no access to local variables and matches the root of any tree.</summary>
    public ScopedPattern(PatternAlternative[] alternatives, bool isStable)
    {
        _alternatives = alternatives;
        IsStable = isStable;
    }

    /// <summary>Whether a node that matches once matches for the rest of the transformation, so that counts of matching nodes can be kept.</summary>
    public bool IsStable { get; }

    /// <summary>Whether <paramref name="node"/> matches; changes the focus of <paramref name="context"/>, which the caller restores.</summary>
    public bool Matches(DynamicContext context, NodeItem node)
    {
        RunState state = RunState.Of(context);
        string[]? savedCaptures = state.Captures;
        state.Captures = null;
        try
        {
            if (_alternatives is not null)
            {
                foreach (PatternAlternative alternative in _alternatives)
                {
                    if (alternative.Matches(context, node))
                    {
                        return true;
                    }
                }

                return false;
            }

            for (NodeItem? candidate = node; candidate is not null; candidate = candidate.Parent)
            {
                context.SetFocus(candidate, 1, 1);
                SequenceIterator selected = _expression!.Iterate(context);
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
        finally
        {
            state.Captures = savedCaptures;
        }
    }
}

/// <summary>The <c>level</c> attribute of <c>xsl:number</c>.</summary>
internal enum NumberLevel
{
    Single,
    Multiple,
    Any,
}

/// <summary><c>xsl:number</c> (XSLT 2.0 §12): formats a place marker, given by <c>value</c> or computed from the position of a node, as a string.</summary>
internal sealed class NumberExpression : Expression
{
    // In a tree of fewer nodes than this, counting again costs less than keeping what was counted: a temporary tree is often numbered once.
    private const int SmallTree = 32;

    private readonly Expression? _value;
    private readonly bool _backwardsCompatible;
    private readonly Expression? _select;
    private readonly NumberLevel _level;
    private readonly ScopedPattern? _count;
    private readonly ScopedPattern? _from;
    private readonly Expression? _format;
    private readonly Expression? _ordinal;
    private readonly Expression? _groupingSeparator;
    private readonly Expression? _groupingSize;
    private readonly Expression? _lang;
    private readonly Expression? _letterValue;

    public NumberExpression(Expression? value, Expression? select, NumberLevel level, ScopedPattern? count, ScopedPattern? from, Expression? format, Expression? ordinal, Expression? groupingSeparator, Expression? groupingSize, Expression? lang, Expression? letterValue, bool backwardsCompatible = false)
    {
        _value = value;
        _backwardsCompatible = backwardsCompatible;
        _select = select;
        _level = level;
        _count = count;
        _from = from;
        _format = format;
        _ordinal = ordinal;
        _groupingSeparator = groupingSeparator;
        _groupingSize = groupingSize;
        _lang = lang;
        _letterValue = letterValue;
    }

    public override Expression[] Children
    {
        get
        {
            var children = new List<Expression>();
            if (_value is not null)
            {
                children.Add(_value);
            }

            if (_select is not null)
            {
                children.Add(_select);
            }

            return children.ToArray();
        }
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string format = _format?.EvaluateItem(context)?.GetStringValue() ?? "1";
        string? ordinal = _ordinal?.EvaluateItem(context)?.GetStringValue();
        string? separator = _groupingSeparator?.EvaluateItem(context)?.GetStringValue();
        int size = 0;
        if (_groupingSize?.EvaluateItem(context)?.GetStringValue().Trim() is { } sizeText && !int.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out size))
        {
            throw XsltErrors.Error("XTDE0030", "The grouping-size '" + sizeText + "' is not an integer.");
        }

        if (_lang?.EvaluateItem(context)?.GetStringValue() is { Length: > 0 } lang && !IsLanguage(lang))
        {
            throw XsltErrors.Error("XTDE0030", "The lang '" + lang + "' is not a valid language.");
        }

        if (_letterValue?.EvaluateItem(context)?.GetStringValue().Trim() is { } letterValue && letterValue is not ("alphabetic" or "traditional"))
        {
            throw XsltErrors.Error("XTDE0030", "The letter-value '" + letterValue + "' is not alphabetic or traditional.");
        }

        if (_backwardsCompatible && _value is not null)
        {
            // XSLT 2.0 §12.3: with a version below 2.0 only the first item counts, converted by fn:number, and NaN is written as it is.
            Item? first = CompatibilityConversions.First(_value, context);
            if (first is null || double.IsNaN(CompatibilityConversions.Number(first)))
            {
                return SequenceIterator.Of(new Item[] { StringValue.Of("NaN") });
            }

            return SequenceIterator.Of(new Item[] { StringValue.Of(NumberFormatter.Format(NumbersOf(CompatibilityConversions.Number(first)), format, ordinal, separator, size)) });
        }

        List<long> numbers = _value is not null ? FromValue(context) : FromPosition(context);
        return SequenceIterator.Of(new Item[] { StringValue.Of(NumberFormatter.Format(numbers, format, ordinal, separator, size)) });
    }

    /// <summary>Whether <paramref name="text"/> is a language code of the form of <c>xs:language</c>.</summary>
    internal static bool IsLanguage(string text)
    {
        string[] parts = text.Trim().Split('-');
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 8)
            {
                return false;
            }

            foreach (char c in parts[i])
            {
                if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' || (i > 0 && c is >= '0' and <= '9')))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static List<long> NumbersOf(double value)
    {
        // xs:integer(round(number($V))): round half up.
        double rounded = Math.Floor(value + 0.5);
        if (double.IsInfinity(rounded) || rounded < 0 || rounded > long.MaxValue)
        {
            throw XsltErrors.Error("XTDE0980", "The value of xsl:number is not a non-negative integer.");
        }

        return new List<long> { (long)rounded };
    }

    private List<long> FromValue(DynamicContext context)
    {
        var numbers = new List<long>();
        SequenceIterator atoms = Sequences.Atomize(_value!.Iterate(context));
        while (atoms.MoveNext())
        {
            double d;
            switch (atoms.Current)
            {
                case NumericValue number:
                    d = number.ToDouble();
                    break;
                case StringValue text when double.TryParse(text.GetStringValue().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed):
                    d = parsed;
                    break;
                default:
                    throw XsltErrors.Error("XTDE0980", "The value of xsl:number cannot be converted to an integer.");
            }

            // xs:integer(round(number($V))): round half up.
            double rounded = Math.Floor(d + 0.5);
            if (double.IsNaN(rounded) || double.IsInfinity(rounded) || rounded < 0 || rounded > long.MaxValue)
            {
                throw XsltErrors.Error("XTDE0980", "The value of xsl:number is not a non-negative integer.");
            }

            numbers.Add((long)rounded);
        }

        return numbers;
    }

    private List<long> FromPosition(DynamicContext context)
    {
        NodeItem selected = SelectedNode(context);
        DynamicContext.SavedFocus saved = context.SaveFocus();
        try
        {
            switch (_level)
            {
                case NumberLevel.Single:
                    return Single(context, selected);
                case NumberLevel.Multiple:
                    return Multiple(context, selected);
                default:
                    return Any(context, selected);
            }
        }
        finally
        {
            context.RestoreFocus(saved);
        }
    }

    private NodeItem SelectedNode(DynamicContext context)
    {
        if (_select is null)
        {
            Item? current = null;
            try
            {
                current = context.ContextItem;
            }
            catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "XPDY0002")
            {
            }

            if (current is not NodeItem contextNode)
            {
                throw XsltErrors.Error("XTTE0990", "xsl:number has no value or select attribute and the context item is not a node.");
            }

            return contextNode;
        }

        Item[] items = _select.Iterate(context).ToArray();
        if (items.Length != 1 || items[0] is not NodeItem node)
        {
            throw XsltErrors.Error("XTTE1000", "The select attribute of xsl:number is not a single node.");
        }

        return node;
    }

    /// <summary>The default for <c>count</c>: a node of the same kind and, if it has a name, the same name as the selected node.</summary>
    private bool MatchesCount(DynamicContext context, NodeItem node, NodeItem selected)
    {
        if (_count is not null)
        {
            return _count.Matches(context, node);
        }

        return node.NodeKind == selected.NodeKind && (selected.NameCode < 0 || node.NameCode == selected.NameCode);
    }

    private bool MatchesFrom(DynamicContext context, NodeItem node) =>
        node.Parent is null || (_from is not null && _from.Matches(context, node));

    private List<long> Single(DynamicContext context, NodeItem selected)
    {
        NodeItem? counted = null;
        for (NodeItem? n = selected; n is not null; n = n.Parent)
        {
            if (MatchesCount(context, n, selected))
            {
                counted = n;
                break;
            }
        }

        var result = new List<long>();
        if (counted is null || !InFromSubtree(context, selected, counted))
        {
            return result;
        }

        result.Add(1 + PrecedingSiblingsCounted(context, counted, selected));
        return result;
    }

    private List<long> Multiple(DynamicContext context, NodeItem selected)
    {
        var chain = new List<NodeItem>();
        for (NodeItem? n = selected; n is not null; n = n.Parent)
        {
            if (MatchesCount(context, n, selected))
            {
                chain.Add(n);
            }
        }

        var result = new List<long>();
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            if (InFromSubtree(context, selected, chain[i]))
            {
                result.Add(1 + PrecedingSiblingsCounted(context, chain[i], selected));
            }
        }

        return result;
    }

    /// <summary>Whether <paramref name="counted"/> is in the subtree of the innermost ancestor-or-self of <paramref name="selected"/> that matches <c>from</c>.</summary>
    private bool InFromSubtree(DynamicContext context, NodeItem selected, NodeItem counted)
    {
        NodeItem? from = null;
        for (NodeItem? n = selected; n is not null; n = n.Parent)
        {
            if (MatchesFrom(context, n))
            {
                from = n;
                break;
            }
        }

        for (NodeItem? n = counted; n is not null; n = n.Parent)
        {
            if (from is not null && n.Equals(from))
            {
                return true;
            }
        }

        return false;
    }

    private long PrecedingSiblingsCounted(DynamicContext context, NodeItem node, NodeItem selected)
    {
        if (node.IsAttribute || node.IsNamespace || node.Parent is not { } parent)
        {
            return 0;
        }

        TinyTree tree = node.Tree;
        if (tree.Count < SmallTree || (_count is not null && !_count.IsStable))
        {
            long all = 0;
            for (int child = tree.FirstChild(parent.Index); child >= 0 && child != node.Index; child = tree.NextSibling(child))
            {
                if (MatchesCount(context, NodeItem.ForTreeNode(tree, child), selected))
                {
                    all++;
                }
            }

            return all;
        }

        // Each matching node is numbered once. The mark of a parent is how far its children have been counted, so that later siblings carry on from there.
        TreeNumbering numbering = RunState.Of(context).Numbering.For(this, tree);
        int[] ordinals = numbering.Siblings ??= new int[tree.Count];
        if (ordinals[node.Index] > 0)
        {
            return ordinals[node.Index] - 1;
        }

        var key = _count is null ? new SiblingKey(parent.Index, selected.NodeKind, selected.NameCode) : new SiblingKey(parent.Index, default, 0);
        bool resume = numbering.Marks.TryGetValue(key, out SiblingMark mark);
        int counted = resume ? mark.Count : 0;
        for (int child = resume ? tree.NextSibling(mark.Child) : tree.FirstChild(parent.Index); child >= 0 && child != node.Index; child = tree.NextSibling(child))
        {
            if (MatchesCount(context, NodeItem.ForTreeNode(tree, child), selected))
            {
                ordinals[child] = ++counted;
            }
        }

        ordinals[node.Index] = counted + 1;
        numbering.Marks[key] = new SiblingMark(node.Index, counted + 1);
        return counted;
    }

    /// <summary>
    /// The number of <c>level="any"</c> from the counts kept for the tree. The patterns are tried on the nodes an uncached count would
    /// try them on, less those already counted: back to the nearest node with a count or matching <c>from</c>, then forwards to the node.
    /// </summary>
    private long AnyFromKept(DynamicContext context, NodeItem selected)
    {
        TinyTree tree = selected.Tree;
        bool attribute = selected.IsAttribute || selected.IsNamespace;
        if (attribute)
        {
            // No attribute or namespace node is on the way back over the tree, so by default only the selected one is counted.
            if (MatchesFrom(context, selected) || _count is null)
            {
                return MatchesCount(context, selected, selected) ? 1 : 0;
            }
        }

        int last = attribute ? selected.Parent!.Index : selected.Index;

        // counts[i] is one more than the number at node i, and 0 where that is not yet known. With no count attribute it depends on
        // the kind and name of the selected node, so only nodes of that kind and name have one.
        int[] counts = RunState.Of(context).Numbering.For(this, tree).Any ??= new int[tree.Count];
        int start = last;
        int running = 0;
        for (; start >= 0; start--)
        {
            NodeItem node = NodeItem.ForTreeNode(tree, start);
            if (counts[start] > 0 && (_count is not null || MatchesCount(context, node, selected)))
            {
                running = counts[start] - 1;
                start++;
                break;
            }

            if (MatchesFrom(context, node))
            {
                break;
            }
        }

        if (start < 0)
        {
            return 0;
        }

        for (int i = start; i <= last; i++)
        {
            if (MatchesCount(context, NodeItem.ForTreeNode(tree, i), selected))
            {
                counts[i] = ++running + 1;
            }
            else if (_count is not null)
            {
                counts[i] = running + 1;
            }
        }

        if (attribute && MatchesCount(context, selected, selected))
        {
            running++;
        }

        return running;
    }

    private List<long> Any(DynamicContext context, NodeItem selected)
    {
        if (selected.Tree.Count >= SmallTree && (_count?.IsStable ?? true) && (_from?.IsStable ?? true) && (!(selected.IsAttribute || selected.IsNamespace) || selected.Parent is not null))
        {
            long kept = AnyFromKept(context, selected);
            return kept > 0 ? new List<long> { kept } : new List<long>();
        }

        var result = new List<long>();
        TinyTree tree = selected.Tree;

        // The nodes that precede the selected node, and its ancestors, are the tree nodes before it in document order; an attribute counts after its parent element.
        int last = selected.IsAttribute || selected.IsNamespace ? (selected.Parent?.Index ?? 0) : selected.Index;
        // The selected node itself counts as a candidate for the start of counting (erratum to §12.2, bug 5849).
        bool attribute = selected.IsAttribute || selected.IsNamespace;
        bool startsAtSelf = attribute && MatchesFrom(context, selected);
        int fromIndex = -1;
        if (!startsAtSelf)
        {
            for (int i = last; i >= 0; i--)
            {
                if (MatchesFrom(context, NodeItem.ForTreeNode(tree, i)))
                {
                    fromIndex = i;
                    break;
                }
            }

            if (fromIndex < 0)
            {
                return result;
            }
        }

        long count = 0;
        for (int i = startsAtSelf ? last + 1 : fromIndex; i <= last; i++)
        {
            if (MatchesCount(context, NodeItem.ForTreeNode(tree, i), selected))
            {
                count++;
            }
        }

        if ((selected.IsAttribute || selected.IsNamespace) && MatchesCount(context, selected, selected))
        {
            count++;
        }

        if (count > 0)
        {
            result.Add(count);
        }

        return result;
    }
}

/// <summary>What <c>xsl:number</c> has counted in one run of a transformation, by tree and then by instruction. A tree that is no longer used is not kept.</summary>
internal sealed class NumberingCache
{
    private readonly ConditionalWeakTable<TinyTree, Dictionary<NumberExpression, TreeNumbering>> _trees = new();

    public TreeNumbering For(NumberExpression instruction, TinyTree tree)
    {
        Dictionary<NumberExpression, TreeNumbering> instructions = _trees.GetValue(tree, _ => new Dictionary<NumberExpression, TreeNumbering>());
        if (!instructions.TryGetValue(instruction, out TreeNumbering? numbering))
        {
            instructions.Add(instruction, numbering = new TreeNumbering());
        }

        return numbering;
    }
}

/// <summary>The counts of one <c>xsl:number</c> instruction in one tree, by node index.</summary>
internal sealed class TreeNumbering
{
    public int[]? Any { get; set; }

    public int[]? Siblings { get; set; }

    public Dictionary<SiblingKey, SiblingMark> Marks { get; } = new();
}

/// <summary>How far the children of a parent have been counted: the last child counted and its number.</summary>
internal readonly struct SiblingMark
{
    public SiblingMark(int child, int count)
    {
        Child = child;
        Count = count;
    }

    public int Child { get; }

    public int Count { get; }
}

/// <summary>The children of one parent that one sequence of sibling numbers runs over.</summary>
internal readonly struct SiblingKey : IEquatable<SiblingKey>
{
    private readonly int _parent;
    private readonly NodeKind _kind;
    private readonly int _name;

    public SiblingKey(int parent, NodeKind kind, int name)
    {
        _parent = parent;
        _kind = kind;
        _name = name;
    }

    public bool Equals(SiblingKey other) => _parent == other._parent && _kind == other._kind && _name == other._name;

    public override bool Equals(object? obj) => obj is SiblingKey other && Equals(other);

    public override int GetHashCode() => unchecked((((_parent * 397) ^ (int)_kind) * 397) ^ _name);
}
