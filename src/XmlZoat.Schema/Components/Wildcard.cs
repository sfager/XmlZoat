using System;
using System.Collections.Generic;
using System.Linq;

namespace XmlZoat.Schema.Components;

/// <summary>How a wildcard treats the element or attribute it matches (XSD 1.1 Part 1 §3.10.1, {process contents}).</summary>
internal enum ProcessContents : byte
{
    Strict,
    Lax,
    Skip,
}

internal enum NamespaceConstraintKind : byte
{
    /// <summary>Any namespace, including none.</summary>
    Any,

    /// <summary>Any namespace except those listed (the empty string stands for "no namespace").</summary>
    Not,

    /// <summary>Only the namespaces listed.</summary>
    Set,
}

/// <summary>
/// A wildcard (XSD 1.1 Part 1 §3.10): <c>xs:any</c> or <c>xs:anyAttribute</c>. Its namespace constraint is held as
/// a kind and a set of namespace names, which is closed under the union and intersection the schema component
/// constraints need (§3.10.6), so <c>##other</c> is <c>Not {targetNamespace, ""}</c>.
/// </summary>
internal sealed class Wildcard : Term
{
    public Wildcard(NamespaceConstraintKind kind, IEnumerable<string> namespaces, ProcessContents processContents, IEnumerable<string>? disallowedNames = null)
    {
        Kind = kind;
        Namespaces = new HashSet<string>(namespaces, StringComparer.Ordinal);
        ProcessContents = processContents;
        DisallowedNames = new HashSet<string>(disallowedNames ?? Array.Empty<string>(), StringComparer.Ordinal);
    }

    public NamespaceConstraintKind Kind { get; }

    public HashSet<string> Namespaces { get; }

    public ProcessContents ProcessContents { get; }

    /// <summary>The names <c>notQName</c> lists, as <c>{namespace}local</c> keys (XSD 1.1 Part 1 §3.10.1 {disallowed names}).</summary>
    public HashSet<string> DisallowedNames { get; }

    /// <summary>Whether {disallowed names} holds the keyword <c>defined</c>: no top-level declaration's name is allowed (XSD 1.1 Part 1 §3.10.1, §3.10.4.1).</summary>
    public bool DisallowDefined { get; private set; }

    /// <summary>Whether {disallowed names} holds the keyword <c>sibling</c>: no element declared in the containing content model is allowed (§3.10.1, §3.10.4.1).</summary>
    public bool DisallowSibling { get; private set; }

    private CompiledSchema? _declarations;
    private bool _isElementWildcard;
    private IReadOnlyList<ElementDeclaration>? _siblings;

    /// <summary>Records the keywords of <c>notQName</c> and the schema whose top-level declarations <c>##defined</c> refers to.</summary>
    public void SetKeywords(bool defined, bool sibling, CompiledSchema declarations, bool isElementWildcard)
    {
        DisallowDefined = defined;
        DisallowSibling = sibling;
        _declarations = declarations;
        _isElementWildcard = isElementWildcard;
    }

    /// <summary>
    /// A copy of this wildcard that knows the element declarations of the content model it sits in, so <c>sibling</c> can be
    /// applied (§3.10.4.1 clause 3: the governing type's content model, directly, indirectly or by substitution).
    /// </summary>
    public Wildcard WithSiblings(IReadOnlyList<ElementDeclaration> siblings)
    {
        var copy = new Wildcard(Kind, Namespaces, ProcessContents, DisallowedNames);
        copy.TakeKeywords(this, DisallowDefined, DisallowSibling);
        copy._siblings = siblings;
        return copy;
    }

    private void TakeKeywords(Wildcard from, bool defined, bool sibling)
    {
        DisallowDefined = defined;
        DisallowSibling = sibling;
        _declarations = from._declarations;
        _isElementWildcard = from._isElementWildcard;
        _siblings = from._siblings;
    }

