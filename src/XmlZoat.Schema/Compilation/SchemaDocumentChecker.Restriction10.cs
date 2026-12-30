using System.Collections.Generic;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

internal sealed partial class SchemaDocumentChecker
{
    /// <summary>
    /// Whether <paramref name="restriction"/> is a valid restriction of <paramref name="baseParticle"/> by the structural rules of XSD 1.0
    /// (Part 1 §3.9.6 "Schema Component Constraint: Particle Valid (Restriction)"). Null where it meets something it does not model:
    /// an element the checker does not support, or content too large to compare.
    /// </summary>
    private bool? ParticleRestricts10(Particle restriction, Particle baseParticle)
    {
        var check = new Restriction10(this);
        Particle? r = check.WithoutPointless(restriction);
        Particle? b = check.WithoutPointless(baseParticle);
        bool valid = r is null ? b is null || Restriction10.Emptiable(b) : b is not null && check.Valid(r, b);
        return check.Unknown ? null : valid;
    }

    private sealed class Restriction10
    {
        private const int StepLimit = 100_000;
        private readonly SchemaDocumentChecker _owner;
        private int _steps;

        // The choices that stand for a substitution group head (clause 2.1).
        private readonly HashSet<Term> _substitutions = new();

        public Restriction10(SchemaDocumentChecker owner) => _owner = owner;

        public bool Unknown { get; private set; }

        /// <summary>
        /// The particle with the pointless groups of clause 2.2 removed and without what has <c>maxOccurs="0"</c>, which is no particle at all
        /// (§3.9.2). Null when nothing is left. An <c>all</c> with one member is only removed when the <c>all</c> occurs exactly once, so that
        /// an optional one does not become required. A substitution group head first becomes the choice of its group (clause 2.1).
        /// </summary>
        public Particle? WithoutPointless(Particle p)
        {
            if (p.Max == 0)
            {
                return null;
            }

            if (p.Term is ElementDeclaration { Members.Count: > 0 } head)
            {
                var substitutions = new ModelGroup(Compositor.Choice);
                substitutions.Particles.Add(new Particle(1, 1, head));
                foreach (ElementDeclaration member in head.Members)
                {
                    substitutions.Particles.Add(new Particle(1, 1, member));
                }

                _substitutions.Add(substitutions);
                return new Particle(p.Min, p.Max, substitutions);
            }

            if (p.Term is not ModelGroup group)
            {
                return p;
            }

            var copy = new ModelGroup(group.Compositor);
            foreach (Particle child in group.Particles)
            {
                if (WithoutPointless(child) is not { } kept)
                {
                    continue;
                }

                if (group.Compositor != Compositor.All && kept.Min == 1 && kept.Max == 1 && kept.Term is ModelGroup inner && inner.Compositor == group.Compositor)
                {
                    copy.Particles.AddRange(inner.Particles);
                }
                else
                {
                    copy.Particles.Add(kept);
                }
            }

            if (copy.Particles.Count == 0 && (group.Compositor != Compositor.Choice || p.Min == 0))
            {
                return null;
            }

            return copy.Particles.Count == 1 && p.Min == 1 && p.Max == 1 ? copy.Particles[0] : new Particle(p.Min, p.Max, copy);
        }

