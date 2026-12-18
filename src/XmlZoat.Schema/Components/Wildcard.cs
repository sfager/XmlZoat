using System;
using System.Collections.Generic;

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
    public Wildcard(NamespaceConstraintKind kind, IEnumerable<string> namespaces, ProcessContents processContents)
    {
        Kind = kind;
        Namespaces = new HashSet<string>(namespaces, StringComparer.Ordinal);
        ProcessContents = processContents;
    }

    public NamespaceConstraintKind Kind { get; }

    public HashSet<string> Namespaces { get; }

    public ProcessContents ProcessContents { get; }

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
    public Wildcard Intersect(Wildcard other)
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
    public Wildcard Union(Wildcard other)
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

    /// <summary>Whether every name this wildcard allows is also allowed by <paramref name="other"/> (§3.10.6 "Wildcard Subset").</summary>
    public bool IsSubsetOf(Wildcard other)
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
}
