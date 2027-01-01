using System.Numerics;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;

namespace XmlZoat.Core.Types;

/// <summary>The kind of a schema type.</summary>
internal enum TypeVariety : byte
{
    /// <summary>A complex type: <c>xs:anyType</c>, <c>xs:untyped</c> or user-defined.</summary>
    Complex,

    /// <summary><c>xs:anySimpleType</c>, the root of the simple types.</summary>
    AnySimple,

    /// <summary>An atomic simple type.</summary>
    Atomic,

    /// <summary>A list simple type.</summary>
    List,

    /// <summary>A union simple type.</summary>
    Union,
}

/// <summary>
/// A schema type: built-in or user-defined, simple or complex (XDM 1.0 §2.6; XSD 1.1 Part 1 §2.2).
/// Every type has an <see cref="int"/> code from <see cref="TypeRegistry"/>, so a node's type
/// annotation is a single integer.
/// </summary>
internal abstract class SchemaType
{
    protected SchemaType(int code, int nameCode, SchemaType? baseType, TypeVariety variety)
    {
        Code = code;
        NameCode = nameCode;
        BaseType = baseType;
        Variety = variety;
    }

    /// <summary>The registry code.</summary>
    public int Code { get; }

    /// <summary>The <see cref="NamePool.Shared"/> name code, or -1 for an anonymous type.</summary>
    public int NameCode { get; }

    /// <summary>The base type, or <see langword="null"/> for <c>xs:anyType</c>.</summary>
    public SchemaType? BaseType { get; }

    /// <summary>The variety.</summary>
    public TypeVariety Variety { get; }

    /// <summary>Whether this is a simple type (atomic, list, union or <c>xs:anySimpleType</c>).</summary>
    public bool IsSimple => Variety != TypeVariety.Complex;

    /// <summary>The type's name for messages: <c>xs:local</c> for built-in types, Clark notation otherwise.</summary>
    public string DisplayName
    {
        get
        {
            if (NameCode < 0)
            {
                return "(anonymous type " + Code + ")";
            }

            NamePool pool = NamePool.Shared;
            return pool.GetUriCode(NameCode) == UriCodes.Xs
                ? "xs:" + pool.GetLocalName(NameCode)
                : pool.GetClarkName(NameCode);
        }
    }