        public bool Valid(Particle r, Particle b)
        {
            if (++_steps > StepLimit || r.Term is ElementDeclaration { IsSupported: false } || b.Term is ElementDeclaration { IsSupported: false })
            {
                Unknown = true;
                return true;
            }

            if (r.Min == b.Min && r.Max == b.Max && ReferenceEquals(r.Term, b.Term))
            {
                return true;
            }

            switch (r.Term)
            {
                case ElementDeclaration element:
                    switch (b.Term)
                    {
                        case ElementDeclaration head:
                            // NameAndTypeOK
                            return element.Name == head.Name && element.TargetNamespace == head.TargetNamespace && RangeWithin(r, b)
                                && (ReferenceEquals(element, head) || _owner.PairRestricts(new CmElement(element, 0), new CmElement(head, 1)) is null);
                        case Wildcard wildcard:
                            // NSCompat
                            return wildcard.Allows(element.TargetNamespace, element.Name) && RangeWithin(r, b);
                        case ModelGroup baseGroup when _substitutions.Contains(baseGroup):
                            // Read literally, RecurseAsIfGroup rejects an optional member restricting an optional head, because each
                            // declaration of the choice occurs exactly once. The member is compared with the head's occurrences instead.
                            foreach (Particle candidate in baseGroup.Particles)
                            {
                                if (Valid(r, new Particle(b.Min, b.Max, candidate.Term)))
                                {
                                    return true;
                                }
                            }

                            return false;
                        case ModelGroup baseGroup:
                            // RecurseAsIfGroup
                            var wrapper = new ModelGroup(baseGroup.Compositor);
                            wrapper.Particles.Add(r);
                            return Groups(new Particle(1, 1, wrapper), wrapper, b, baseGroup);
                        default:
                            return Unmodelled();
                    }

                case Wildcard derivedWildcard:
                    // NSSubset
                    return b.Term is Wildcard baseWildcard && RangeWithin(r, b) && derivedWildcard.IsSubsetOf(baseWildcard)
                        && _owner.PairRestricts(new CmWildcard(derivedWildcard, 0), new CmWildcard(baseWildcard, 1)) is null;

                case ModelGroup group:
                    if (b.Term is Wildcard over)
                    {
                        return NamespacesAndCardinality(r, group, b, over);
                    }

                    return b.Term is ModelGroup other && Groups(r, group, b, other);

                default:
                    return Unmodelled();
            }
        }

        private bool Unmodelled()
        {
            Unknown = true;
            return true;
        }

        /// <summary>The table of clause 2 for two groups.</summary>
        private bool Groups(Particle r, ModelGroup group, Particle b, ModelGroup other)
        {
            // A substitution group has no order, so what restricts it need not keep one.
            if (group.Compositor == Compositor.Choice && _substitutions.Contains(other))
            {
                return RangeWithin(r, b) && group.Particles.TrueForAll(child => other.Particles.Exists(candidate => Valid(child, candidate)));
            }

            if (group.Compositor == other.Compositor)
            {
                // Recurse, and RecurseLax for two choices, which lets the base keep particles that are not emptiable.
                return RangeWithin(r, b) && InOrder(group.Particles, other.Particles, group.Compositor == Compositor.Choice);
            }

            if (group.Compositor == Compositor.Sequence && other.Compositor == Compositor.All)
            {
                // RecurseUnordered
                return RangeWithin(r, b) && group.Particles.Count <= other.Particles.Count && Unordered(group.Particles, other.Particles, 0, new bool[other.Particles.Count]);
            }

            if (group.Compositor == Compositor.Sequence && other.Compositor == Compositor.Choice)
            {
                return MapAndSum(r, group, b, other);
            }

            return false;
        }

        /// <summary>
        /// A complete order-preserving mapping (Recurse, RecurseLax). Taking the first base particle that fits is enough: a later one could only
        /// be reached by passing over this one, which leaves the same particles free.
        /// </summary>
        private bool InOrder(List<Particle> derived, List<Particle> baseParticles, bool lax)
        {
            int j = 0;
            foreach (Particle particle in derived)
            {
                while (j < baseParticles.Count && !Valid(particle, baseParticles[j]))
                {
                    if (!lax && !Emptiable(baseParticles[j]))
                    {
                        return false;
                    }

                    j++;
                }

                if (j == baseParticles.Count)
                {
                    return false;
                }

                j++;
            }

            for (; !lax && j < baseParticles.Count; j++)
            {
                if (!Emptiable(baseParticles[j]))
                {
                    return false;
                }
            }

            return true;
        }

