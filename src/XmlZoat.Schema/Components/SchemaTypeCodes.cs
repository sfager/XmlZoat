using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Validation;

namespace XmlZoat.Schema.Components;

/// <summary>
/// The type codes of the types of one compiled schema. A node of a validated tree carries the code of its type, and
/// <see cref="Registry"/> resolves it (design.md Section 5, "Type system"); a type definition gets its code the first time it is needed, with
/// its base type first, so a derived type's chain in the registry follows the definitions'. The codes are those of this schema's own
/// <see cref="TypeRegistry"/>, so the tree of a validated document keeps that registry (<see cref="Core.Trees.TinyTree.Types"/>).
/// </summary>
internal sealed class SchemaTypeCodes
{
    private readonly object _gate = new();
    private readonly Dictionary<SimpleTypeDefinition, SchemaType> _simple = new();
    private readonly Dictionary<ComplexTypeDefinition, SchemaType> _complex = new();

    /// <summary>The version of XML Schema whose rules the facets of a user-defined atomic type are checked with when a value is cast to it.</summary>
    public XsdVersion Version { get; set; } = XsdVersion.Xsd11;

    /// <summary>The registry the codes come from; it holds the built-in types and the types registered so far.</summary>
    public TypeRegistry Registry { get; } = new();

    /// <summary>The type of <paramref name="definition"/>: the built-in type itself for a built-in simple type.</summary>
    public SchemaType For(SimpleTypeDefinition definition)
    {
        if (definition.BuiltIn is { } builtIn)
        {
            return builtIn;
        }

        lock (_gate)
        {
            return SimpleLocked(definition);
        }
    }

    /// <summary>The type of <paramref name="definition"/>; <c>xs:anyType</c> for the ur-type.</summary>
    public SchemaType For(ComplexTypeDefinition definition)
    {
        if (definition.IsAnyType)
        {
            return BuiltInTypes.AnyType;
        }

        lock (_gate)
        {
            return ComplexLocked(definition);
        }
    }

    private SchemaType SimpleLocked(SimpleTypeDefinition definition)
    {
        if (definition.BuiltIn is { } builtIn)
        {
            return builtIn;
        }

        if (_simple.TryGetValue(definition, out SchemaType? known))
        {
            return known;
        }

        SchemaType baseType = definition.BaseType is null ? BuiltInTypes.AnySimpleType : SimpleLocked(definition.BaseType);
        int nameCode = NameOf(definition.Name, definition.TargetNamespace);
        SchemaType created;
        switch (definition.Variety)
        {
            case TypeVariety.Atomic when baseType is AtomicType atomicBase:
                WhitespaceFacet whitespace = definition.Facets.WhiteSpace ?? atomicBase.Whitespace;
                var atomic = (AtomicType)Registry.Register(code => new AtomicType(code, nameCode, atomicBase, isPrimitive: false, isCastPrimitive: false, whitespace));
                atomic.Restriction = new FacetRestriction(definition, new SimpleTypeValidator(Version));
                created = atomic;
                break;
            case TypeVariety.List:
                SchemaType item = definition.ItemType is null ? BuiltInTypes.AnySimpleType : SimpleLocked(definition.ItemType);
                created = item is AtomicType itemType
                    ? Registry.Register(code => new ListSchemaType(code, nameCode, baseType, itemType))
                    : Registry.Register(code => new SimpleSchemaType(code, nameCode, baseType, TypeVariety.List));
                break;
            default:
                created = Registry.Register(code => new SimpleSchemaType(code, nameCode, baseType, definition.Variety));
                break;
        }

        _simple.Add(definition, created);
        return created;
    }

    private SchemaType ComplexLocked(ComplexTypeDefinition definition)
    {
        if (definition.IsAnyType)
        {
            return BuiltInTypes.AnyType;
        }

        if (_complex.TryGetValue(definition, out SchemaType? known))
        {
            return known;
        }

        SchemaType baseType = definition.Base is null ? BuiltInTypes.AnyType : ComplexLocked(definition.Base);
        int nameCode = NameOf(definition.Name, definition.TargetNamespace);
        SchemaType created = Registry.Register(code => new ComplexSchemaType(code, nameCode, baseType));
        _complex.Add(definition, created);
        return created;
    }

    /// <summary>The facets of a user-defined atomic type, checked on the lexical form of the value being cast to it.</summary>
    private sealed class FacetRestriction : IAtomicRestriction
    {
        private readonly SimpleTypeDefinition _definition;
        private readonly SimpleTypeValidator _validator;

        public FacetRestriction(SimpleTypeDefinition definition, SimpleTypeValidator validator)
        {
            _definition = definition;
            _validator = validator;
        }

        public bool Accepts(AtomicValue value)
        {
            // The facets apply to the canonical lexical form (F&O 1.0 §17.1.1): that of an xs:decimal always has a fraction part.
            string lexical = value.GetStringValue();
            if (value is DecimalValue && lexical.IndexOf('.') < 0)
            {
                lexical += ".0";
            }

            return _validator.Validate(_definition, lexical, null).Outcome != ValidationOutcome.Invalid;
        }
    }

    private static int NameOf(string? name, string? targetNamespace) =>
        name is null ? -1 : NamePool.Shared.Allocate(targetNamespace ?? string.Empty, name);
}
