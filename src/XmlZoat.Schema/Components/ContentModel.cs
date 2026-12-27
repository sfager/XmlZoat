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

/// <summary>A particle that consumes one element: an element declaration or a wildcard. <see cref="Id"/> tells particles apart.</summary>
internal abstract class CmParticle : ContentModelNode
{
    protected CmParticle(int id)
    {
        Id = id;
    }

    public int Id { get; }
}

/// <summary>An <c>xs:any</c> particle.</summary>
internal sealed class CmWildcard : CmParticle
{
    public CmWildcard(Wildcard wildcard, int id)
        : base(id)
    {
        Wildcard = wildcard;
    }

    public Wildcard Wildcard { get; }
}

/// <summary>One element particle.</summary>
internal sealed class CmElement : CmParticle
{
    public CmElement(ElementDeclaration declaration, int id)
        : base(id)
    {
        Declaration = declaration;
    }

    public ElementDeclaration Declaration { get; }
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
        if (particle is null)
        {
            return CmEmpty.Instance;
        }

        // A wildcard that disallows its siblings needs the element declarations of the whole content model (§3.10.4.1 clause 3).
        List<ElementDeclaration>? siblings = null;
        if (HasSiblingWildcard(particle))
        {
            siblings = new List<ElementDeclaration>();
            CollectElements(particle, siblings);
        }