    private bool IsDisallowedByKeyword(string ns, string local)
    {
        if (DisallowDefined && _declarations is { } schema
            && (_isElementWildcard ? schema.FindElement(ns, local) is not null : schema.FindAttribute(ns, local) is not null))
        {
            return true;
        }

        if (DisallowSibling && _siblings is { } siblings)
        {
            for (int i = 0; i < siblings.Count; i++)
            {
                if (siblings[i].Matches(ns, local))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The key of a name in <see cref="DisallowedNames"/>.</summary>
    public static string NameKey(string ns, string local) => "{" + ns + "}" + local;

    /// <summary>Whether the name satisfies the namespace constraint and is not disallowed (§3.10.4 "Wildcard allows Expanded Name").</summary>
    public bool Allows(string ns, string local) => Allows(ns) && !DisallowedNames.Contains(NameKey(ns, local)) && !IsDisallowedByKeyword(ns, local);

    private bool AllowsKey(string key)
    {
        int end = key.IndexOf((char)125);
        return Allows(key.Substring(1, end - 1), key.Substring(end + 1));
    }

    /// <summary>Whether a name in <paramref name="ns"/> (empty for none) satisfies the constraint (§3.10.4 "Wildcard allows Namespace Name").</summary>
    public bool Allows(string ns) => Kind switch
    {
        NamespaceConstraintKind.Any => true,
        NamespaceConstraintKind.Not => !Namespaces.Contains(ns),
        _ => Namespaces.Contains(ns),
    };

    /// <summary>Whether some namespace name satisfies both constraints.</summary>
    public bool Overlaps(Wildcard other)
    {
        if (Kind == NamespaceConstraintKind.Any || other.Kind == NamespaceConstraintKind.Any)
        {
            return true;
        }

        if (Kind == NamespaceConstraintKind.Not && other.Kind == NamespaceConstraintKind.Not)
        {
            return true;
        }

        Wildcard set = Kind == NamespaceConstraintKind.Set ? this : other;
        Wildcard rest = ReferenceEquals(set, this) ? other : this;
        foreach (string ns in set.Namespaces)
        {
            if (rest.Allows(ns))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The wildcard that allows exactly the names both allow (§3.10.6 "Attribute Wildcard Intersection"); keeps this wildcard's {process contents}.</summary>
    private Wildcard IntersectNamespaces(Wildcard other)
    {
        if (Kind == NamespaceConstraintKind.Any)
        {
            return new Wildcard(other.Kind, other.Namespaces, ProcessContents);
        }

        if (other.Kind == NamespaceConstraintKind.Any)
        {
            return this;
        }

        if (Kind == NamespaceConstraintKind.Not && other.Kind == NamespaceConstraintKind.Not)
        {
            var union = new HashSet<string>(Namespaces, StringComparer.Ordinal);
            union.UnionWith(other.Namespaces);
            return new Wildcard(NamespaceConstraintKind.Not, union, ProcessContents);
        }

        if (Kind == NamespaceConstraintKind.Set && other.Kind == NamespaceConstraintKind.Set)
        {
            var common = new HashSet<string>(Namespaces, StringComparer.Ordinal);
            common.IntersectWith(other.Namespaces);
            return new Wildcard(NamespaceConstraintKind.Set, common, ProcessContents);
        }

        Wildcard set = Kind == NamespaceConstraintKind.Set ? this : other;
        Wildcard not = ReferenceEquals(set, this) ? other : this;
        var kept = new HashSet<string>(set.Namespaces, StringComparer.Ordinal);
        kept.ExceptWith(not.Namespaces);
        return new Wildcard(NamespaceConstraintKind.Set, kept, ProcessContents);
    }

    /// <summary>The wildcard that allows every name either allows (§3.10.6 "Attribute Wildcard Union"); keeps this wildcard's {process contents}.</summary>
    private Wildcard UnionNamespaces(Wildcard other)
    {
        if (Kind == NamespaceConstraintKind.Any || other.Kind == NamespaceConstraintKind.Any)
        {
            return new Wildcard(NamespaceConstraintKind.Any, Array.Empty<string>(), ProcessContents);
        }

        if (Kind == NamespaceConstraintKind.Set && other.Kind == NamespaceConstraintKind.Set)
        {
            var all = new HashSet<string>(Namespaces, StringComparer.Ordinal);
            all.UnionWith(other.Namespaces);
            return new Wildcard(NamespaceConstraintKind.Set, all, ProcessContents);
        }

        if (Kind == NamespaceConstraintKind.Not && other.Kind == NamespaceConstraintKind.Not)
        {
            var common = new HashSet<string>(Namespaces, StringComparer.Ordinal);
            common.IntersectWith(other.Namespaces);
            return common.Count == 0
                ? new Wildcard(NamespaceConstraintKind.Any, Array.Empty<string>(), ProcessContents)
                : new Wildcard(NamespaceConstraintKind.Not, common, ProcessContents);
        }

        Wildcard set = Kind == NamespaceConstraintKind.Set ? this : other;
        Wildcard not = ReferenceEquals(set, this) ? other : this;
        var excluded = new HashSet<string>(not.Namespaces, StringComparer.Ordinal);
        excluded.ExceptWith(set.Namespaces);
        return excluded.Count == 0
            ? new Wildcard(NamespaceConstraintKind.Any, Array.Empty<string>(), ProcessContents)
            : new Wildcard(NamespaceConstraintKind.Not, excluded, ProcessContents);
    }

    /// <summary>
    /// Whether XSD 1.0 cannot state the union of this wildcard and <paramref name="other"/>: one is a negation that leaves out its
    /// namespace and no namespace (<c>##other</c>), the other a set that allows no namespace (<c>##local</c>) but not that namespace.
    /// The rule is read from the expectations of the suite (MS wildZ013), not from the specification.
    /// </summary>
    public bool UnionNotExpressibleIn10(Wildcard other)
    {
        Wildcard set = Kind == NamespaceConstraintKind.Set ? this : other;
        Wildcard not = ReferenceEquals(set, this) ? other : this;
        if (set.Kind != NamespaceConstraintKind.Set || not.Kind != NamespaceConstraintKind.Not || !set.Namespaces.Contains(string.Empty) || !not.Namespaces.Contains(string.Empty))
        {
            return false;
        }

        foreach (string ns in not.Namespaces)
        {
            if (ns.Length > 0 && !set.Namespaces.Contains(ns))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether every name this wildcard allows is also allowed by <paramref name="other"/> (§3.10.6 "Wildcard Subset").</summary>
    private bool NamespacesSubsetOf(Wildcard other)
    {
        if (other.Kind == NamespaceConstraintKind.Any)
        {
            return true;
        }

        switch (Kind)
        {
            case NamespaceConstraintKind.Any:
                return false;
            case NamespaceConstraintKind.Set:
                foreach (string ns in Namespaces)
                {
                    if (!other.Allows(ns))
                    {
                        return false;
                    }
                }

                return true;
            default:
                // Not {N} is a subset of Not {M} exactly when M is contained in N; an infinite set is never inside a finite one.
                return other.Kind == NamespaceConstraintKind.Not && other.Namespaces.IsSubsetOf(Namespaces);
        }
    }

    /// <summary>The wildcard that allows exactly the names both allow (§3.10.6 "Attribute Wildcard Intersection"); keeps this wildcard's {process contents}.</summary>
    public Wildcard Intersect(Wildcard other)
    {
        Wildcard result = IntersectNamespaces(other);
        bool defined = DisallowDefined || other.DisallowDefined;
        bool sibling = DisallowSibling || other.DisallowSibling;
        if (DisallowedNames.Count == 0 && other.DisallowedNames.Count == 0 && !defined && !sibling)
        {
            return result;
        }

        // A name is allowed only when both allow it, so what either disallows stays disallowed.
        var combined = new Wildcard(result.Kind, result.Namespaces, ProcessContents, DisallowedNames.Concat(other.DisallowedNames));
        combined.TakeKeywords(DisallowDefined || DisallowSibling ? this : other, defined, sibling);
        return combined;
    }

    /// <summary>The wildcard that allows every name either allows (§3.10.6 "Attribute Wildcard Union"); keeps this wildcard's {process contents}.</summary>
    public Wildcard Union(Wildcard other)
    {
        Wildcard result = UnionNamespaces(other);
        bool keepDefined = DisallowDefined && other.DisallowDefined;
        bool keepSibling = DisallowSibling && other.DisallowSibling;
        if (DisallowedNames.Count == 0 && other.DisallowedNames.Count == 0 && !keepDefined && !keepSibling)
        {
            return result;
        }

        // A name stays disallowed only when neither wildcard allows it.
        var kept = new List<string>();
        foreach (string key in DisallowedNames.Concat(other.DisallowedNames))
        {
            if (!AllowsKey(key) && !other.AllowsKey(key))
            {
                kept.Add(key);
            }
        }

        var union = new Wildcard(result.Kind, result.Namespaces, ProcessContents, kept);
        union.TakeKeywords(this, keepDefined, keepSibling);
        return union;
    }

    /// <summary>Whether every name this wildcard allows is also allowed by <paramref name="other"/> (§3.10.6 "Wildcard Subset").</summary>
    public bool IsSubsetOf(Wildcard other)
    {
        if (!NamespacesSubsetOf(other))
        {
            return false;
        }

        // A keyword the other disallows must be disallowed here too (§3.10.6.2 items 2 and 3).
        if ((other.DisallowDefined && !DisallowDefined) || (other.DisallowSibling && !DisallowSibling))
        {
            return false;
        }

        // Every name the other disallows must be disallowed here too.
        foreach (string key in other.DisallowedNames)
        {
            if (AllowsKey(key))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>How the wildcard of an open content may be interleaved with the content model (XSD 1.1 Part 1 §3.4.1).</summary>
internal enum OpenContentMode : byte
{
    Interleave,
    Suffix,
}

/// <summary>The open content of a complex type: a mode and a wildcard (XSD 1.1 Part 1 §3.4.1 {open content}).</summary>
internal sealed class OpenContent
{
    public OpenContent(OpenContentMode mode, Wildcard wildcard)
    {
        Mode = mode;
        Wildcard = wildcard;
    }

    public OpenContentMode Mode { get; }

    public Wildcard Wildcard { get; }
}
