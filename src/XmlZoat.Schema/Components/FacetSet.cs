using System.Collections.Generic;
using System.Numerics;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;

namespace XmlZoat.Schema.Components;

/// <summary>The constraining facets one derivation step specifies (XSD 1.1 Part 2 §4.3).</summary>
internal sealed class FacetSet
{
    public BigInteger? Length { get; set; }

    /// <summary>Whether any facet narrows the type: a length, a digit count, a bound, a pattern, an enumeration, an assertion or an explicit time zone.</summary>
    public bool HasAny =>
        Length is not null || MinLength is not null || MaxLength is not null || TotalDigits is not null || FractionDigits is not null || ExplicitTimezone is not null
        || MinInclusive is not null || MaxInclusive is not null || MinExclusive is not null || MaxExclusive is not null || Patterns.Count > 0 || Enumeration.Count > 0 || AssertionTests.Count > 0;

    public BigInteger? MinLength { get; set; }

    public BigInteger? MaxLength { get; set; }

    public BigInteger? TotalDigits { get; set; }

    public BigInteger? FractionDigits { get; set; }

    public WhitespaceFacet? WhiteSpace { get; set; }

    /// <summary><c>explicitTimezone</c> (XSD 1.1): <c>required</c>, <c>prohibited</c> or <c>optional</c>.</summary>
    public string? ExplicitTimezone { get; set; }

    public AtomicValue? MinInclusive { get; set; }

    public AtomicValue? MaxInclusive { get; set; }

    public AtomicValue? MinExclusive { get; set; }

    public AtomicValue? MaxExclusive { get; set; }

    /// <summary>The <c>pattern</c> facets of this step; they are ANDed with the base type's patterns, ORed within the step.</summary>
    public List<string> Patterns { get; } = new();

    /// <summary>The lexical forms of the <c>enumeration</c> facets of this step.</summary>
    public List<string> Enumeration { get; } = new();

    /// <summary>
    /// For a type of <c>xs:QName</c> or <c>xs:NOTATION</c> values (or a list of them), the expanded names (<c>{namespace}local</c>) of each <c>enumeration</c> value, one array per value and
    /// aligned with <see cref="Enumeration"/>. A QName means what the in-scope namespaces of the facet element say (XSD 1.1 Part 2 Â§3.3.18), not what the instance's do; a null entry is a prefix that is not bound.
    /// </summary>
    public List<string?[]> EnumerationQNames { get; } = new();

    /// <summary>The names of the facets marked <c>fixed="true"</c>.</summary>
    public HashSet<string> Fixed { get; } = new();

    /// <summary>The compiled <c>test</c> of each <c>xs:assertion</c> facet of this step (XSD 1.1 Part 2 §4.3.13); <c>$value</c> is the typed value.</summary>
    public List<SchemaXPath> AssertionTests { get; } = new();
}
