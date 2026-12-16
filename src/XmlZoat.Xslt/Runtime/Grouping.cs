using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>The current group and current grouping key (XSLT 2.0 §14.1, §14.2) while an <c>xsl:for-each-group</c> body runs.</summary>
internal sealed class CurrentGroup
{
    public CurrentGroup(Item[] items, AtomicValue? key)
    {
        Items = items;
        Key = key;
    }

    public Item[] Items { get; }

    public AtomicValue? Key { get; }
}

/// <summary>How <c>xsl:for-each-group</c> forms its groups (XSLT 2.0 §14.3).</summary>
internal enum GroupingMethod
{
    By,
    Adjacent,
    StartingWith,
    EndingWith,
}

/// <summary><c>xsl:for-each-group</c> (XSLT 2.0 §14): forms groups from the selected items, orders them, and evaluates the body once per group.</summary>
internal sealed class ForEachGroupExpression : Expression
{
    private readonly Expression _select;
    private readonly GroupingMethod _method;
    private readonly Expression? _key;
    private readonly ScopedPattern? _pattern;
    private readonly Expression? _collation;
    private readonly SortKey[] _sorts;
    private readonly Expression _body;

    public ForEachGroupExpression(Expression select, GroupingMethod method, Expression? key, ScopedPattern? pattern, Expression? collation, SortKey[] sorts, Expression body)
    {
        _select = select;
        _method = method;
        _key = key;
        _pattern = pattern;
        _collation = collation;
        _sorts = sorts;
        _body = body;
    }

    public override Expression[] Children => _key is null ? new[] { _select, _body } : new[] { _select, _key, _body };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    private sealed class Group
    {
        public readonly List<Item> Items = new();
        public AtomicValue? Key;
        public int LastIndex = -1;
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] population = _select.Iterate(context).ToArray();
        RunState state = RunState.Of(context);
        CurrentGroup? savedGroup = state.Group;
        DynamicContext.SavedFocus saved = context.SaveFocus();
        object? savedHost = context.Host;
        if (savedHost is TemplateState { Rule: not null } templateState)
        {
            context.Host = templateState.WithoutRule();
        }