    /// <summary>
    /// Whether this type is <paramref name="other"/> or is derived from it, directly or indirectly
    /// (XSD 1.1 Part 1 §3.4.6.4 / §3.16.6.3, for derivation by restriction along the base chain).
    /// </summary>
    public bool IsSameOrDerivedFrom(SchemaType other)
    {
        for (SchemaType? t = this; t is not null; t = t.BaseType)
        {
            if (ReferenceEquals(t, other))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// For an anonymous user-defined type, the global element or attribute declaration that has it, which identifies it in every compilation of the
    /// same schema; otherwise null.
    /// </summary>
    public string? DeclarationKey { get; set; }

    /// <summary>
    /// <see cref="IsSameOrDerivedFrom"/>, also true where the two types come from separate compilations of a schema: a user-defined type is then
    /// matched by its name, or an anonymous one by its <see cref="DeclarationKey"/>. XPath 2.0 §2.2.5 requires the definitions of a data model and of
    /// the in-scope schema definitions to be equivalent, not the same, and leaves the result undefined where they are not.
    /// </summary>
    public bool IsDerivedFromEquivalent(SchemaType other)
    {
        if (IsSameOrDerivedFrom(other))
        {
            return true;
        }

        if (other.Code < TypeCodes.BuiltInCount || (other.NameCode < 0 && other.DeclarationKey is null))
        {
            return false;
        }

        for (SchemaType? t = this; t is not null; t = t.BaseType)
        {
            if (other.NameCode >= 0 ? t.NameCode == other.NameCode : t.DeclarationKey == other.DeclarationKey)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>A complex type. Phase 0 defines only <c>xs:anyType</c> and <c>xs:untyped</c>.</summary>
internal sealed class ComplexSchemaType : SchemaType
{
    public ComplexSchemaType(int code, int nameCode, SchemaType? baseType, ComplexContent content = ComplexContent.Mixed)
        : base(code, nameCode, baseType, TypeVariety.Complex)
    {
        Content = content;
    }

    /// <summary>The kind of content the type allows; mixed for xs:anyType and xs:untyped.</summary>
    public ComplexContent Content { get; }
}

/// <summary>The {content type} of a complex type (XML Schema Part 1 §3.4.1), as far as the data model needs it.</summary>
internal enum ComplexContent : byte
{
    Mixed,
    ElementOnly,
    Empty,
    Simple,
}

/// <summary><c>xs:anySimpleType</c>, or a union type.</summary>
internal sealed class SimpleSchemaType : SchemaType
{
    public SimpleSchemaType(int code, int nameCode, SchemaType? baseType, TypeVariety variety)
        : base(code, nameCode, baseType, variety)
    {
    }
}

/// <summary>A list type such as <c>xs:NMTOKENS</c>.</summary>
internal sealed class ListSchemaType : SchemaType
{
    public ListSchemaType(int code, int nameCode, SchemaType baseType, AtomicType itemType)
        : base(code, nameCode, baseType, TypeVariety.List)
    {
        ItemType = itemType;
    }

    /// <summary>The item type.</summary>
    public AtomicType ItemType { get; }
}

/// <summary>
/// The constraints a user-defined atomic type adds to its base type (its facets, which only a schema processor can check). A value cast to the type
/// must be accepted by it (F&amp;O 1.0 §17.1.1: a cast to a derived type checks the facets of the derivation).
/// </summary>
internal interface IAtomicRestriction
{
    /// <summary>Whether <paramref name="value"/>, already cast to the primitive type the type derives from, satisfies the type's facets.</summary>
    bool Accepts(AtomicValue value);
}

/// <summary>The lexical and value constraints a built-in derived atomic type adds to its base type.</summary>
internal enum BuiltInConstraint : byte
{
    None,
    Language,
    Nmtoken,
    Name,
    NCName,
    IntegerRange,
    TimezoneRequired,
}

/// <summary>An atomic type (XDM 1.0 §2.6; XSD 1.1 Part 2 §2.4.1).</summary>
internal sealed class AtomicType : SchemaType
{
    private readonly AtomicType? _primitive;
    private readonly AtomicType? _castPrimitive;

    public AtomicType(
        int code,
        int nameCode,
        SchemaType baseType,
        bool isPrimitive,
        bool isCastPrimitive,
        WhitespaceFacet whitespace,
        bool isAbstract = false,
        BuiltInConstraint constraint = BuiltInConstraint.None,
        BigInteger? minInclusive = null,
        BigInteger? maxInclusive = null)
        : base(code, nameCode, baseType, TypeVariety.Atomic)
    {
        var atomicBase = baseType as AtomicType;
        _primitive = isPrimitive ? null : atomicBase?._primitive ?? atomicBase;
        _castPrimitive = isCastPrimitive ? null : atomicBase?.CastPrimitive;
        Whitespace = whitespace;
        IsAbstract = isAbstract;
        Constraint = constraint;
        MinInclusive = minInclusive;
        MaxInclusive = maxInclusive;
    }

    /// <summary>
    /// The primitive type this type derives from (itself for a primitive type, and for
    /// <c>xs:untypedAtomic</c> and <c>xs:anyAtomicType</c>).
    /// </summary>
    public AtomicType PrimitiveType => _primitive ?? this;

    /// <summary>
    /// The type that heads this type's row and column in the casting table of F&amp;O 1.0 §17.1:
    /// the primitive type, except that <c>xs:integer</c>, <c>xs:yearMonthDuration</c>,
    /// <c>xs:dayTimeDuration</c> and <c>xs:untypedAtomic</c> stand for themselves.
    /// </summary>
    public AtomicType CastPrimitive => _castPrimitive ?? this;

    /// <summary>The <c>whiteSpace</c> facet applied before lexical parsing.</summary>
    public WhitespaceFacet Whitespace { get; }

    /// <summary>The facets of a user-defined type, checked when a value is cast to it; null for a built-in type and for one with no facets of its own.</summary>
    public IAtomicRestriction? Restriction { get; set; }

    /// <summary>Whether no value can have this type annotation (<c>xs:anyAtomicType</c>, <c>xs:NOTATION</c>).</summary>
    public bool IsAbstract { get; }

    /// <summary>The constraint a built-in derived type adds to its base.</summary>
    public BuiltInConstraint Constraint { get; }

    /// <summary>For <see cref="BuiltInConstraint.IntegerRange"/>, the inclusive minimum, if any.</summary>
    public BigInteger? MinInclusive { get; }

    /// <summary>For <see cref="BuiltInConstraint.IntegerRange"/>, the inclusive maximum, if any.</summary>
    public BigInteger? MaxInclusive { get; }

    /// <summary>The cast-table code of <see cref="CastPrimitive"/>.</summary>
    public int CastPrimitiveCode => CastPrimitive.Code;
}
