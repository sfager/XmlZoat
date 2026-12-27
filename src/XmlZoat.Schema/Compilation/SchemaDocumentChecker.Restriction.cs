using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat.Schema.Compilation;

/// <summary>Complex type derivation by restriction (XSD 1.1 Part 1 §3.4.2.2 and §3.4.6 "Derivation Valid (Restriction, Complex)").</summary>
internal sealed partial class SchemaDocumentChecker
{
    private void CompleteComplexRestriction(ComplexTypeDefinition type, XElement content, XElement derivation, bool mixed, int index, List<XElement> children)
    {
        CheckAttributes(derivation, "id", "base");
        CheckId(derivation);
        string? baseText = (string?)derivation.Attribute("base");
        if (baseText is null)
        {
            Error(derivation, "s4s-att-must-appear", "xs:restriction needs a base.");
            return;
        }

        Resolution r = ResolveBase(type, derivation, baseText, out SimpleTypeDefinition? simpleBase, out ComplexTypeDefinition? complexBase, out bool circular);
        if (r == Resolution.Found && simpleBase is not null)
        {
            Error(derivation, "src-ct.1", "The base of a complex content restriction must be a complex type.");
            return;
        }

        if (r != Resolution.Complex || complexBase is null)
        {
            return;
        }

        if (circular)
        {
            Error(derivation, "ct-props-correct.3", "The type " + type.DisplayName + " is derived from itself.");
            return;
        }

        if ((complexBase.Final & DerivationSet.Restriction) != 0)
        {
            Error(derivation, "derivation-ok-restriction.1", "The base type " + complexBase.DisplayName + " is final for restriction.");
        }

        if (index + 1 < children.Count)
        {
            Error(children[index + 1], "s4s-elt-invalid-content", "Nothing may follow xs:restriction.");
        }

        var derivedChildren = derivation.Elements().ToList();
        int i = 0;
        if (derivedChildren.Count > 0 && derivedChildren[0].Name == XsNs + "annotation")
        {
            CheckAnnotation(derivedChildren[0]);
            i = 1;
        }

        XElement? openElement = null;
        if (Is11 && i < derivedChildren.Count && derivedChildren[i].Name == XsNs + "openContent")
        {
            openElement = derivedChildren[i];
            i++;
        }

        Particle? own = null;
        if (i < derivedChildren.Count && IsParticleElement(derivedChildren[i]))
        {
            own = ParseParticle(derivedChildren[i], ParticleContext.Top);
            i++;
        }
        else if (openElement is not null)
        {
            // The schema for schemas does not let xs:openContent stand without a content model in a restriction (saxon complex018, spec bug 16786).
            Error(openElement, "s4s-elt-invalid-content", "An xs:openContent in an xs:restriction must be followed by a content model.");
        }

        var ownUses = new List<AttributeUse>();
        var wild = new List<Wildcard>();
        for (; i < derivedChildren.Count; i++)
        {
            XElement child = derivedChildren[i];
            if (!CollectAttributeChild(child, ownUses, wild))
            {
                if (Is11 && child.Name == XsNs + "assert")
                {
                    ParseTypeAssertion(type, child);
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:restriction.");
                }
            }
        }

        AddDefaultAttributeGroup(derivation, ownUses, wild);
        type.Base = complexBase;
        type.DerivedBy = ComplexDerivation.Restriction;
        if (complexBase.Content == ContentKind.Simple)
        {
            Error(derivation, "derivation-ok-restriction.5.1", "A complex content restriction cannot restrict a type with simple content.");
            return;
        }

        Wildcard? wildcard = IntersectAll(wild);
        var uses = new List<AttributeUse>(ownUses);
        var ownNames = new HashSet<string>(ownUses.Select(u => CompiledSchema.Key(u.Declaration.TargetNamespace, u.Declaration.Name)), StringComparer.Ordinal);
        foreach (AttributeUse inherited in complexBase.Attributes)
        {
            if (!ownNames.Contains(CompiledSchema.Key(inherited.Declaration.TargetNamespace, inherited.Declaration.Name)))
            {
                uses.Add(inherited);
            }
        }

        SetContent(type, own, mixed);
        type.Open = EffectiveOpenContent(derivation, openElement, type);
        type.AttributeWildcard = wildcard;
        type.Attributes.AddRange(uses.Where(u => u.Kind != AttributeUseKind.Prohibited));
        FinishComplexType(type, content);
        if (complexBase.IsAnyType)
        {
            return;
        }

        CheckAttributeRestriction(derivation, ownUses, wildcard, complexBase);
        CheckOpenContentRestriction(derivation, type.Open, complexBase.Open, type.Particle is null || ContentModel.Build(type.Particle) is CmEmpty ? ContentKind.Empty : type.Content);

        Particle? derivedParticle = type.Particle;
        ContentKind derivedKind = type.Content;
        _deferred.Add(() => CheckContentRestriction(derivation, derivedKind, derivedParticle, complexBase, type));
    }

