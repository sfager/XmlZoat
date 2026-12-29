using XmlZoat.Core.Events;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Trees;

/// <summary>
/// The schema annotations of a validated tree that its arrays do not hold: the registry that resolves the type codes of its nodes, and the
/// elements that are nilled, and the typed values the validator computed. Most trees have none, so a tree without annotations holds a null reference instead of this object.
/// </summary>
internal sealed class TreeAnnotations
{
    private readonly HashSet<int>? _nilled;
    private readonly Dictionary<int, AtomicValue[]>? _elementValues;
    private readonly Dictionary<int, AtomicValue[]>? _attributeValues;
    private readonly HashSet<int>? _elementOnly;
    private readonly Dictionary<int, IdProperties>? _attributeIds;
    private readonly Dictionary<int, IdProperties>? _elementIds;

    public TreeAnnotations(
        TypeRegistry? types,
        HashSet<int>? nilled,
        Dictionary<int, AtomicValue[]>? elementValues = null,
        Dictionary<int, AtomicValue[]>? attributeValues = null,
        HashSet<int>? elementOnly = null,
        Dictionary<int, IdProperties>? attributeIds = null,
        Dictionary<int, IdProperties>? elementIds = null)
    {
        _attributeIds = attributeIds;
        _elementIds = elementIds;
        Types = types;
        _nilled = nilled;
        _elementValues = elementValues;
        _attributeValues = attributeValues;
        _elementOnly = elementOnly;
    }

    /// <summary>The registry the type codes of the tree come from, or null when they are all built-in codes.</summary>
    public TypeRegistry? Types { get; }

    /// <summary>Whether the element <paramref name="node"/> is nilled.</summary>
    public bool IsNilled(int node) => _nilled is not null && _nilled.Contains(node);

    /// <summary>The typed value computed for the element <paramref name="node"/>, or null when it has none (it then atomizes as untyped text).</summary>
    public AtomicValue[]? ElementValue(int node) => _elementValues is not null && _elementValues.TryGetValue(node, out AtomicValue[]? values) ? values : null;

    /// <summary>The typed value computed for the attribute <paramref name="attribute"/> (an index into the attribute arrays), or null when it has none.</summary>
    public AtomicValue[]? AttributeValue(int attribute) => _attributeValues is not null && _attributeValues.TryGetValue(attribute, out AtomicValue[]? values) ? values : null;

    /// <summary>The is-id and is-idref properties recorded for the attribute <paramref name="attribute"/> although its type annotation was not kept.</summary>
    public IdProperties AttributeIds(int attribute) => _attributeIds is not null && _attributeIds.TryGetValue(attribute, out IdProperties p) ? p : IdProperties.None;

    /// <summary>The is-id and is-idref properties recorded for the element <paramref name="node"/>.</summary>
    public IdProperties ElementIds(int node) => _elementIds is not null && _elementIds.TryGetValue(node, out IdProperties p) ? p : IdProperties.None;

    /// <summary>Whether the element <paramref name="node"/> has element-only content, so no typed value.</summary>
    public bool IsElementOnly(int node) => _elementOnly is not null && _elementOnly.Contains(node);
}
