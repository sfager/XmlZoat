using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// The state of one transformation that is shared by every frame: the key indexes and the stripped copies of loaded documents.
/// Compiled programs stay immutable because everything that changes lives here (design.md Section 10).
/// </summary>
internal sealed class RunState
{
    /// <summary>The key indexes, by key name and then by the node a search starts from.</summary>
    public Dictionary<string, Dictionary<NodeItem, KeyIndex>> Keys { get; } = new(StringComparer.Ordinal);

    /// <summary>The documents loaded by <c>document()</c> with <c>xsl:strip-space</c> applied, by the document they came from.</summary>
    public Dictionary<NodeItem, NodeItem?> Stripped { get; } = new();

    /// <summary>The current group and grouping key (XSLT 2.0 §14.1); null outside xsl:for-each-group and inside a stylesheet function.</summary>
    public CurrentGroup? Group { get; set; }

    /// <summary>The extension objects of this run, by namespace URI.</summary>
    public IReadOnlyDictionary<string, object>? ExtensionObjects { get; set; }

    /// <summary>The substrings the groups of the regular expression captured in the current match (XSLT 2.0 §15.2); null outside xsl:matching-substring.</summary>
    public string[]? Captures { get; set; }

    /// <summary>The result trees of <c>xsl:result-document</c> so far, in the order they were completed.</summary>
    public List<ResultTree> Results { get; } = new();

    /// <summary>Greater than zero while a temporary tree is being built, where <c>xsl:result-document</c> is an error (XTDE1480).</summary>
    public int TemporaryDepth { get; set; }

    /// <summary>The counts <c>xsl:number</c> has made.</summary>
    public NumberingCache Numbering { get; } = new();

    public static RunState Of(DynamicContext context) =>
        context.Shared as RunState ?? throw XsltErrors.Error("XTDE0000", "The transformation has no run state.");
}

/// <summary>One <c>xsl:key</c> declaration (XSLT 2.0 §16.3): the nodes it applies to and the expression that computes their key values.</summary>
internal sealed class KeyDefinition
{
    public KeyDefinition(PatternAlternative[] patterns, Expression use, int slotCount)
    {
        Patterns = patterns;
        Use = use;
        SlotCount = slotCount;
    }

    public PatternAlternative[] Patterns { get; }

    public Expression Use { get; }

    public int SlotCount { get; }
}

/// <summary>All the declarations of the keys of a stylesheet, by name (XSLT 2.0 §16.3: declarations of one name add up).</summary>
internal sealed class KeyTable
{
    private readonly Dictionary<string, List<KeyDefinition>> _definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ICollation?> _collations = new(StringComparer.Ordinal);

    public bool IsEmpty => _definitions.Count == 0;

    /// <summary>Adds a declaration. All the declarations of one name must use the same collation (XTSE1220).</summary>
    public void Add(string name, KeyDefinition definition, ICollation? collation)
    {
        if (_collations.TryGetValue(name, out ICollation? existing))
        {
            if ((existing?.Uri ?? string.Empty) != (collation?.Uri ?? string.Empty))
            {
                throw XsltErrors.Error("XTSE1220", "The declarations of the key " + name + " use different collations.");
            }

            _definitions[name].Add(definition);
            return;
        }

        _collations[name] = collation;
        _definitions[name] = new List<KeyDefinition> { definition };
    }

    public bool TryGet(string name, out List<KeyDefinition>? definitions, out ICollation? collation)
    {
        collation = null;
        if (_definitions.TryGetValue(name, out definitions))
        {
            collation = _collations[name];
            return true;
        }

        return false;
    }
}

/// <summary>The nodes of one tree, indexed by the values of one key.</summary>
internal sealed class KeyIndex
{
    private sealed class Bucket
    {
        public List<NodeItem> Nodes { get; } = new();

        public Item[]? Shared { get; set; }
    }

    private readonly Dictionary<string, Bucket> _exact = new(StringComparer.Ordinal);
    private readonly List<KeyValuePair<string, NodeItem>> _strings = new();
    private readonly List<KeyValuePair<AtomicValue, NodeItem>> _others = new();
    private readonly ICollation? _collation;

    public KeyIndex(ICollation? collation) => _collation = collation;

    /// <summary>False while the index is being built; a key that is needed to build itself is circular (XSLT 2.0 §16.3, XTDE0640).</summary>
    public bool IsComplete { get; set; }