    private static string UseName(AttributeUse use) => CompiledSchema.Key(use.Declaration.TargetNamespace, use.Declaration.Name);

    /// <summary>XSD 1.1 Part 1 §3.4.6 clauses 2 and 3: every attribute use of the restriction matches one of the base's.</summary>
    private void CheckAttributeRestriction(XElement at, List<AttributeUse> ownUses, Wildcard? wildcard, ComplexTypeDefinition baseType) =>
        CheckAttributeRestriction(at, ownUses, wildcard, baseType.Attributes, baseType.AttributeWildcard, inherited: true, "derivation-ok-restriction");

    /// <summary>
    /// The attribute-use clauses of §3.4.6, against any base set of uses. A restriction of a complex type inherits the base uses it does not mention
    /// (<paramref name="inherited"/>); a redefined attribute group has no inheritance, so it must also repeat every required use (XSD 1.0 Part 1 §4.2.2 src-redefine.7.2).
    /// </summary>
    private void CheckAttributeRestriction(XElement at, List<AttributeUse> ownUses, Wildcard? wildcard, IReadOnlyList<AttributeUse> baseAttributes, Wildcard? baseWildcard, bool inherited, string code)
    {
        var baseUses = new Dictionary<string, AttributeUse>(StringComparer.Ordinal);
        foreach (AttributeUse use in baseAttributes)
        {
            baseUses[UseName(use)] = use;
        }

        var ownByName = new Dictionary<string, AttributeUse>(StringComparer.Ordinal);
        foreach (AttributeUse use in ownUses)
        {
            ownByName[UseName(use)] = use;
            if (use.Kind == AttributeUseKind.Prohibited)
            {
                continue;
            }

            if (baseUses.TryGetValue(UseName(use), out AttributeUse? original))
            {
                if (original.Kind == AttributeUseKind.Prohibited)
                {
                    Error(at, code + ".2.1.1", "The attribute '" + use.Declaration.Name + "' is prohibited in the base type.");
                }
                else if (original.Kind == AttributeUseKind.Required && use.Kind != AttributeUseKind.Required)
                {
                    Error(at, code + ".2.1.1", "The attribute '" + use.Declaration.Name + "' is required in the base type.");
                }

                if (use.Inheritable != original.Inheritable)
                {
                    Error(at, code + ".2.1.3", "The attribute '" + use.Declaration.Name + "' differs from the base type's in its inheritability.");
                }

                if (!use.Declaration.Type.IsValidlyDerivedFrom(original.Declaration.Type))
                {
                    Error(at, code + ".2.1.3", "The type of the attribute '" + use.Declaration.Name + "' is not derived from the base type's.");
                }

                if (original.Fixed is not null && (use.Fixed is null || !FixedEqual(use.Declaration.Type, use.Fixed, original.Fixed)))
                {
                    Error(at, code + ".2.1.3", "The attribute '" + use.Declaration.Name + "' is fixed in the base type.");
                }
            }
            else if (baseWildcard is null || !baseWildcard.Allows(use.Declaration.TargetNamespace, use.Declaration.Name))
            {
                Error(at, code + ".2.2", "The attribute '" + use.Declaration.Name + "' is not allowed by the base type.");
            }
        }

        foreach (AttributeUse original in baseAttributes)
        {
            if (original.Kind == AttributeUseKind.Required && (!ownByName.TryGetValue(UseName(original), out AttributeUse? use) || use.Kind != AttributeUseKind.Required))
            {
                // A base use that the restriction does not mention is inherited, so only a mention can lose the requirement.
                if (use is not null || !inherited)
                {
                    Error(at, code + ".3", "The required attribute '" + original.Declaration.Name + "' is not required in the restriction.");
                }
            }
        }

        if (wildcard is not null)
        {
            if (baseWildcard is null || !wildcard.IsSubsetOf(baseWildcard) || wildcard.ProcessContents > baseWildcard.ProcessContents)
            {
                Error(at, code + ".4", "The attribute wildcard of the restriction is not a subset of the base type's.");
            }
        }
    }

