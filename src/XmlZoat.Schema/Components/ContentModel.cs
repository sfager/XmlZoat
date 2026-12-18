using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace XmlZoat.Schema.Components;

/// <summary>
/// A node of a compiled content model: an immutable regular-expression-like tree over element particles, with counted
/// repetition. Matching takes derivatives (<see cref="ContentModel.Step"/>), so an occurrence range such as
/// <c>maxOccurs="100000"</c> costs one counter and not one automaton state per repetition (design.md Section 7).
/// </summary>
internal abstract class ContentModelNode
{
}

internal sealed class CmEmpty : ContentModelNode
{
    public static readonly CmEmpty Instance = new();
}

/// <summary>Matches nothing.</summary>
internal sealed class CmNull : ContentModelNode
{
    public static readonly CmNull Instance = new();
}

/// <summary>One element particle. <see cref="Id"/> tells particles apart even when they declare the same element.</summary>
internal sealed class CmElement : ContentModelNode
{
    public CmElement(ElementDeclaration declaration, int id)
    {
        Declaration = declaration;
        Id = id;
    }

    public ElementDeclaration Declaration { get; }

    public int Id { get; }
}

internal sealed class CmSequence : ContentModelNode
{
    public CmSequence(ContentModelNode[] items)
    {
        Items = items;
    }

    public ContentModelNode[] Items { get; }
}

internal sealed class CmChoice : ContentModelNode
{
    public CmChoice(ContentModelNode[] items)
    {
        Items = items;
    }

    public ContentModelNode[] Items { get; }
}

/// <summary>An <c>xs:all</c> group: the items may appear in any order.</summary>
internal sealed class CmAll : ContentModelNode
{
    public CmAll(ContentModelNode[] items)
    {
        Items = items;
    }

    public ContentModelNode[] Items { get; }
}

internal sealed class CmRepeat : ContentModelNode
{
    public CmRepeat(ContentModelNode inner, int min, int max)
    {
        Inner = inner;
        Min = min;
        Max = max;
    }

    public ContentModelNode Inner { get; }

    public int Min { get; }

    public int Max { get; }
}

/// <summary>Builds and runs content models (XSD 1.1 Part 1 §3.8.4 "Element Sequence Valid", §3.8.6 "Schema Component Constraint: Unique Particle Attribution").</summary>
internal static class ContentModel
{
    /// <summary>Compiles <paramref name="particle"/> (null is the empty content model).</summary>
    public static ContentModelNode Build(Particle? particle)
    {
        int id = 0;
        return particle is null ? CmEmpty.Instance : Build(particle, ref id);
    }

    private static ContentModelNode Build(Particle particle, ref int id)
    {
        ContentModelNode term;
        if (particle.Term is ElementDeclaration element)
        {
            term = new CmElement(element, id++);
        }
        else
        {
            var group = (ModelGroup)particle.Term;
            var items = new List<ContentModelNode>(group.Particles.Count);
            foreach (Particle child in group.Particles)
            {
                items.Add(Build(child, ref id));
            }

            ContentModelNode[] array = items.ToArray();
            term = group.Compositor switch
            {
                Compositor.Sequence => MakeSequence(array),
                Compositor.Choice => new CmChoice(array),
                _ => new CmAll(array),
            };
        }

        return MakeRepeat(term, particle.Min, particle.Max);
    }

    private static ContentModelNode MakeRepeat(ContentModelNode inner, int min, int max)
    {
        if (max == 0 || inner is CmEmpty)
        {
            return CmEmpty.Instance;
        }

        if (inner is CmNull)
        {
            return min == 0 ? CmEmpty.Instance : CmNull.Instance;
        }

        return min == 1 && max == 1 ? inner : new CmRepeat(inner, min, max);
    }

    private static ContentModelNode MakeSequence(ContentModelNode[] items)
    {
        var flat = new List<ContentModelNode>(items.Length);
        foreach (ContentModelNode item in items)
        {
            if (item is CmNull)
            {
                return CmNull.Instance;
            }

            if (item is CmSequence inner)
            {
                flat.AddRange(inner.Items);
            }
            else if (item is not CmEmpty)
            {
                flat.Add(item);
            }
        }

        return flat.Count == 0 ? CmEmpty.Instance : flat.Count == 1 ? flat[0] : new CmSequence(flat.ToArray());
    }