        private bool Unordered(List<Particle> derived, List<Particle> baseParticles, int i, bool[] used)
        {
            if (++_steps > StepLimit)
            {
                return Unmodelled();
            }

            if (i == derived.Count)
            {
                for (int k = 0; k < used.Length; k++)
                {
                    if (!used[k] && !Emptiable(baseParticles[k]))
                    {
                        return false;
                    }
                }

                return true;
            }

            for (int k = 0; k < baseParticles.Count; k++)
            {
                if (!used[k] && Valid(derived[i], baseParticles[k]))
                {
                    used[k] = true;
                    bool rest = Unordered(derived, baseParticles, i + 1, used);
                    used[k] = false;
                    if (rest)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>A sequence restricting a choice (MapAndSum): each member maps to a member of the choice, and the sequence counts as that many choices.</summary>
        private bool MapAndSum(Particle r, ModelGroup group, Particle b, ModelGroup other)
        {
            foreach (Particle child in group.Particles)
            {
                bool mapped = false;
                for (int k = 0; k < other.Particles.Count && !mapped; k++)
                {
                    mapped = Valid(child, other.Particles[k]);
                }

                if (!mapped)
                {
                    return false;
                }
            }

            long min = (long)r.Min * group.Particles.Count;
            long max = r.Max == Particle.Unbounded ? long.MaxValue : (long)r.Max * group.Particles.Count;
            return min >= b.Min && (b.Max == Particle.Unbounded || max <= b.Max);
        }

        /// <summary>A group restricting a wildcard (NSRecurseCheckCardinality). Each member is checked for its names; the counts are the group's total.</summary>
        private bool NamespacesAndCardinality(Particle r, ModelGroup group, Particle b, Wildcard wildcard)
        {
            var anyCount = new Particle(0, Particle.Unbounded, wildcard);
            foreach (Particle child in group.Particles)
            {
                if (!Valid(child, anyCount))
                {
                    return false;
                }
            }

            EffectiveRange(r, out long min, out long max);
            return min >= b.Min && (b.Max == Particle.Unbounded || max <= b.Max);
        }

        /// <summary>Effective Total Range (§3.8.6); <see cref="long.MaxValue"/> is unbounded. Large counts saturate.</summary>
        private static void EffectiveRange(Particle p, out long min, out long max)
        {
            if (p.Term is not ModelGroup group)
            {
                min = p.Min;
                max = p.Max == Particle.Unbounded ? long.MaxValue : p.Max;
                return;
            }

            bool choice = group.Compositor == Compositor.Choice;
            min = 0;
            max = 0;
            bool first = true;
            foreach (Particle child in group.Particles)
            {
                EffectiveRange(child, out long childMin, out long childMax);
                if (choice)
                {
                    min = first || childMin < min ? childMin : min;
                    max = childMax > max ? childMax : max;
                }
                else
                {
                    min = Saturate(min, childMin, multiply: false);
                    max = Saturate(max, childMax, multiply: false);
                }

                first = false;
            }

            long times = p.Max == Particle.Unbounded ? long.MaxValue : p.Max;
            min = Saturate(p.Min, min, multiply: true);
            max = max == 0 ? 0 : Saturate(times, max, multiply: true);
        }

        private static long Saturate(long a, long b, bool multiply)
        {
            if (a == long.MaxValue || b == long.MaxValue)
            {
                return multiply && (a == 0 || b == 0) ? 0 : long.MaxValue;
            }

            if (multiply)
            {
                return a != 0 && b > long.MaxValue / a ? long.MaxValue : a * b;
            }

            return b > long.MaxValue - a ? long.MaxValue : a + b;
        }

        /// <summary>Particle Emptiable (§3.9.6): the minimum of the effective total range is zero.</summary>
        public static bool Emptiable(Particle p)
        {
            EffectiveRange(p, out long min, out _);
            return min == 0;
        }
    }
}