    /// <summary>XSD 1.1 Part 1 §3.4.6 clause 5: the content type of the restriction restricts the base's.</summary>
    private void CheckContentRestriction(XElement at, ContentKind derivedKind, Particle? derivedParticle, ComplexTypeDefinition baseType, ComplexTypeDefinition derivedType)
    {
        // Open content widens what a type accepts, so a type that has it on either side is compared by what it accepts, not by the shortcuts for empty content below.
        bool hasOpen = derivedType.Open is not null || baseType.Open is not null;
        if (baseType.Content == ContentKind.Empty && !hasOpen)
        {
            if (derivedKind != ContentKind.Empty)
            {
                Error(at, "derivation-ok-restriction.5.2", "The base type has empty content, so a restriction cannot add content.");
            }

            return;
        }

        ContentModelNode baseModel = ContentModel.Build(baseType.Particle);
        if (derivedKind == ContentKind.Empty && !hasOpen)
        {
            if (!ContentModel.IsNullable(baseModel))
            {
                Error(at, "derivation-ok-restriction.5.3", "The restriction has empty content, but the base type's content is not emptiable.");
            }

            return;
        }

        if (derivedKind == ContentKind.Mixed && baseType.Content != ContentKind.Mixed)
        {
            Error(at, "derivation-ok-restriction.5.4", "A mixed restriction needs a mixed base type.");
            return;
        }

        ContentModelNode derivedModel = ContentModel.Build(derivedParticle);
        CmWildcard? derivedInterleave = null;
        CmWildcard? baseInterleave = null;
        if (derivedType.Open is { } derivedOpen)
        {
            Wildcard open = ContentModel.EffectiveOpenWildcard(derivedType);
            if (derivedOpen.Mode == OpenContentMode.Suffix)
            {
                derivedModel = ContentModel.WithSuffixOpenContent(derivedModel, open, int.MaxValue - 1);
            }
            else
            {
                derivedInterleave = new CmWildcard(open, int.MaxValue - 1);
            }
        }

        if (baseType.Open is { } baseOpen)
        {
            Wildcard open = ContentModel.EffectiveOpenWildcard(baseType);
            if (baseOpen.Mode == OpenContentMode.Suffix)
            {
                baseModel = ContentModel.WithSuffixOpenContent(baseModel, open, int.MaxValue - 2);
            }
            else
            {
                baseInterleave = new CmWildcard(open, int.MaxValue - 2);
            }
        }

        ContentModel.RestrictionResult outcome = ContentModel.CheckRestriction(derivedModel, baseModel, PairRestricts, out string? reason, derivedInterleave, baseInterleave);
        switch (outcome)
        {
            case ContentModel.RestrictionResult.NotRestriction:
                Error(at, "rcase-Recurse", "The content model is not a valid restriction of the base type's: " + reason + ".");
                break;
            case ContentModel.RestrictionResult.TooComplex:
                // Two xs:all groups are compared by their particles, as the exploration above needs a state for every count of every element.
                string? allReason = null;
                bool? allOutcome = null;
                if (derivedParticle is not null && baseType.Particle is not null && derivedInterleave is null && baseInterleave is null)
                {
                    allOutcome = AllRestricts(derivedParticle, baseType.Particle, out allReason);
                }

                if (allOutcome is null)
                {
                    NotSupported("restriction of a content model too large to compare (Phase 7)");
                }
                else if (allOutcome == false)
                {
                    Error(at, "rcase-Recurse", "The xs:all group is not a valid restriction of the base type's: " + allReason + ".");
                }

                break;
            default:
                if (!Is11 && derivedParticle is not null && baseType.Particle is not null && !KeepsOrder(derivedParticle, baseType.Particle))
                {
                    Error(at, "rcase-Recurse", "XSD 1.0 maps the particles of a restriction in the base type's order; the content model is reordered.");
                }
                else if (!Is11 && derivedParticle is not null && baseType.Particle is not null && derivedInterleave is null && baseInterleave is null
                    && !KeepsOccurrenceRanges(derivedParticle, baseType.Particle))
                {
                    Error(at, "rcase-Recurse", "XSD 1.0 maps each particle of a restriction onto one of the base type's, and its occurrence range is not within the base particle's.");
                }

                break;
        }
    }

    private static int Strength(ProcessContents p) => (int)p;