    /// <summary>Whether the empty sequence of elements is accepted.</summary>
    public static bool IsNullable(ContentModelNode node)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmEmpty:
                return true;
            case CmSequence sequence:
                foreach (ContentModelNode item in sequence.Items)
                {
                    if (!IsNullable(item))
                    {
                        return false;
                    }
                }

                return true;
            case CmChoice choice:
                foreach (ContentModelNode item in choice.Items)
                {
                    if (IsNullable(item))
                    {
                        return true;
                    }
                }

                return false;
            case CmAll all:
                foreach (ContentModelNode item in all.Items)
                {
                    if (!IsNullable(item))
                    {
                        return false;
                    }
                }

                return true;
            case CmRepeat repeat:
                return repeat.Min == 0 || IsNullable(repeat.Inner);
            default:
                return false;
        }
    }

    /// <summary>The element particle that can consume an element named <paramref name="local"/> in <paramref name="ns"/> next, or null.</summary>
    public static CmElement? FindFirst(ContentModelNode node, string ns, string local)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmElement element:
                return element.Declaration.Name == local && element.Declaration.TargetNamespace == ns ? element : null;
            case CmSequence sequence:
                foreach (ContentModelNode item in sequence.Items)
                {
                    CmElement? found = FindFirst(item, ns, local);
                    if (found is not null)
                    {
                        return found;
                    }

                    if (!IsNullable(item))
                    {
                        return null;
                    }
                }

                return null;
            case CmChoice choice:
                foreach (ContentModelNode item in choice.Items)
                {
                    CmElement? found = FindFirst(item, ns, local);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            case CmAll all:
                foreach (ContentModelNode item in all.Items)
                {
                    CmElement? found = FindFirst(item, ns, local);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            case CmRepeat repeat:
                return repeat.Max == 0 ? null : FindFirst(repeat.Inner, ns, local);
            default:
                return null;
        }
    }

    /// <summary>Every element particle that can come next, for the ambiguity check.</summary>
    private static void CollectFirst(ContentModelNode node, List<CmElement> into)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmElement element:
                into.Add(element);
                break;
            case CmSequence sequence:
                foreach (ContentModelNode item in sequence.Items)
                {
                    CollectFirst(item, into);
                    if (!IsNullable(item))
                    {
                        break;
                    }
                }

                break;
            case CmChoice choice:
                foreach (ContentModelNode item in choice.Items)
                {
                    CollectFirst(item, into);
                }

                break;
            case CmAll all:
                foreach (ContentModelNode item in all.Items)
                {
                    CollectFirst(item, into);
                }

                break;
            case CmRepeat repeat:
                if (repeat.Max != 0)
                {
                    CollectFirst(repeat.Inner, into);
                }

                break;
        }
    }

    /// <summary>The model that remains after <paramref name="element"/> has consumed one element; <see cref="CmNull"/> if it cannot.</summary>
    public static ContentModelNode Step(ContentModelNode node, CmElement element)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmElement e:
                return ReferenceEquals(e, element) ? CmEmpty.Instance : CmNull.Instance;
            case CmSequence sequence:
                var alternatives = new List<ContentModelNode>();
                for (int i = 0; i < sequence.Items.Length; i++)
                {
                    ContentModelNode d = Step(sequence.Items[i], element);
                    if (d is not CmNull)
                    {
                        var rest = new ContentModelNode[sequence.Items.Length - i];
                        rest[0] = d;
                        Array.Copy(sequence.Items, i + 1, rest, 1, rest.Length - 1);
                        alternatives.Add(MakeSequence(rest));
                    }

                    if (!IsNullable(sequence.Items[i]))
                    {
                        break;
                    }
                }

                return MakeChoice(alternatives);
            case CmChoice choice:
                var branches = new List<ContentModelNode>();
                foreach (ContentModelNode item in choice.Items)
                {
                    branches.Add(Step(item, element));
                }

                return MakeChoice(branches);
            case CmAll all:
                var permutations = new List<ContentModelNode>();
                for (int i = 0; i < all.Items.Length; i++)
                {
                    ContentModelNode d = Step(all.Items[i], element);
                    if (d is not CmNull)
                    {
                        var items = (ContentModelNode[])all.Items.Clone();
                        items[i] = d;
                        permutations.Add(new CmAll(items));
                    }
                }

                return MakeChoice(permutations);
            case CmRepeat repeat:
                ContentModelNode first = Step(repeat.Inner, element);
                if (first is CmNull)
                {
                    return CmNull.Instance;
                }

                ContentModelNode remaining = MakeRepeat(
                    repeat.Inner,
                    repeat.Min > 0 ? repeat.Min - 1 : 0,
                    repeat.Max == Particle.Unbounded ? Particle.Unbounded : repeat.Max - 1);
                return MakeSequence(new[] { first, remaining });
            default:
                return CmNull.Instance;
        }
    }

    /// <summary>The union of <paramref name="alternatives"/>, dropping those that match nothing and duplicates.</summary>
    private static ContentModelNode MakeChoice(List<ContentModelNode> alternatives)
    {
        var kept = new List<ContentModelNode>(alternatives.Count);
        foreach (ContentModelNode alternative in alternatives)
        {
            if (alternative is CmChoice nested)
            {
                kept.AddRange(nested.Items);
            }
            else if (alternative is not CmNull)
            {
                kept.Add(alternative);
            }
        }

        if (kept.Count <= 1)
        {
            return kept.Count == 0 ? CmNull.Instance : kept[0];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var distinct = new List<ContentModelNode>(kept.Count);
        foreach (ContentModelNode alternative in kept)
        {
            if (seen.Add(KeyOf(alternative)))
            {
                distinct.Add(alternative);
            }
        }

        return distinct.Count == 1 ? distinct[0] : new CmChoice(distinct.ToArray());
    }

    /// <summary>
    /// Checks Unique Particle Attribution: from every reachable state at most one particle may accept a given element name.
    /// Returns the name of an ambiguous element, or null. A model with more reachable states than the exploration limit is
    /// accepted unchecked.
    /// </summary>
    public static string? FindAmbiguity(ContentModelNode root)
    {
        const int Limit = 300;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<ContentModelNode>();
        var first = new List<CmElement>();
        queue.Enqueue(root);
        seen.Add(KeyOf(root));
        while (queue.Count > 0)
        {
            ContentModelNode state = queue.Dequeue();
            first.Clear();
            CollectFirst(state, first);
            for (int i = 0; i < first.Count; i++)
            {
                for (int j = i + 1; j < first.Count; j++)
                {
                    ElementDeclaration a = first[i].Declaration;
                    ElementDeclaration b = first[j].Declaration;
                    if (first[i].Id != first[j].Id && a.Name == b.Name && a.TargetNamespace == b.TargetNamespace)
                    {
                        return a.Name;
                    }
                }
            }

            foreach (CmElement element in first.ToArray())
            {
                ContentModelNode next = Step(state, element);

                if (next is not CmNull && seen.Count < Limit && seen.Add(KeyOf(next)) && !(next is CmChoice { Items.Length: > 8 }))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return null;
    }

    private static string KeyOf(ContentModelNode node)
    {
        var sb = new StringBuilder();
        AppendKey(node, sb);
        return sb.ToString();
    }

    private static void AppendKey(ContentModelNode node, StringBuilder sb)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmEmpty:
                sb.Append('E');
                break;
            case CmNull:
                sb.Append('N');
                break;
            case CmElement e:
                sb.Append('e').Append(e.Id);
                break;
            case CmSequence s:
                AppendList('S', s.Items, sb);
                break;
            case CmChoice c:
                AppendList('C', c.Items, sb);
                break;
            case CmAll a:
                AppendList('A', a.Items, sb);
                break;
            case CmRepeat r:
                sb.Append('R').Append(r.Min).Append(',').Append(r.Max).Append('(');
                AppendKey(r.Inner, sb);
                sb.Append(')');
                break;
        }
    }

    private static void AppendList(char tag, ContentModelNode[] items, StringBuilder sb)
    {
        sb.Append(tag).Append('(');
        foreach (ContentModelNode item in items)
        {
            AppendKey(item, sb);
            sb.Append(' ');
        }

        sb.Append(')');
    }
}
