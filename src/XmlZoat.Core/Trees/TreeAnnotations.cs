using System.Collections.Generic;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Trees;

/// <summary>
/// The schema annotations of a validated tree that its arrays do not hold: the registry that resolves the type codes of its nodes, and the
/// elements that are nilled. Most trees have none, so a tree without annotations holds a null reference instead of this object.
/// </summary>
internal sealed class TreeAnnotations
{
    private readonly HashSet<int>? _nilled;

    public TreeAnnotations(TypeRegistry? types, HashSet<int>? nilled)
    {
        Types = types;
        _nilled = nilled;
    }

    /// <summary>The registry the type codes of the tree come from, or null when they are all built-in codes.</summary>
    public TypeRegistry? Types { get; }

    /// <summary>Whether the element <paramref name="node"/> is nilled.</summary>
    public bool IsNilled(int node) => _nilled is not null && _nilled.Contains(node);
}