    /// <summary>
    /// Whether an xs:all group restricts the base's xs:all group, particle by particle (XSD 1.1 Part 1 §3.9.6.2 Particle Valid (Restriction), the
    /// all-to-all case): each derived element maps to the base element that accepts its name, derived elements that map to one base element add up
    /// within its occurrence range, and a base element nothing maps to must be optional. Null when either group holds anything but element
    /// declarations without substitution group members, so the caller keeps its earlier verdict. Inferred from saxon all225 and all226.
    /// </summary>
    private bool? AllRestricts(Particle derived, Particle baseParticle, out string? reason)
    {
        reason = null;
        if (derived.Term is not ModelGroup { Compositor: Compositor.All } derivedGroup || baseParticle.Term is not ModelGroup { Compositor: Compositor.All } baseGroup)
        {
            return null;
        }

        foreach (Particle p in baseGroup.Particles)
        {
            if (p.Term is not ElementDeclaration { IsSupported: true })
            {
                return null;
            }
        }

        var sumMin = new long[baseGroup.Particles.Count];
        var sumMax = new long[baseGroup.Particles.Count];
        foreach (Particle d in derivedGroup.Particles)
        {
            if (d.Term is not ElementDeclaration { IsSupported: true, Members.Count: 0 } element)
            {
                return null;
            }

            int target = -1;
            for (int i = 0; i < baseGroup.Particles.Count && target < 0; i++)
            {
                if (((ElementDeclaration)baseGroup.Particles[i].Term).Matches(element.TargetNamespace ?? string.Empty, element.Name))
                {
                    target = i;
                }
            }

            if (target < 0)
            {
                reason = "the base group has no element for '" + element.Name + "'";
                return false;
            }

            string? why = PairRestricts(new CmElement(element, 0), new CmElement((ElementDeclaration)baseGroup.Particles[target].Term, 1));
            if (why is not null)
            {
                reason = why;
                return false;
            }

            sumMin[target] += d.Min;
            sumMax[target] = sumMax[target] == Particle.Unbounded || d.Max == Particle.Unbounded ? Particle.Unbounded : sumMax[target] + d.Max;
        }

        for (int i = 0; i < baseGroup.Particles.Count; i++)
        {
            Particle b = baseGroup.Particles[i];
            long min = derived.Min == 0 ? 0 : sumMin[i];
            if (min < b.Min)
            {
                reason = "'" + ((ElementDeclaration)b.Term).Name + "' occurs fewer times than the base group requires";
                return false;
            }

            if (b.Max != Particle.Unbounded && (sumMax[i] == Particle.Unbounded || sumMax[i] > b.Max))
            {
                reason = "'" + ((ElementDeclaration)b.Term).Name + "' may occur more often than the base group allows";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// XSD 1.0 maps the particles of a restricting group onto the base group's in order (Part 1 §3.9.6 "Particle Valid (Restriction)", Recurse and
    /// RecurseLax; XSD 1.1 replaced the mapping with language containment). Two groups of the same kind must list the shared particles in the same order;
    /// a particle with no counterpart is left to the language check. Inferred from msData particlesS002, particlesT002 and particlesT009.
    /// </summary>
    private static bool KeepsOrder(Particle derived, Particle baseParticle)
    {
        if (derived.Term is not ModelGroup d || baseParticle.Term is not ModelGroup b || d.Compositor != b.Compositor)
        {
            return true;
        }

        int next = 0;
        foreach (Particle child in d.Particles)
        {
            int found = -1;
            bool counterpart = false;
            for (int j = next; j < b.Particles.Count && found < 0; j++)
            {
                if (SameTerm(child, b.Particles[j]))
                {
                    counterpart = true;
                    if (KeepsOrder(child, b.Particles[j]))
                    {
                        found = j;
                    }
                }
            }

            if (found >= 0)
            {
                next = found + 1;
                continue;
            }

            if (counterpart)
            {
                // A group of the same kind is there, but the particles inside it are reordered.
                return false;
            }

            for (int j = 0; j < next; j++)
            {
                if (SameTerm(child, b.Particles[j]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private enum Mapping
    {
        /// <summary>The derived particle can stand for the base particle.</summary>
        Yes,

        /// <summary>The two share names, but the derived particle cannot stand for the base one.</summary>
        No,

        /// <summary>The two share no names, so one is not a candidate for the other.</summary>
        Unrelated,
    }

    /// <summary>
    /// XSD 1.0 compares the occurrence ranges of the particles a restriction maps onto the base's, so an optional particle cannot restrict a required
    /// one even where the base group as a whole may be empty. This follows that mapping for elements and the sequence and choice groups, and answers
    /// yes where it cannot tell. Inferred from msData addB118, particlesHa161, Hb008 and Z001; the specification was not read.
    /// </summary>
    private static bool KeepsOccurrenceRanges(Particle derived, Particle baseParticle)
    {
        Particle d = Prune(derived);
        Particle b = Prune(baseParticle);
        return MapsOnto(d, b) != Mapping.No || MapsOnto(Simplify(d), Simplify(b)) != Mapping.No;
    }

    /// <summary>The particle without the particles that may not occur (<c>maxOccurs="0"</c>), which a restriction uses to remove an element.</summary>
    private static Particle Prune(Particle p)
    {
        if (p.Term is not ModelGroup group)
        {
            return p;
        }

        var copy = new ModelGroup(group.Compositor);
        foreach (Particle child in group.Particles)
        {
            if (child.Max != 0)
            {
                copy.Particles.Add(Prune(child));
            }
        }

        return new Particle(p.Min, p.Max, copy);
    }

    private static Particle Simplify(Particle p)
    {
        if (p.Term is not ModelGroup group)
        {
            return p;
        }

        var children = new List<Particle>();
        foreach (Particle child in group.Particles)
        {
            Particle simple = Simplify(child);
            if (simple.Min == 1 && simple.Max == 1 && simple.Term is ModelGroup inner && inner.Compositor == group.Compositor && group.Compositor != Compositor.All)
            {
                children.AddRange(inner.Particles);
            }
            else
            {
                children.Add(simple);
            }
        }

        if (children.Count == 1)
        {
            Particle only = children[0];
            if (p.Min == 1 && p.Max == 1)
            {
                return only;
            }

            if (only.Min == 1 && only.Max == 1)
            {
                return new Particle(p.Min, p.Max, only.Term);
            }
        }

        var copy = new ModelGroup(group.Compositor);
        copy.Particles.AddRange(children);
        return new Particle(p.Min, p.Max, copy);
    }

    private static bool RangeWithin(Particle derived, Particle baseParticle) =>
        derived.Min >= baseParticle.Min && (baseParticle.Max == Particle.Unbounded || (derived.Max != Particle.Unbounded && derived.Max <= baseParticle.Max));

    private static bool Names(Particle p, ElementDeclaration element)
    {
        if (p.Term is ElementDeclaration e)
        {
            return e.Matches(element.TargetNamespace ?? string.Empty, element.Name) || element.Matches(e.TargetNamespace ?? string.Empty, e.Name);
        }

        if (p.Term is ModelGroup g)
        {
            foreach (Particle child in g.Particles)
            {
                if (Names(child, element))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Related(Particle derived, Particle baseParticle)
    {
        if (derived.Term is ElementDeclaration d)
        {
            return Names(baseParticle, d);
        }

        if (derived.Term is ModelGroup g)
        {
            foreach (Particle child in g.Particles)
            {
                if (Related(child, baseParticle))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Emptiable(Particle p)
    {
        if (p.Min == 0)
        {
            return true;
        }

        if (p.Term is not ModelGroup g)
        {
            return false;
        }

        if (g.Particles.Count == 0)
        {
            return true;
        }

        foreach (Particle child in g.Particles)
        {
            if (Emptiable(child) == (g.Compositor == Compositor.Choice))
            {
                return g.Compositor == Compositor.Choice;
            }
        }

        return g.Compositor != Compositor.Choice;
    }

    private static Mapping MapsOnto(Particle derived, Particle baseParticle)
    {
        if (derived.Term is ElementDeclaration { IsSupported: true } d && baseParticle.Term is ElementDeclaration { IsSupported: true } b)
        {
            return !Names(baseParticle, d) ? Mapping.Unrelated : RangeWithin(derived, baseParticle) ? Mapping.Yes : Mapping.No;
        }

        if (derived.Term is ElementDeclaration { IsSupported: true } derivedElement && baseParticle.Term is ModelGroup baseGroup)
        {
            if (!Related(derived, baseParticle))
            {
                return Mapping.Unrelated;
            }

            // An element restricting an xs:all group maps onto the group's element of the same name, whatever the order.
            if (baseGroup.Compositor == Compositor.All)
            {
                foreach (Particle candidate in baseGroup.Particles)
                {
                    if (candidate.Term is ElementDeclaration { IsSupported: true } && Names(candidate, derivedElement))
                    {
                        return RangeWithin(derived, candidate) ? Mapping.Yes : Mapping.No;
                    }
                }
            }

            // An element restricting a group is taken as a group of the same kind that holds only the element.
            var wrapper = new ModelGroup(baseGroup.Compositor);
            wrapper.Particles.Add(derived);
            return MapsOnto(new Particle(1, 1, wrapper), baseParticle);
        }

        if (derived.Term is ModelGroup derivedGroup && baseParticle.Term is ElementDeclaration { IsSupported: true } baseElement)
        {
            // A group of the members of a substitution group may restrict its head, so the head's particle is not judged here.
            return baseElement.Members.Count > 0 ? Mapping.Yes : Names(derived, baseElement) ? Mapping.No : Mapping.Unrelated;
        }

        if (derived.Term is not ModelGroup dg || baseParticle.Term is not ModelGroup bg)
        {
            return Mapping.Yes;
        }

        if (!Related(derived, baseParticle))
        {
            return Mapping.Unrelated;
        }

        if (bg.Compositor == Compositor.All && dg.Compositor == Compositor.Sequence)
        {
            return MapsUnordered(derived, dg, baseParticle, bg);
        }

        if (dg.Compositor != bg.Compositor || dg.Compositor == Compositor.All)
        {
            return Mapping.Yes;
        }

        if (!RangeWithin(derived, baseParticle))
        {
            return Mapping.No;
        }

        return dg.Compositor == Compositor.Sequence ? MapsInOrder(dg.Particles, bg.Particles, 0, 0, lax: false) : MapsInOrder(dg.Particles, bg.Particles, 0, 0, lax: true);
    }

    /// <summary>
    /// A sequence restricting an xs:all group: each element of the sequence maps onto the base element of the same name, in any
    /// order, and its occurrence range must lie within that element's. The sequence's own range must lie within the group's.
    /// Anything the rule does not model (a nested group, a wildcard, an element the base group lacks) is left to the language check.
    /// </summary>
    private static Mapping MapsUnordered(Particle derived, ModelGroup derivedGroup, Particle baseParticle, ModelGroup baseGroup)
    {
        if (!RangeWithin(derived, baseParticle))
        {
            return Mapping.No;
        }

        var used = new HashSet<Particle>();
        foreach (Particle child in derivedGroup.Particles)
        {
            if (child.Term is not ElementDeclaration { IsSupported: true } element)
            {
                return Mapping.Yes;
            }

            Particle? target = null;
            foreach (Particle candidate in baseGroup.Particles)
            {
                if (candidate.Term is ElementDeclaration && !used.Contains(candidate) && Names(candidate, element))
                {
                    target = candidate;
                    break;
                }
            }

            if (target is null)
            {
                return Mapping.Yes;
            }

            used.Add(target);
            if (!RangeWithin(child, target))
            {
                return Mapping.No;
            }
        }

        return Mapping.Yes;
    }

    /// <summary>Whether the derived particles from <paramref name="i"/> map, in order, onto the base particles from <paramref name="j"/> (the base's skipped sequence particles must be emptiable).</summary>
    private static Mapping MapsInOrder(List<Particle> derived, List<Particle> baseParticles, int i, int j, bool lax)
    {
        if (i == derived.Count)
        {
            if (!lax)
            {
                for (int k = j; k < baseParticles.Count; k++)
                {
                    if (!Emptiable(baseParticles[k]))
                    {
                        return Mapping.No;
                    }
                }
            }

            return Mapping.Yes;
        }

        bool anyRelated = false;
        for (int k = j; k < baseParticles.Count; k++)
        {
            if (!lax && k > j && !Emptiable(baseParticles[k - 1]))
            {
                break;
            }

            Mapping m = MapsOnto(derived[i], baseParticles[k]);
            if (m == Mapping.Unrelated)
            {
                continue;
            }

            anyRelated = true;
            if (m == Mapping.Yes && MapsInOrder(derived, baseParticles, i + 1, k + 1, lax) == Mapping.Yes)
            {
                return Mapping.Yes;
            }
        }

        // A derived particle with no counterpart is left to the language check.
        if (!anyRelated)
        {
            for (int k = 0; k < baseParticles.Count; k++)
            {
                if (MapsOnto(derived[i], baseParticles[k]) != Mapping.Unrelated)
                {
                    anyRelated = true;
                }
            }

            return anyRelated ? Mapping.No : MapsInOrder(derived, baseParticles, i + 1, j, lax);
        }

        return Mapping.No;
    }

    private static bool SameTerm(Particle x, Particle y)
    {
        if (x.Term is ElementDeclaration ex && y.Term is ElementDeclaration ey)
        {
            return ReferenceEquals(ex, ey) || (ex.Name == ey.Name && (ex.TargetNamespace ?? string.Empty) == (ey.TargetNamespace ?? string.Empty));
        }

        return x.Term is ModelGroup gx && y.Term is ModelGroup gy && gx.Compositor == gy.Compositor;
    }

    /// <summary>Whether an element or wildcard of a restriction may stand for the base's particle that accepts the same names.</summary>
    private string? PairRestricts(CmParticle derived, CmParticle baseParticle)
    {
        if (baseParticle is CmWildcard baseWildcard)
        {
            if (derived is CmWildcard derivedWildcard)
            {
                if (Strength(derivedWildcard.Wildcard.ProcessContents) > Strength(baseWildcard.Wildcard.ProcessContents))
                {
                    return "a wildcard may not process its content less strictly than the base's";
                }

                // The keywords are not names the representatives test, so they are compared directly (XSD 1.1 Part 1 §3.10.6.2 items 2 and 3).
                if ((baseWildcard.Wildcard.DisallowDefined && !derivedWildcard.Wildcard.DisallowDefined)
                    || (baseWildcard.Wildcard.DisallowSibling && !derivedWildcard.Wildcard.DisallowSibling))
                {
                    return "a wildcard must disallow ##defined and ##definedSibling when the base's wildcard does";
                }
            }

            return null;
        }

        if (derived is not CmElement d || baseParticle is not CmElement b)
        {
            return "a wildcard cannot restrict an element";
        }

        ElementDeclaration dd = d.Declaration;
        ElementDeclaration bd = b.Declaration;
        if (!dd.IsSupported || !bd.IsSupported)
        {
            return null;
        }

        if (dd.Nillable && !bd.Nillable)
        {
            return "the element '" + dd.Name + "' is nillable but the base type's is not";
        }

        if (!dd.Block.IsSupersetOf(bd.Block))
        {
            return "the element '" + dd.Name + "' blocks fewer derivations than the base type's";
        }

        if (bd.Fixed is not null && (dd.Fixed is null || !FixedEqual(dd.SimpleType, dd.Fixed, bd.Fixed)))
        {
            return "the element '" + dd.Name + "' is fixed in the base type";
        }

        if (Is11 && bd.Alternatives.Count > 0)
        {
            string? tableProblem = TypeTableRestricts(dd, bd);
            if (tableProblem is not null)
            {
                return tableProblem;
            }
        }

        if (bd.ComplexType is { IsAnyType: true })
        {
            return null;
        }

        if (bd.SimpleType is not null)
        {
            return dd.SimpleType is not null && dd.SimpleType.IsValidlyDerivedFrom(bd.SimpleType) ? null : "the type of the element '" + dd.Name + "' is not derived from the base type's";
        }

        if (bd.ComplexType is not null && dd.ComplexType is not null)
        {
            for (ComplexTypeDefinition? t = dd.ComplexType; t is not null; t = t.Base)
            {
                if (ReferenceEquals(t, bd.ComplexType))
                {
                    return null;
                }

                // A type reached through an extension step does not restrict the base element's type (suite particlesIj008).
                if (t.DerivedBy == ComplexDerivation.Extension)
                {
                    return "the type of the element '" + dd.Name + "' is derived from the base type's by extension";
                }
            }

            return "the type of the element '" + dd.Name + "' is not derived from the base type's";
        }

        return "the type of the element '" + dd.Name + "' is not derived from the base type's";
    }

    /// <summary>
    /// The type table of a restricting element against the base element's (XSD 1.1 Part 1 §3.9.6.2 Particle Valid (Restriction), the type table clause;
    /// inferred from the saxon test <c>cta0043</c>): the same tests in the same order, each with a type derived from the base alternative's.
    /// </summary>
    private static string? TypeTableRestricts(ElementDeclaration dd, ElementDeclaration bd)
    {
        if (dd.Alternatives.Count != bd.Alternatives.Count)
        {
            return "the type table of the element '" + dd.Name + "' does not have the base type's alternatives";
        }

        for (int i = 0; i < bd.Alternatives.Count; i++)
        {
            TypeAlternative r = dd.Alternatives[i];
            TypeAlternative b = bd.Alternatives[i];
            if (!string.Equals(r.Test?.Text, b.Test?.Text, StringComparison.Ordinal) || !AlternativeDerived(r, b))
            {
                return "an alternative of the element '" + dd.Name + "' is not a restriction of the base type's alternative";
            }
        }

        if (bd.DefaultAlternative is not null && dd.DefaultAlternative is not null && !AlternativeDerived(dd.DefaultAlternative, bd.DefaultAlternative))
        {
            return "the default type of the element '" + dd.Name + "' is not derived from the base type's";
        }

        return null;
    }

    private static bool AlternativeDerived(TypeAlternative r, TypeAlternative b)
    {
        if (b.SimpleType is not null)
        {
            return r.SimpleType is not null && r.SimpleType.IsValidlyDerivedFrom(b.SimpleType);
        }

        for (ComplexTypeDefinition? t = r.ComplexType; t is not null; t = t.Base)
        {
            if (ReferenceEquals(t, b.ComplexType))
            {
                return true;
            }
        }

        return b.ComplexType is { IsAnyType: true };
    }

    /// <summary>Whether two fixed values denote the same value of <paramref name="type"/>.</summary>
    private bool FixedEqual(SimpleTypeDefinition? type, string a, string b)
    {
        if (a == b)
        {
            return true;
        }

        if (type is null)
        {
            return false;
        }

        try
        {
            return new SimpleTypeValidator(_version).AreEqual(type, a, b, null);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary><c>xs:simpleContent</c> with <c>xs:restriction</c> (XSD 1.1 Part 1 §3.4.2.2): the simple content is restricted with facets, and the attributes as in a complex content restriction.</summary>
    private void CompleteSimpleRestriction(ComplexTypeDefinition type, XElement content, XElement derivation)
    {
        string? baseText = (string?)derivation.Attribute("base");
        if (baseText is null)
        {
            Error(derivation, "s4s-att-must-appear", "xs:restriction needs a base.");
            return;
        }

        Resolution r = ResolveBase(type, derivation, baseText, out SimpleTypeDefinition? simpleBase, out ComplexTypeDefinition? complexBase, out bool circular);
        if (r == Resolution.Found && simpleBase is not null)
        {
            Error(derivation, "src-ct.2.1", "The base of a simple content restriction must be a complex type.");
            return;
        }

        if (r != Resolution.Complex || complexBase is null)
        {
            return;
        }

        if (circular)
        {
            Error(derivation, "ct-props-correct.3", "The type " + type.DisplayName + " is derived from itself.");
            return;
        }

        if (complexBase.IsAnyType || complexBase.Content == ContentKind.Empty || complexBase.Content == ContentKind.ElementOnly)
        {
            Error(derivation, "src-ct.2.1", "The base of a simple content restriction must have simple content or be mixed with emptiable content.");
            return;
        }

        // A mixed base is allowed only when its content is emptiable (XSD 1.1 Part 1 §3.4.2, src-ct.2.1 and the content type of
        // a simple-content restriction); the type then takes the simpleType child as its content.
        if (complexBase.Content != ContentKind.Simple && complexBase.Particle is not null && !ContentModel.IsNullable(ContentModel.Build(complexBase.Particle)))
        {
            Error(derivation, "src-ct.2.1", "The base of a simple content restriction must have simple content or be mixed with emptiable content.");
            return;
        }

        if ((complexBase.Final & DerivationSet.Restriction) != 0)
        {
            Error(derivation, "derivation-ok-restriction.1", "The base type " + complexBase.DisplayName + " is final for restriction.");
        }

        SimpleTypeDefinition? simpleContent = BuildRestriction(derivation, null, null, complexBase.Content == ContentKind.Simple ? complexBase.SimpleContent : BuiltInSimpleTypes.AnySimpleType);
        var ownUses = new List<AttributeUse>();
        var wild = new List<Wildcard>();
        var sawAttributes = false;
        foreach (XElement child in derivation.Elements())
        {
            if (child.Name == XsNs + "annotation" || child.Name == XsNs + "simpleType" || (child.Name.Namespace == XsNs && IsFacetName(child.Name.LocalName)))
            {
                // The facets come before the attributes (msData ctD042).
                if (sawAttributes && child.Name != XsNs + "annotation")
                {
                    Error(child, "s4s-elt-invalid-content", "xs:" + child.Name.LocalName + " cannot follow an attribute in xs:restriction.");
                }

                continue;
            }

            sawAttributes = true;
            if (!CollectAttributeChild(child, ownUses, wild))
            {
                if (Is11 && child.Name == XsNs + "assert")
                {
                    ParseTypeAssertion(type, child);
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:restriction.");
                }
            }
        }

        AddDefaultAttributeGroup(derivation, ownUses, wild);
        type.Base = complexBase;
        type.Content = ContentKind.Simple;
        if (simpleContent is null)
        {
            // The restricted simple type was an error or not modelled; the type still has simple content.
            return;
        }

        type.DerivedBy = ComplexDerivation.Restriction;
        type.Content = ContentKind.Simple;
        type.SimpleContent = simpleContent;
        Wildcard? wildcard = IntersectAll(wild);
        var ownNames = new HashSet<string>(ownUses.Select(UseName), StringComparer.Ordinal);
        var uses = new List<AttributeUse>(ownUses);
        uses.AddRange(complexBase.Attributes.Where(u => !ownNames.Contains(UseName(u))));
        type.AttributeWildcard = wildcard;
        type.Attributes.AddRange(uses.Where(u => u.Kind != AttributeUseKind.Prohibited));
        FinishComplexType(type, content);
        CheckAttributeRestriction(derivation, ownUses, wildcard, complexBase);
    }
}
