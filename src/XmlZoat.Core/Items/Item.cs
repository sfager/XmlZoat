using XmlZoat.Core.Types;

namespace XmlZoat.Core.Items;

/// <summary>
/// The kinds of item in the data model. v1 creates only <see cref="Node"/> and <see cref="Atomic"/>
/// items; the others are reserved for XDM 3.x (design.md Section 2, "Designing for 3.x"). Code that
/// dispatches on <see cref="Item.Kind"/> must handle every member, not assume an item that is not a
/// node is atomic.
/// </summary>
internal enum ItemKind : byte
{
    /// <summary>A node (XDM 1.0 §6).</summary>
    Node,

    /// <summary>An atomic value (XDM 1.0 §2.4).</summary>
    Atomic,

    /// <summary>A function item (XDM 3.0 §2.8.1). Reserved.</summary>
    Function,

    /// <summary>A map (XDM 3.1 §2.8.2). Reserved.</summary>
    Map,

    /// <summary>An array (XDM 3.1 §2.8.3). Reserved.</summary>
    Array,
}

/// <summary>An item: the member of every XDM sequence (XDM 1.0 §2.4).</summary>
internal abstract class Item
{
    /// <summary>The kind of item.</summary>
    public abstract ItemKind Kind { get; }

    /// <summary>The string value (XDM 1.0 §5.13 for nodes; the result of casting to xs:string for atomic values).</summary>
    public abstract string GetStringValue();
}

/// <summary>
/// An atomic value: a value in the value space of an atomic type, with that type as its annotation
/// (XDM 1.0 §2.4). Instances are immutable.
/// </summary>
internal abstract class AtomicValue : Item
{
    protected AtomicValue(AtomicType type)
    {
        Type = type;
    }

    /// <summary>The type annotation. Never abstract (F&amp;O 1.0 §17.1).</summary>
    public AtomicType Type { get; }

    /// <inheritdoc />
    public override ItemKind Kind => ItemKind.Atomic;

    /// <summary>
    /// Returns the same value annotated with <paramref name="type"/>. The caller guarantees that
    /// <paramref name="type"/> has the same value representation (the same <see cref="AtomicType.CastPrimitive"/>
    /// family) and that the value satisfies its facets.
    /// </summary>
    public abstract AtomicValue WithType(AtomicType type);

    /// <inheritdoc />
    public override string ToString() => GetStringValue();
}