    /// <summary>Records that <paramref name="node"/> has the key value <paramref name="value"/>.</summary>
    public void Add(AtomicValue value, NodeItem node)
    {
        if (_collation is not null && value is StringValue)
        {
            _strings.Add(new KeyValuePair<string, NodeItem>(value.GetStringValue(), node));
            return;
        }

        if (value is not (NumericValue or StringValue or BooleanValue))
        {
            _others.Add(new KeyValuePair<AtomicValue, NodeItem>(value, node));
            return;
        }

        string? text = Normalize(value);
        if (text is null)
        {
            return;
        }

        if (!_exact.TryGetValue(text, out Bucket? bucket))
        {
            _exact[text] = bucket = new Bucket();
        }

        List<NodeItem> nodes = bucket.Nodes;
        if (nodes.Count == 0 || !nodes[nodes.Count - 1].Equals(node))
        {
            nodes.Add(node);
        }
    }

    /// <summary>Adds to <paramref name="into"/> the nodes whose key value equals <paramref name="value"/> (XPath 2.0 §3.5.1 <c>eq</c>, with an untyped value taken as a string).</summary>
    public void Find(AtomicValue value, List<NodeItem> into, in ComparisonContext comparison)
    {
        if (value is not (NumericValue or StringValue or BooleanValue))
        {
            foreach (KeyValuePair<AtomicValue, NodeItem> pair in _others)
            {
                if (ValueComparer.AreComparable(pair.Key, value, equalityOnly: true) && ValueComparer.Compare(pair.Key, ComparisonOperator.Eq, value, comparison))
                {
                    into.Add(pair.Value);
                }
            }

            return;
        }

        if (_collation is not null && value is StringValue)
        {
            string wanted = value.GetStringValue();
            foreach (KeyValuePair<string, NodeItem> pair in _strings)
            {
                if (_collation.AreEqual(pair.Key, wanted))
                {
                    into.Add(pair.Value);
                }
            }

            return;
        }

        string? text = Normalize(value);
        if (text is not null && _exact.TryGetValue(text, out Bucket? bucket))
        {
            into.AddRange(bucket.Nodes);
        }
    }

    /// <summary>
    /// The nodes with one value, as an array that every lookup of that value shares and none may change: they were indexed in document
    /// order, each once, so there is nothing to sort. Null where the value has to be searched for, so that <see cref="Find"/> must be used.
    /// </summary>
    public Item[]? FindShared(AtomicValue value)
    {
        if (value is not (NumericValue or StringValue or BooleanValue) || (_collation is not null && value is StringValue))
        {
            return null;
        }

        string? text = Normalize(value);
        if (text is null || !_exact.TryGetValue(text, out Bucket? bucket))
        {
            return Array.Empty<Item>();
        }

        if (bucket.Shared is null)
        {
            var shared = new Item[bucket.Nodes.Count];
            for (int i = 0; i < shared.Length; i++)
            {
                shared[i] = bucket.Nodes[i];
            }

            bucket.Shared = shared;
        }

        return bucket.Shared;
    }

    /// <summary>A string that is equal for values that compare equal, and different for those that do not; null for NaN, which equals nothing.</summary>
    private static string? Normalize(AtomicValue value)
    {
        switch (value)
        {
            case NumericValue number:
                // Positive and negative zero are equal (XPath 2.0 §3.5.1) but are not written alike.
                double d = number.ToDouble();
                return number.IsNaN ? null : "n" + (d == 0 ? 0 : d).ToString("R", CultureInfo.InvariantCulture);
            case StringValue:
                return "s" + value.GetStringValue();
            case BooleanValue:
                return "b" + value.GetStringValue();
            default:
                return "t" + value.Type.Code.ToString(CultureInfo.InvariantCulture) + " " + value.GetStringValue();
        }
    }
}

/// <summary>The function <c>key(name, value, top?)</c> (XSLT 2.0 §16.4): the nodes with a key value, in document order.</summary>
internal sealed class KeyExpression : Expression
{
    private readonly Expression _name;
    private readonly Expression _value;
    private readonly Expression? _top;
    private readonly KeyTable _keys;
    private readonly Core.Types.Casting.INamespaceResolver _namespaces;

    public KeyExpression(Expression name, Expression value, Expression? top, KeyTable keys, Core.Types.Casting.INamespaceResolver namespaces)
    {
        _name = name;
        _value = value;
        _top = top;
        _keys = keys;
        _namespaces = namespaces;
    }

    public override SequenceType StaticType => SequenceType.AnyItems;

    public override Expression[] Children => _top is null ? new[] { _name, _value } : new[] { _name, _value, _top };

    protected override Dependencies LocalDependencies => Dependencies.ContextItem | Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string name = QNames.Resolve(_name.EvaluateItem(context)?.GetStringValue() ?? string.Empty, _namespaces, string.Empty, "XTDE1260", "key name");
        if (!_keys.TryGet(name, out List<KeyDefinition>? definitions, out ICollation? collation))
        {
            throw XsltErrors.Error("XTDE1260", "There is no xsl:key named " + name + ".");
        }

