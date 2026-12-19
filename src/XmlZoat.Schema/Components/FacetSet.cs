using System.Collections.Generic;
using System.Numerics;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;

namespace XmlZoat.Schema.Components;

/// <summary>The constraining facets one derivation step specifies (XSD 1.1 Part 2 §4.3).</summary>
internal sealed class FacetSet
{
    public BigInteger? Length { get; set; }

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

    /// <summary>The names of the facets marked <c>fixed="true"</c>.</summary>
    public HashSet<string> Fixed { get; } = new();

    /// <summary>The compiled <c>test</c> of each <c>xs:assertion</c> facet of this step (XSD 1.1 Part 2 §4.3.13); <c>$value</c> is the typed value.</summary>
    public List<SchemaXPath> AssertionTests { get; } = new();
}