        try
        {
            ICollation? collation = null;
            if (_collation?.EvaluateItem(context)?.GetStringValue().Trim() is { Length: > 0 } uri)
            {
                collation = context.ResolveCollation(uri);
                if (collation.Uri == CodepointCollation.CollationUri)
                {
                    collation = null;
                }
            }

            List<Group> groups = Form(context, population, collation);
            int[] order;
            var firsts = new Item[groups.Count];
            for (int i = 0; i < firsts.Length; i++)
            {
                firsts[i] = groups[i].Items[0];
            }

            if (_sorts.Length > 0 && groups.Count > 1)
            {
                order = Sorter.SortOrder(context, firsts, _sorts, i => state.Group = new CurrentGroup(groups[i].Items.ToArray(), groups[i].Key));
            }
            else
            {
                order = new int[groups.Count];
                for (int i = 0; i < order.Length; i++)
                {
                    order[i] = i;
                }
            }

            var results = new List<Item>();
            for (int n = 0; n < order.Length; n++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                Group group = groups[order[n]];
                state.Group = new CurrentGroup(group.Items.ToArray(), group.Key);
                context.SetFocus(group.Items[0], n + 1, order.Length);
                SequenceIterator body = _body.Iterate(context);
                while (body.MoveNext())
                {
                    results.Add(body.Current);
                }
            }

            return SequenceIterator.Of(results.ToArray());
        }
        finally
        {
            state.Group = savedGroup;
            context.RestoreFocus(saved);
            context.Host = savedHost;
        }
    }

    private List<Group> Form(DynamicContext context, Item[] population, ICollation? collation)
    {
        var groups = new List<Group>();
        switch (_method)
        {
            case GroupingMethod.By:
                FormByKey(context, population, collation, groups);
                break;
            case GroupingMethod.Adjacent:
                FormAdjacent(context, population, collation, groups);
                break;
            default:
                FormByPattern(context, population, groups);
                break;
        }

        return groups;
    }

    private void FormByKey(DynamicContext context, Item[] population, ICollation? collation, List<Group> groups)
    {
        var exact = new Dictionary<string, Group>(StringComparer.Ordinal);
        var others = new List<Group>();
        var comparison = new ComparisonContext(collation ?? CodepointCollation.Instance, context.ImplicitTimezoneMinutes);
        for (int i = 0; i < population.Length; i++)
        {
            context.SetFocus(population[i], i + 1, population.Length);
            SequenceIterator keys = Sequences.Atomize(_key!.Iterate(context));
            while (keys.MoveNext())
            {
                var value = (AtomicValue)keys.Current;
                Group? group = null;
                string? text = collation is not null && value is StringValue ? null : Normalize(value);
                if (text is not null)
                {
                    exact.TryGetValue(text, out group);
                }
                else
                {
                    foreach (Group candidate in others)
                    {
                        if (Equal(candidate.Key!, value, collation, comparison))
                        {
                            group = candidate;
                            break;
                        }
                    }
                }

                if (group is null)
                {
                    group = new Group { Key = value };
                    groups.Add(group);
                    if (text is not null)
                    {
                        exact[text] = group;
                    }
                    else
                    {
                        others.Add(group);
                    }
                }

                // An item whose keys are equal is added to the group once (§14.3).
                if (group.LastIndex != i)
                {
                    group.Items.Add(population[i]);
                    group.LastIndex = i;
                }
            }
        }
    }

    private void FormAdjacent(DynamicContext context, Item[] population, ICollation? collation, List<Group> groups)
    {
        var comparison = new ComparisonContext(collation ?? CodepointCollation.Instance, context.ImplicitTimezoneMinutes);
        Group? current = null;
        for (int i = 0; i < population.Length; i++)
        {
            context.SetFocus(population[i], i + 1, population.Length);
            SequenceIterator keys = Sequences.Atomize(_key!.Iterate(context));
            if (!keys.MoveNext())
            {
                throw XsltErrors.Error("XTTE1100", "The group-adjacent key of an item is the empty sequence.");
            }

            var value = (AtomicValue)keys.Current;
            if (keys.MoveNext())
            {
                throw XsltErrors.Error("XTTE1100", "The group-adjacent key of an item is a sequence of more than one item.");
            }

            if (current is null || !Equal(current.Key!, value, collation, comparison))
            {
                current = new Group { Key = value };
                groups.Add(current);
            }

            current.Items.Add(population[i]);
        }
    }

    private void FormByPattern(DynamicContext context, Item[] population, List<Group> groups)
    {
        Group? current = null;
        bool starting = _method == GroupingMethod.StartingWith;
        for (int i = 0; i < population.Length; i++)
        {
            if (population[i] is not NodeItem node)
            {
                throw XsltErrors.Error("XTTE1120", "An item selected by xsl:for-each-group with group-starting-with or group-ending-with is not a node.");
            }

            bool matches = _pattern!.Matches(context, node);

            if (current is null || (starting && matches))
            {
                current = new Group();
                groups.Add(current);
            }

            current.Items.Add(node);
            if (!starting && matches)
            {
                current = null;
            }
        }
    }

    /// <summary>Equality for grouping: <c>eq</c> under the collation, NaN equal to NaN, and values that cannot be compared unequal (§14.3).</summary>
    private static bool Equal(AtomicValue a, AtomicValue b, ICollation? collation, in ComparisonContext comparison)
    {
        if (a is NumericValue { IsNaN: true } && b is NumericValue { IsNaN: true })
        {
            return true;
        }

        if (collation is not null && a is StringValue && b is StringValue)
        {
            return collation.AreEqual(a.GetStringValue(), b.GetStringValue());
        }

        return ValueComparer.AreComparable(a, b, equalityOnly: true) && ValueComparer.Compare(a, ComparisonOperator.Eq, b, comparison);
    }

    /// <summary>A string that is equal for values that compare equal under <c>eq</c> and the codepoint collation, or null if the value needs a pairwise comparison.</summary>
    private static string? Normalize(AtomicValue value)
    {
        switch (value)
        {
            case NumericValue number:
                return number.IsNaN ? "nNaN" : "n" + number.ToDouble().ToString("R", CultureInfo.InvariantCulture);
            case StringValue:
                return "s" + value.GetStringValue();
            case BooleanValue:
                return "b" + value.GetStringValue();
            default:
                return null;
        }
    }
}

/// <summary><c>current-group()</c> (XSLT 2.0 §14.1): the items of the group being processed, or the empty sequence outside <c>xsl:for-each-group</c>.</summary>
internal sealed class CurrentGroupExpression : Expression
{
    public override Expression[] Children => Array.Empty<Expression>();

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(RunState.Of(context).Group?.Items ?? Array.Empty<Item>());
}

/// <summary><c>current-grouping-key()</c> (XSLT 2.0 §14.2): the key shared by the current group, or the empty sequence for a group formed by a pattern or outside <c>xsl:for-each-group</c>.</summary>
internal sealed class CurrentGroupingKeyExpression : Expression
{
    public override Expression[] Children => Array.Empty<Expression>();

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context) =>
        RunState.Of(context).Group?.Key is { } key ? SequenceIterator.Of(new Item[] { key }) : SequenceIterator.Of(Array.Empty<Item>());
}