        int id = 0;
        return Build(particle, ref id, siblings);
    }

    /// <summary>
    /// The wildcard of the type's open content, for matching. Its <c>##definedSibling</c> covers the element declarations of the
    /// type's own content model, as the open content is part of that content (XSD 1.1 Part 1 §3.10.4.1 clause 3).
    /// </summary>
    public static Wildcard EffectiveOpenWildcard(ComplexTypeDefinition type)
    {
        Wildcard wildcard = type.Open!.Wildcard;
        if (!wildcard.DisallowSibling)
        {
            return wildcard;
        }

        if (type.EffectiveOpen is null)
        {
            var siblings = new List<ElementDeclaration>();
            if (type.Particle is not null)
            {
                CollectElements(type.Particle, siblings);
            }

            type.EffectiveOpen = wildcard.WithSiblings(siblings);
        }

        return type.EffectiveOpen;
    }

    private static bool HasSiblingWildcard(Particle particle)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (particle.Term is Wildcard wildcard)
        {
            return wildcard.DisallowSibling;
        }

        if (particle.Term is ModelGroup group)
        {
            foreach (Particle child in group.Particles)
            {
                if (HasSiblingWildcard(child))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void CollectElements(Particle particle, List<ElementDeclaration> into)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (particle.Max == 0)
        {
            return;
        }

        if (particle.Term is ElementDeclaration element)
        {
            into.Add(element);
        }
        else if (particle.Term is ModelGroup group)
        {
            foreach (Particle child in group.Particles)
            {
                CollectElements(child, into);
            }
        }
    }

    private static ContentModelNode Build(Particle particle, ref int id, List<ElementDeclaration>? siblings)
    {
        ContentModelNode term;
        if (particle.Term is ElementDeclaration element)
        {
            term = new CmElement(element, id++);
        }
        else if (particle.Term is Wildcard wildcard)
        {
            term = new CmWildcard(siblings is not null && wildcard.DisallowSibling ? wildcard.WithSiblings(siblings) : wildcard, id++);
        }
        else
        {
            var group = (ModelGroup)particle.Term;
            var items = new List<ContentModelNode>(group.Particles.Count);
            foreach (Particle child in group.Particles)
            {
                if (group.Compositor == Compositor.Choice && child.Max == 0)
                {
                    // A zero-occurrence particle is removed (XSD 1.1 Part 1 §3.8.2), so it is no empty alternative of a choice.
                    continue;
                }

                items.Add(Build(child, ref id, siblings));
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

    /// <summary>The largest finite <c>maxOccurs</c> in the model, or 0 if every repeat is unbounded or none repeats.</summary>
    public static int LargestFiniteMax(ContentModelNode node)
    {
        switch (node)
        {
            case CmSequence sequence:
                return MaxOf(sequence.Items);
            case CmChoice choice:
                return MaxOf(choice.Items);
            case CmAll all:
                return MaxOf(all.Items);
            case CmRepeat repeat:
                return Math.Max(repeat.Max == Particle.Unbounded ? 0 : repeat.Max, LargestFiniteMax(repeat.Inner));
            default:
                return 0;
        }

        static int MaxOf(ContentModelNode[] items)
        {
            int largest = 0;
            foreach (ContentModelNode item in items)
            {
                largest = Math.Max(largest, LargestFiniteMax(item));
            }

            return largest;
        }
    }

    /// <summary>
    /// The model with every finite <c>maxOccurs</c> above <paramref name="limit"/> made unbounded. Words of at most <paramref name="limit"/> elements
    /// are accepted by both, so an element with no more children than that is judged the same, and the counters of a huge bound no longer
    /// multiply the states that follow an ambiguous model.
    /// </summary>
    public static ContentModelNode CapBounds(ContentModelNode node, int limit)
    {
        switch (node)
        {
            case CmSequence sequence:
                return new CmSequence(CapAll(sequence.Items, limit));
            case CmChoice choice:
                return new CmChoice(CapAll(choice.Items, limit));
            case CmAll all:
                return new CmAll(CapAll(all.Items, limit));
            case CmRepeat repeat:
                return new CmRepeat(CapBounds(repeat.Inner, limit), repeat.Min, repeat.Max != Particle.Unbounded && repeat.Max > limit ? Particle.Unbounded : repeat.Max);
            default:
                return node;
        }

        static ContentModelNode[] CapAll(ContentModelNode[] items, int limit)
        {
            var capped = new ContentModelNode[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                capped[i] = CapBounds(items[i], limit);
            }

            return capped;
        }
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

    /// <summary>
    /// The particle that consumes an element named <paramref name="local"/> in <paramref name="ns"/> next, or null. An
    /// element declaration is preferred to a wildcard that also matches (XSD 1.1 Part 1 §3.4.4).
    /// </summary>
    public static CmParticle? FindFirst(ContentModelNode node, string ns, string local)
    {
        CmWildcard? wildcard = null;
        CmElement? element = FindElement(node, ns, local, ref wildcard);
        return element ?? (CmParticle?)wildcard;
    }

    private static CmElement? FindElement(ContentModelNode node, string ns, string local, ref CmWildcard? wildcard)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmElement element:
                return element.Declaration.Matches(ns, local) ? element : null;
            case CmWildcard w:
                if (wildcard is null && w.Wildcard.Allows(ns, local))
                {
                    wildcard = w;
                }

                return null;
            case CmSequence sequence:
                foreach (ContentModelNode item in sequence.Items)
                {
                    CmElement? found = FindElement(item, ns, local, ref wildcard);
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
                    CmElement? found = FindElement(item, ns, local, ref wildcard);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            case CmAll all:
                foreach (ContentModelNode item in all.Items)
                {
                    CmElement? found = FindElement(item, ns, local, ref wildcard);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            case CmRepeat repeat:
                return repeat.Max == 0 ? null : FindElement(repeat.Inner, ns, local, ref wildcard);
            default:
                return null;
        }
    }

    /// <summary>Every element particle that can come next, for the ambiguity check.</summary>
    private static void CollectFirst(ContentModelNode node, List<CmParticle> into)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmParticle element:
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
    public static ContentModelNode Step(ContentModelNode node, CmParticle? element, string? ns = null, string? local = null)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmParticle e:
                return (element is not null ? ReferenceEquals(e, element) : Accepts(e, ns!, local!)) ? CmEmpty.Instance : CmNull.Instance;
            case CmSequence sequence:
                var alternatives = new List<ContentModelNode>();
                for (int i = 0; i < sequence.Items.Length; i++)
                {
                    ContentModelNode d = Step(sequence.Items[i], element, ns, local);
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
                    branches.Add(Step(item, element, ns, local));
                }

                return MakeChoice(branches);
            case CmAll all:
                var permutations = new List<ContentModelNode>();
                for (int i = 0; i < all.Items.Length; i++)
                {
                    ContentModelNode d = Step(all.Items[i], element, ns, local);
                    if (d is not CmNull)
                    {
                        var items = (ContentModelNode[])all.Items.Clone();
                        items[i] = d;
                        permutations.Add(new CmAll(items));
                    }
                }

                return MakeChoice(permutations);
            case CmRepeat repeat:
                ContentModelNode first = Step(repeat.Inner, element, ns, local);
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

    /// <summary>Whether a particle consumes an element named <paramref name="local"/> in <paramref name="ns"/>.</summary>
    private static bool Accepts(CmParticle particle, string ns, string local) => particle switch
    {
        CmElement e => e.Declaration.Matches(ns, local),
        CmWildcard w => w.Wildcard.Allows(ns, local),
        _ => false,
    };

    /// <summary>
    /// The model that remains after an element named <paramref name="local"/> in <paramref name="ns"/>, following every
    /// particle that accepts it (XSD 1.1 allows an ambiguous model); <see cref="CmNull"/> if none does.
    /// </summary>
    public static ContentModelNode StepByName(ContentModelNode node, string ns, string local) => Step(node, null, ns, local);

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
    /// accepted unchecked. With <paramref name="elementMayOverlapWildcard"/> (XSD 1.1) an element and a wildcard may compete, but two wildcards may not.
    /// </summary>
    public static string? FindAmbiguity(ContentModelNode root, bool elementMayOverlapWildcard = false)
    {
        string? clash = FindAmbiguity(root, elementMayOverlapWildcard, out bool truncated);

        // Large counters give so many states that the exploration stops before it reaches the clash. Counters above two are then
        // treated as two, which keeps whether an element may repeat, or may stop, without a state for every count (suite particlesZ033_c).
        return clash is null && truncated ? FindAmbiguity(SaturateBounds(root), elementMayOverlapWildcard, out _) : clash;
    }

    /// <summary>The model with every minimum above two made two and every range wider than two made two wide; unbounded stays unbounded.</summary>
    internal static ContentModelNode SaturateBounds(ContentModelNode node)
    {
        switch (node)
        {
            case CmSequence sequence:
                return new CmSequence(SaturateAll(sequence.Items));
            case CmChoice choice:
                return new CmChoice(SaturateAll(choice.Items));
            case CmAll all:
                return new CmAll(SaturateAll(all.Items));
            case CmRepeat repeat:
                int min = System.Math.Min(repeat.Min, 2);
                int max = repeat.Max == Particle.Unbounded ? Particle.Unbounded : min + System.Math.Min(repeat.Max - repeat.Min, 2);
                return new CmRepeat(SaturateBounds(repeat.Inner), min, max);
            default:
                return node;
        }

        static ContentModelNode[] SaturateAll(ContentModelNode[] items)
        {
            var saturated = new ContentModelNode[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                saturated[i] = SaturateBounds(items[i]);
            }

            return saturated;
        }
    }

    private static string? FindAmbiguity(ContentModelNode root, bool elementMayOverlapWildcard, out bool truncated)
    {
        const int Limit = 300;
        truncated = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<ContentModelNode>();
        var first = new List<CmParticle>();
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
                    string? clash = first[i].Id == first[j].Id || (elementMayOverlapWildcard && (first[i] is CmWildcard ^ first[j] is CmWildcard)) ? null : Conflict(first[i], first[j]);
                    if (clash is not null)
                    {
                        return clash;
                    }
                }
            }

            foreach (CmParticle element in first.ToArray())
            {
                ContentModelNode next = Step(state, element);

                if (next is not CmNull && seen.Count < Limit && seen.Add(KeyOf(next)) && !(next is CmChoice { Items.Length: > 8 }))
                {
                    queue.Enqueue(next);
                }
                else if (next is not CmNull && seen.Count >= Limit)
                {
                    truncated = true;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The name that a particle of <paramref name="first"/> and a particle of <paramref name="second"/> can both accept, or null. It tells whether
    /// two <c>xs:all</c> groups an extension joins (XSD 1.1 Part 1 §3.4.2.3.3 clause 4.2.3.2) have disjoint names, elements, substitution groups and wildcards alike.
    /// </summary>
    public static string? FindOverlap(ContentModelNode first, ContentModelNode second, bool wildcardsOnly = false)
    {
        var a = new List<CmParticle>();
        var b = new List<CmParticle>();
        CollectFirst(first, a);
        CollectFirst(second, b);
        foreach (CmParticle x in a)
        {
            foreach (CmParticle y in b)
            {
                string? clash = wildcardsOnly && !(x is CmWildcard && y is CmWildcard) ? null : Conflict(x, y);
                if (clash is not null)
                {
                    return clash;
                }
            }
        }

        return null;
    }

    /// <summary>The name two different particles both accept, or null (XSD 1.1 Part 1 §3.8.6 "Unique Particle Attribution").</summary>
    private static string? Conflict(CmParticle a, CmParticle b)
    {
        if (a is CmElement ea && b is CmElement eb)
        {
            foreach (ElementDeclaration x in Names(ea.Declaration))
            {
                if (eb.Declaration.Matches(x.TargetNamespace, x.Name))
                {
                    return x.Name;
                }
            }

            return null;
        }

        if (a is CmWildcard wa && b is CmWildcard wb)
        {
            return wa.Wildcard.Overlaps(wb.Wildcard) ? "(wildcard)" : null;
        }

        CmElement element = a as CmElement ?? (CmElement)b;
        CmWildcard wildcard = a as CmWildcard ?? (CmWildcard)b;
        foreach (ElementDeclaration x in Names(element.Declaration))
        {
            if (wildcard.Wildcard.Allows(x.TargetNamespace, x.Name))
            {
                return x.Name;
            }
        }

        return null;
    }

    /// <summary>The declaration and its substitution group members.</summary>
    private static IEnumerable<ElementDeclaration> Names(ElementDeclaration declaration)
    {
        yield return declaration;
        foreach (ElementDeclaration member in declaration.Members)
        {
            yield return member;
        }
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
            case CmParticle e:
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

    /// <summary>The outcome of <see cref="CheckRestriction"/>.</summary>
    public enum RestrictionResult
    {
        Restriction,
        NotRestriction,
        TooComplex,
    }

    /// <summary>
    /// Whether every sequence of elements <paramref name="derived"/> accepts is also accepted by <paramref name="baseModel"/>
    /// (XSD 1.1 Part 1 §3.4.6 "Content Type Restricts"). The models are explored together, one element name at a time; a
    /// wildcard stands for the names the other model mentions in its namespaces and one name nothing declares.
    /// <paramref name="pair"/> sees the particle each model uses for a name and may return a reason the pair is not a restriction.
    /// </summary>
    public static RestrictionResult CheckRestriction(ContentModelNode derived, ContentModelNode baseModel, Func<CmParticle, CmParticle, string?> pair, out string? reason, CmWildcard? derivedInterleave = null, CmWildcard? baseInterleave = null)
    {
        RestrictionResult result = CheckRestrictionExact(derived, baseModel, pair, out reason, derivedInterleave, baseInterleave);
        if (result != RestrictionResult.TooComplex)
        {
            return result;
        }

        // Each count of a large occurrence range is a state of its own, so models such as maxOccurs="9999999" cannot be explored.
        // The large bounds are replaced by small ones that keep their order (see CompressBounds), and the models compared again.
        if (CompressBounds(derived, baseModel, ExactBound, out ContentModelNode? smallDerived, out ContentModelNode? smallBase))
        {
            result = CheckRestrictionExact(smallDerived!, smallBase!, pair, out reason, derivedInterleave, baseInterleave);
            if (result != RestrictionResult.TooComplex)
            {
                return result;
            }
        }

        // Two more tries, each looking at more states than the first. The second one is exact; the third compresses more bounds,
        // so it is an approximation like the first compression, and it comes last.
        result = CheckRestrictionExact(derived, baseModel, pair, out reason, derivedInterleave, baseInterleave, WideLimit, WideKeyBudget);
        if (result != RestrictionResult.TooComplex)
        {
            return result;
        }

        return CompressBounds(derived, baseModel, WideExactBound, out smallDerived, out smallBase)
            ? CheckRestrictionExact(smallDerived!, smallBase!, pair, out reason, derivedInterleave, baseInterleave, WideLimit, WideKeyBudget)
            : RestrictionResult.TooComplex;
    }

    /// <summary>The largest occurrence bound <see cref="CompressBounds"/> leaves as it is.</summary>
    private const int ExactBound = 16;

    /// <summary>The exact bound of the last, coarser compression.</summary>
    private const int WideExactBound = 8;

    /// <summary>The number of states, and the total length of their keys, the later tries explore.</summary>
    private const int WideLimit = 5000;

    private const int WideKeyBudget = 5000000;

    /// <summary>
    /// Replaces each finite occurrence bound above <see cref="ExactBound"/>, in both models, by one of <c>ExactBound + 1</c>,
    /// <c>ExactBound + 2</c>, ... in the order of the originals, so equal bounds stay equal and smaller ones stay smaller.
    /// This is an approximation: it is exact while a count is decided by one bound at a time, but not where the bounds of
    /// adjacent or nested repeats add up (<c>a{1000}a{1000}</c> against <c>a{1500,2500}</c>), so it declines when a repeat
    /// with a large bound contains another one.
    /// </summary>
    private static bool CompressBounds(ContentModelNode derived, ContentModelNode baseModel, int exactBound, out ContentModelNode? smallDerived, out ContentModelNode? smallBase)
    {
        var bounds = new SortedSet<int>();
        smallDerived = null;
        smallBase = null;
        if (!CollectLargeBounds(derived, false, bounds, exactBound) || !CollectLargeBounds(baseModel, false, bounds, exactBound) || bounds.Count == 0)
        {
            return false;
        }

        var map = new Dictionary<int, int>();
        int next = exactBound + 1;
        foreach (int bound in bounds)
        {
            map[bound] = next++;
        }

        smallDerived = Compress(derived, map);
        smallBase = Compress(baseModel, map);
        return true;
    }

    /// <summary>Collects the large finite bounds; false when a repeat with a large bound contains another.</summary>
    private static bool CollectLargeBounds(ContentModelNode node, bool insideLarge, SortedSet<int> into, int exactBound)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case CmSequence sequence:
                return AllCollect(sequence.Items, insideLarge, into, exactBound);
            case CmChoice choice:
                return AllCollect(choice.Items, insideLarge, into, exactBound);
            case CmAll all:
                return AllCollect(all.Items, insideLarge, into, exactBound);
            case CmRepeat repeat:
                bool large = IsLarge(repeat.Min, exactBound) || IsLarge(repeat.Max, exactBound);
                if (large)
                {
                    if (insideLarge)
                    {
                        return false;
                    }

                    if (IsLarge(repeat.Min, exactBound))
                    {
                        into.Add(repeat.Min);
                    }

                    if (IsLarge(repeat.Max, exactBound))
                    {
                        into.Add(repeat.Max);
                    }
                }

                return CollectLargeBounds(repeat.Inner, insideLarge || large, into, exactBound);
            default:
                return true;
        }
    }

    private static bool AllCollect(ContentModelNode[] items, bool insideLarge, SortedSet<int> into, int exactBound)
    {
        foreach (ContentModelNode item in items)
        {
            if (!CollectLargeBounds(item, insideLarge, into, exactBound))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLarge(int bound, int exactBound) => bound != Particle.Unbounded && bound > exactBound;

    private static ContentModelNode Compress(ContentModelNode node, Dictionary<int, int> map)
    {
        switch (node)
        {
            case CmSequence sequence:
                return new CmSequence(CompressAll(sequence.Items, map));
            case CmChoice choice:
                return new CmChoice(CompressAll(choice.Items, map));
            case CmAll all:
                return new CmAll(CompressAll(all.Items, map));
            case CmRepeat repeat:
                return new CmRepeat(
                    Compress(repeat.Inner, map),
                    map.TryGetValue(repeat.Min, out int min) ? min : repeat.Min,
                    repeat.Max != Particle.Unbounded && map.TryGetValue(repeat.Max, out int max) ? max : repeat.Max);
            default:
                return node;
        }
    }

    private static ContentModelNode[] CompressAll(ContentModelNode[] items, Dictionary<int, int> map)
    {
        var result = new ContentModelNode[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            result[i] = Compress(items[i], map);
        }

        return result;
    }

    private static RestrictionResult CheckRestrictionExact(ContentModelNode derived, ContentModelNode baseModel, Func<CmParticle, CmParticle, string?> pair, out string? reason, CmWildcard? derivedInterleave, CmWildcard? baseInterleave, int limit = 400, int keyBudget = 200000)
    {
        int keyChars = 0;
        reason = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<KeyValuePair<ContentModelNode, ContentModelNode>>();
        queue.Enqueue(new KeyValuePair<ContentModelNode, ContentModelNode>(derived, baseModel));
        seen.Add(KeyOf(derived) + "|" + KeyOf(baseModel));
        var firstDerived = new List<CmParticle>();
        var firstBase = new List<CmParticle>();
        var symbols = new List<KeyValuePair<string, string>>();
        while (queue.Count > 0)
        {
            KeyValuePair<ContentModelNode, ContentModelNode> state = queue.Dequeue();
            if (IsNullable(state.Key) && !IsNullable(state.Value))
            {
                reason = "the derived model allows content that the base model requires";
                return RestrictionResult.NotRestriction;
            }

            firstDerived.Clear();
            firstBase.Clear();
            CollectFirst(state.Key, firstDerived);
            CollectFirst(state.Value, firstBase);
            if (derivedInterleave is not null)
            {
                firstDerived.Add(derivedInterleave);
            }

            if (baseInterleave is not null)
            {
                firstBase.Add(baseInterleave);
            }

            foreach (CmParticle particle in firstDerived)
            {
                symbols.Clear();
                if (particle is CmElement element)
                {
                    foreach (ElementDeclaration named in Names(element.Declaration))
                    {
                        symbols.Add(new KeyValuePair<string, string>(named.TargetNamespace, named.Name));
                    }
                }
                else
                {
                    AddRepresentatives(((CmWildcard)particle).Wildcard, firstBase, symbols);
                }

                foreach (KeyValuePair<string, string> symbol in symbols)
                {
                    ContentModelNode nextDerived = StepWithInterleave(state.Key, derivedInterleave, symbol.Key, symbol.Value);
                    if (nextDerived is CmNull)
                    {
                        continue;
                    }

                    ContentModelNode nextBase = StepWithInterleave(state.Value, baseInterleave, symbol.Key, symbol.Value, elementFirst: true);
                    if (nextBase is CmNull)
                    {
                        reason = "the base model does not allow " + (symbol.Value == WildcardName ? "every name the derived wildcard allows" : "'" + symbol.Value + "'");
                        return RestrictionResult.NotRestriction;
                    }

                    CmParticle? d = FindFirst(state.Key, symbol.Key, symbol.Value) ?? (Accepts(derivedInterleave, symbol.Key, symbol.Value) ? derivedInterleave : null);
                    CmParticle? b = FindFirst(state.Value, symbol.Key, symbol.Value) ?? (Accepts(baseInterleave, symbol.Key, symbol.Value) ? baseInterleave : null);
                    if (d is CmWildcard && Accepts(baseInterleave, symbol.Key, symbol.Value))
                    {
                        // The base may take this element as open content too, which is the way a wildcard of the derived type can stand for it.
                        b = baseInterleave;
                    }

                    if (d is not null && b is not null)
                    {
                        reason = pair(d, b);
                        if (reason is not null)
                        {
                            return RestrictionResult.NotRestriction;
                        }
                    }

                    string key = KeyOf(nextDerived) + "|" + KeyOf(nextBase);
                    keyChars += key.Length;
                    if (keyChars > keyBudget)
                    {
                        return RestrictionResult.TooComplex;
                    }

                    if (seen.Add(key))
                    {
                        if (seen.Count > limit)
                        {
                            return RestrictionResult.TooComplex;
                        }

                        queue.Enqueue(new KeyValuePair<ContentModelNode, ContentModelNode>(nextDerived, nextBase));
                    }
                }
            }
        }

        return RestrictionResult.Restriction;
    }

    /// <summary>Whether <paramref name="winner"/> is the only element particle among the first particles of <paramref name="node"/> that accepts the name.</summary>
    private static bool OnlyElementAccepting(ContentModelNode node, CmElement winner, string ns, string local)
    {
        var first = new List<CmParticle>();
        CollectFirst(node, first);
        foreach (CmParticle particle in first)
        {
            if (particle is CmElement element && !ReferenceEquals(element, winner) && element.Declaration.Matches(ns, local))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Accepts(CmWildcard? wildcard, string ns, string local) => wildcard is not null && wildcard.Wildcard.Allows(ns, local);

    /// <summary>The model after one element, where <paramref name="interleaved"/> may also take it at any point without moving the model on (interleaved open content, XSD 1.1 Part 1 §3.4.4.3 clause 3).</summary>
    private static ContentModelNode StepWithInterleave(ContentModelNode node, CmWildcard? interleaved, string ns, string local, bool elementFirst = false)
    {
        // An element declaration takes a name before a wildcard does, when one particle of each could (so the base of a restriction is followed
        // down the one path a validator takes); where several elements accept it, every one is followed. This is inferred from saxon wild047,
        // wild049 and wild050 and from the tighter matching rule for wildcards (wild069), not read from XSD 1.1 Part 1.
        ContentModelNode next = elementFirst && interleaved is null && FindFirst(node, ns, local) is CmElement winner && OnlyElementAccepting(node, winner, ns, local)
            ? Step(node, winner)
            : StepByName(node, ns, local);
        return Accepts(interleaved, ns, local) ? MakeChoice(new List<ContentModelNode> { next, node }) : next;
    }

    /// <summary>The model followed by any number of elements the open content wildcard allows (suffix open content, XSD 1.1 Part 1 §3.4.4.3 clause 2).</summary>
    public static ContentModelNode WithSuffixOpenContent(ContentModelNode model, Wildcard wildcard, int id) =>
        MakeSequence(new[] { model, MakeRepeat(new CmWildcard(wildcard, id), 0, Particle.Unbounded) });

    private const string WildcardName = "\u0001any";

    private static void AddRepresentatives(Wildcard wildcard, List<CmParticle> baseFirst, List<KeyValuePair<string, string>> into)
    {
        var namespaces = new HashSet<string>(StringComparer.Ordinal) { string.Empty, "urn:xmlzoat:other" };
        namespaces.UnionWith(wildcard.Namespaces);

        // Names the wildcards disallow are tested one by one, as the other names of their namespace are alike.
        var named = new HashSet<string>(wildcard.DisallowedNames, StringComparer.Ordinal);
        foreach (CmParticle particle in baseFirst)
        {
            if (particle is CmElement element)
            {
                namespaces.Add(element.Declaration.TargetNamespace);
            }
            else
            {
                Wildcard other = ((CmWildcard)particle).Wildcard;
                namespaces.UnionWith(other.Namespaces);
                named.UnionWith(other.DisallowedNames);
            }
        }

        foreach (string key in named)
        {
            int end = key.IndexOf((char)125);
            namespaces.Add(key.Substring(1, end - 1));
        }

        foreach (string ns in namespaces)
        {
            if (!wildcard.Allows(ns))
            {
                continue;
            }

            into.Add(new KeyValuePair<string, string>(ns, WildcardName));
            foreach (string key in named)
            {
                int end = key.IndexOf((char)125);
                if (key.Substring(1, end - 1) == ns && wildcard.Allows(ns, key.Substring(end + 1)))
                {
                    into.Add(new KeyValuePair<string, string>(ns, key.Substring(end + 1)));
                }
            }

            foreach (CmParticle particle in baseFirst)
            {
                if (particle is CmElement element && element.Declaration.TargetNamespace == ns)
                {
                    into.Add(new KeyValuePair<string, string>(ns, element.Declaration.Name));
                }
            }
        }
    }
}
