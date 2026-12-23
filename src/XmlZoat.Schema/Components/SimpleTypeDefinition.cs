using System;
using System.Collections.Generic;
using XmlZoat.Core.Types;

namespace XmlZoat.Schema.Components;

/// <summary>
/// A simple type definition (XSD 1.1 Part 1 §3.16): a built-in type or a user-defined one. User-defined types are not
/// registered in the <see cref="TypeRegistry"/> yet; that happens when the validator needs type codes (Phase 7, slice 3).
/// </summary>
internal sealed class SimpleTypeDefinition
{
    private SimpleTypeDefinition(string? name, string? targetNamespace, TypeVariety variety, SimpleTypeDefinition? baseType, SchemaType? builtIn)
    {
        Name = name;
        TargetNamespace = targetNamespace;
        Variety = variety;
        BaseType = baseType;
        BuiltIn = builtIn;
        Facets = new FacetSet();
    }

    /// <summary>The local name, or null for an anonymous type.</summary>
    public string? Name { get; }

    /// <summary>The target namespace, or null for no namespace.</summary>
    public string? TargetNamespace { get; }

    /// <summary>Atomic, list, union, or <see cref="TypeVariety.AnySimple"/> for <c>xs:anySimpleType</c>.</summary>
    public TypeVariety Variety { get; }

    /// <summary>The base type definition; null for <c>xs:anySimpleType</c>.</summary>
    public SimpleTypeDefinition? BaseType { get; }

    /// <summary>The Core type when this is a built-in type, otherwise null.</summary>
    public SchemaType? BuiltIn { get; }

    /// <summary>For an atomic type, its primitive type (itself for a primitive).</summary>
    public SimpleTypeDefinition? Primitive { get; private set; }

    /// <summary>For a list type, its item type.</summary>
    public SimpleTypeDefinition? ItemType { get; private set; }

    /// <summary>For a union type, its member types.</summary>
    public IReadOnlyList<SimpleTypeDefinition> MemberTypes { get; private set; } = Array.Empty<SimpleTypeDefinition>();

    /// <summary>The facets this type's own derivation step specifies. Inherited facets are found along <see cref="BaseType"/>.</summary>
    public FacetSet Facets { get; }

    /// <summary>The <c>final</c> property: which derivations are blocked (<c>restriction</c>, <c>list</c>, <c>union</c>, <c>extension</c>).</summary>
    public DerivationSet Final { get; set; }

    /// <summary>Whether this is a built-in type.</summary>
    public bool IsBuiltIn => BuiltIn is not null;

    /// <summary>For messages: <c>xs:name</c>, <c>{ns}name</c> or <c>(anonymous)</c>.</summary>
    public string DisplayName => BuiltIn is not null ? BuiltIn.DisplayName : Name is null ? "(anonymous)" : TargetNamespace is { Length: > 0 } ? "{" + TargetNamespace + "}" + Name : Name;

    /// <summary>Creates the definition of a built-in type; atomic and list types are linked by <see cref="BuiltInSimpleTypes"/>.</summary>
    internal static SimpleTypeDefinition CreateBuiltIn(SchemaType type, SimpleTypeDefinition? baseType, string name) =>
        new(name, "http://www.w3.org/2001/XMLSchema", type.Variety, baseType, type);

    /// <summary>Creates an atomic type derived by restriction.</summary>
    public static SimpleTypeDefinition Atomic(string? name, string? targetNamespace, SimpleTypeDefinition baseType) =>
        new(name, targetNamespace, TypeVariety.Atomic, baseType, null) { Primitive = baseType.Primitive };

    /// <summary>Creates a list type; <paramref name="baseType"/> is <c>xs:anySimpleType</c> for a new list and the list type for a restriction.</summary>
    public static SimpleTypeDefinition List(string? name, string? targetNamespace, SimpleTypeDefinition baseType, SimpleTypeDefinition itemType) =>
        new(name, targetNamespace, TypeVariety.List, baseType, null) { ItemType = itemType };

    /// <summary>Creates a union type.</summary>
    public static SimpleTypeDefinition Union(string? name, string? targetNamespace, SimpleTypeDefinition baseType, IReadOnlyList<SimpleTypeDefinition> members) =>
        new(name, targetNamespace, TypeVariety.Union, baseType, null) { MemberTypes = members };

    internal void LinkBuiltIn(SimpleTypeDefinition? primitive, SimpleTypeDefinition? itemType)
    {
        Primitive = primitive;
        ItemType = itemType;
    }

    /// <summary>Whether this type is <paramref name="other"/>, derives from it, or derives from a member of a union that <paramref name="other"/> derives from (XSD 1.1 Part 2 §3.16.6.3 "Type Derivation OK (Simple)").</summary>
    public bool IsValidlyDerivedFrom(SimpleTypeDefinition other)
    {
        if (IsDerivedFrom(other))
        {
            return true;
        }

        // A union derived from another by restriction has the same members, but once a facet narrows it none of them may stand for it;
        // a restriction with no facets still can (saxon simple012, simple014, simple015, simple016).
        SimpleTypeDefinition? union = other;
        while (union is not null && union.Variety == TypeVariety.Union && !(union.MemberTypes is not null && union.BaseType is { Variety: TypeVariety.AnySimple }))
        {
            if (union.Facets.HasAny)
            {
                return false;
            }

            union = union.BaseType;
        }

        if (union is { Variety: TypeVariety.Union, MemberTypes: not null })
        {
            foreach (SimpleTypeDefinition member in union.MemberTypes)
            {
                if (IsValidlyDerivedFrom(member))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether this type is <paramref name="other"/> or is derived from it by restriction.</summary>
    public bool IsDerivedFrom(SimpleTypeDefinition other)
    {
        for (SimpleTypeDefinition? t = this; t is not null; t = t.BaseType)
        {
            if (ReferenceEquals(t, other))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The nearest built-in type along the restriction chain; facet values are checked against it.</summary>
    public SimpleTypeDefinition? NearestBuiltIn
    {
        get
        {
            for (SimpleTypeDefinition? t = this; t is not null; t = t.BaseType)
            {
                if (t.IsBuiltIn)
                {
                    return t;
                }
            }

            return null;
        }
    }

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>The derivation methods of a <c>final</c> property (XSD 1.1 Part 1 §3.16.1).</summary>
[Flags]
internal enum DerivationSet : byte
{
    None = 0,
    Restriction = 1,
    List = 2,
    Union = 4,
    Extension = 8,
    All = Restriction | List | Union | Extension,
}