        Item[] values = Sequences.Atomize(_value.Iterate(context)).ToArray();
        NodeItem? top;
        if (_top is not null)
        {
            top = _top.EvaluateItem(context) as NodeItem ?? throw XsltErrors.Error("XTTE1100", "The third argument of key() is not a node.");
        }
        else
        {
            top = context.HasFocus ? context.ContextItem as NodeItem : null;
            if (top is null)
            {
                throw XsltErrors.Error("XTDE1270", "key() was called when the context item is not a node.");
            }
        }

        NodeItem start = top;
        while (start.Parent is { } parent)
        {
            start = parent;
        }

        if (start.NodeKind != NodeKind.Document)
        {
            throw XsltErrors.Error("XTDE1270", "key() was called for a node in a tree whose root is not a document node.");
        }

        if (_top is not null)
        {
            start = top;
        }

        KeyIndex index = IndexFor(context, name, definitions!, collation, start);
        // One value, the usual case: its nodes are the answer as they stand.
        if (values.Length == 1 && index.FindShared((AtomicValue)values[0]) is { } shared)
        {
            return SequenceIterator.Of(shared);
        }

        var comparison = new ComparisonContext(context.DefaultCollation, context.ImplicitTimezoneMinutes);
        var found = new List<NodeItem>();
        foreach (Item value in values)
        {
            index.Find((AtomicValue)value, found, comparison);
        }

        NodeItem[] nodes = found.ToArray();
        int count = NodeSorter.SortDistinct(nodes, nodes.Length);
        var result = new Item[count];
        Array.Copy(nodes, result, count);
        return SequenceIterator.Of(result);
    }

    private static KeyIndex IndexFor(DynamicContext context, string name, List<KeyDefinition> definitions, ICollation? collation, NodeItem start)
    {
        RunState state = RunState.Of(context);
        if (!state.Keys.TryGetValue(name, out Dictionary<NodeItem, KeyIndex>? byTree))
        {
            state.Keys[name] = byTree = new Dictionary<NodeItem, KeyIndex>();
        }

        if (byTree.TryGetValue(start, out KeyIndex? existing))
        {
            return existing.IsComplete ? existing : throw XsltErrors.Error("XTDE0640", "The key " + name + " depends on itself.");
        }

        var index = new KeyIndex(collation);
        byTree[start] = index;
        try
        {
            Walk(context, definitions, index, start);
        }
        catch
        {
            byTree.Remove(start);
            throw;
        }

        index.IsComplete = true;
        return index;
    }

    /// <summary>
    /// Indexes <paramref name="start"/> and what is below it, in document order: each element, then its attributes, then its children.
    /// A node is only made for a position that a pattern of the key could match.
    /// </summary>
    private static void Walk(DynamicContext context, List<KeyDefinition> definitions, KeyIndex index, NodeItem start)
    {
        if (start.IsAttribute || start.IsNamespace)
        {
            Index(context, definitions, index, start);
            return;
        }

        bool attributes = false;
        foreach (KeyDefinition definition in definitions)
        {
            foreach (PatternAlternative pattern in definition.Patterns)
            {
                attributes |= pattern.CouldMatchAttributes;
            }
        }

        TinyTree tree = start.Tree;
        int end = tree.SubtreeEnd(start.Index);
        for (int i = start.Index; i < end; i++)
        {
            if (CouldMatch(definitions, tree, i))
            {
                Index(context, definitions, index, NodeItem.ForTreeNode(tree, i));
            }

            if (attributes && tree.Kind(i) == NodeKind.Element)
            {
                IndexRange range = tree.Attributes(i);
                for (int a = range.First; a < range.End; a++)
                {
                    Index(context, definitions, index, NodeItem.ForAttribute(tree, a));
                }
            }
        }
    }

    private static bool CouldMatch(List<KeyDefinition> definitions, TinyTree tree, int node)
    {
        foreach (KeyDefinition definition in definitions)
        {
            foreach (PatternAlternative pattern in definition.Patterns)
            {
                if (pattern.CouldMatchTreeNode(tree, node))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void Index(DynamicContext context, List<KeyDefinition> definitions, KeyIndex index, NodeItem node)
    {
        foreach (KeyDefinition definition in definitions)
        {
            bool matches = false;
            foreach (PatternAlternative pattern in definition.Patterns)
            {
                if (pattern.Matches(context, node))
                {
                    matches = true;
                    break;
                }
            }

            if (!matches)
            {
                continue;
            }

            DynamicContext frame = context.CreateFrame(definition.SlotCount);
            frame.Host = null;
            frame.SetFocus(node, 1, 1);
            SequenceIterator used = Sequences.Atomize(definition.Use.Iterate(frame));
            while (used.MoveNext())
            {
                index.Add((AtomicValue)used.Current, node);
            }
        }
    }
}
