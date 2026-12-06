using System;
using System.Collections.Generic;
using System.Numerics;
using XmlZoat.Core.Names;

namespace XmlZoat.Core.Types;

/// <summary>Fixed registry codes of the built-in types. User-defined types start at <see cref="FirstUserCode"/>.</summary>
internal static class TypeCodes
{
    public const int AnyType = 0;
    public const int AnySimpleType = 1;
    public const int AnyAtomicType = 2;
    public const int Untyped = 3;
    public const int UntypedAtomic = 4;

    // The 19 primitive types (XSD 1.1 Part 2 §3.3).
    public const int String = 5;
    public const int Boolean = 6;
    public const int Decimal = 7;
    public const int Float = 8;
    public const int Double = 9;
    public const int Duration = 10;
    public const int DateTime = 11;
    public const int Time = 12;
    public const int Date = 13;
    public const int GYearMonth = 14;
    public const int GYear = 15;
    public const int GMonthDay = 16;
    public const int GDay = 17;
    public const int GMonth = 18;
    public const int HexBinary = 19;
    public const int Base64Binary = 20;
    public const int AnyURI = 21;
    public const int QName = 22;
    public const int Notation = 23;

    // Derived from xs:string (XSD 1.1 Part 2 §3.4).
    public const int NormalizedString = 24;
    public const int Token = 25;
    public const int Language = 26;
    public const int NMTOKEN = 27;
    public const int Name = 28;
    public const int NCName = 29;
    public const int ID = 30;
    public const int IDREF = 31;
    public const int ENTITY = 32;

    // Derived from xs:decimal.
    public const int Integer = 33;
    public const int NonPositiveInteger = 34;
    public const int NegativeInteger = 35;
    public const int Long = 36;
    public const int Int = 37;
    public const int Short = 38;
    public const int Byte = 39;
    public const int NonNegativeInteger = 40;
    public const int UnsignedLong = 41;
    public const int UnsignedInt = 42;
    public const int UnsignedShort = 43;
    public const int UnsignedByte = 44;
    public const int PositiveInteger = 45;

    // Other derived atomic types (XDM 1.0 §2.6.2; XSD 1.1 Part 2 §3.4.26-28).
    public const int YearMonthDuration = 46;
    public const int DayTimeDuration = 47;
    public const int DateTimeStamp = 48;

    // List and special types.
    public const int NMTOKENS = 49;
    public const int IDREFS = 50;
    public const int ENTITIES = 51;
    public const int Error = 52;

    /// <summary>One more than the largest built-in code.</summary>
    public const int BuiltInCount = 53;

    /// <summary>The first code given to a user-defined type.</summary>
    public const int FirstUserCode = 1024;
}

/// <summary>
/// The built-in schema types of XSD 1.1 Part 2 §3 and XDM 1.0 §2.6, created once per process.
/// Their name codes come from <see cref="NamePool.Shared"/>.
/// </summary>
internal static class BuiltInTypes
{
    private static readonly SchemaType[] ByCode = new SchemaType[TypeCodes.BuiltInCount];
    private static readonly Dictionary<string, SchemaType> ByLocalName = new(StringComparer.Ordinal);

    public static readonly ComplexSchemaType AnyType = Add(new ComplexSchemaType(TypeCodes.AnyType, XsName("anyType"), null));
    public static readonly SimpleSchemaType AnySimpleType = Add(new SimpleSchemaType(TypeCodes.AnySimpleType, XsName("anySimpleType"), AnyType, TypeVariety.AnySimple));
    public static readonly AtomicType AnyAtomicType = Add(Primitive(TypeCodes.AnyAtomicType, "anyAtomicType", AnySimpleType, WhitespaceFacet.Preserve, isAbstract: true));
    public static readonly ComplexSchemaType Untyped = Add(new ComplexSchemaType(TypeCodes.Untyped, XsName("untyped"), AnyType));
    public static readonly AtomicType UntypedAtomic = Add(Primitive(TypeCodes.UntypedAtomic, "untypedAtomic", AnyAtomicType, WhitespaceFacet.Preserve));

    public static readonly AtomicType String = Add(Primitive(TypeCodes.String, "string", AnyAtomicType, WhitespaceFacet.Preserve));
    public static readonly AtomicType Boolean = Add(Primitive(TypeCodes.Boolean, "boolean", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Decimal = Add(Primitive(TypeCodes.Decimal, "decimal", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Float = Add(Primitive(TypeCodes.Float, "float", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Double = Add(Primitive(TypeCodes.Double, "double", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Duration = Add(Primitive(TypeCodes.Duration, "duration", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType DateTime = Add(Primitive(TypeCodes.DateTime, "dateTime", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Time = Add(Primitive(TypeCodes.Time, "time", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Date = Add(Primitive(TypeCodes.Date, "date", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType GYearMonth = Add(Primitive(TypeCodes.GYearMonth, "gYearMonth", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType GYear = Add(Primitive(TypeCodes.GYear, "gYear", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType GMonthDay = Add(Primitive(TypeCodes.GMonthDay, "gMonthDay", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType GDay = Add(Primitive(TypeCodes.GDay, "gDay", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType GMonth = Add(Primitive(TypeCodes.GMonth, "gMonth", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType HexBinary = Add(Primitive(TypeCodes.HexBinary, "hexBinary", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Base64Binary = Add(Primitive(TypeCodes.Base64Binary, "base64Binary", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType AnyURI = Add(Primitive(TypeCodes.AnyURI, "anyURI", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType QName = Add(Primitive(TypeCodes.QName, "QName", AnyAtomicType, WhitespaceFacet.Collapse));
    public static readonly AtomicType Notation = Add(Primitive(TypeCodes.Notation, "NOTATION", AnyAtomicType, WhitespaceFacet.Collapse, isAbstract: true));

    public static readonly AtomicType NormalizedString = Add(Derived(TypeCodes.NormalizedString, "normalizedString", String, WhitespaceFacet.Replace));
    public static readonly AtomicType Token = Add(Derived(TypeCodes.Token, "token", NormalizedString, WhitespaceFacet.Collapse));
    public static readonly AtomicType Language = Add(Derived(TypeCodes.Language, "language", Token, WhitespaceFacet.Collapse, BuiltInConstraint.Language));
    public static readonly AtomicType NMTOKEN = Add(Derived(TypeCodes.NMTOKEN, "NMTOKEN", Token, WhitespaceFacet.Collapse, BuiltInConstraint.Nmtoken));
    public static readonly AtomicType Name = Add(Derived(TypeCodes.Name, "Name", Token, WhitespaceFacet.Collapse, BuiltInConstraint.Name));
    public static readonly AtomicType NCName = Add(Derived(TypeCodes.NCName, "NCName", Name, WhitespaceFacet.Collapse, BuiltInConstraint.NCName));
    public static readonly AtomicType ID = Add(Derived(TypeCodes.ID, "ID", NCName, WhitespaceFacet.Collapse, BuiltInConstraint.NCName));
    public static readonly AtomicType IDREF = Add(Derived(TypeCodes.IDREF, "IDREF", NCName, WhitespaceFacet.Collapse, BuiltInConstraint.NCName));
    public static readonly AtomicType ENTITY = Add(Derived(TypeCodes.ENTITY, "ENTITY", NCName, WhitespaceFacet.Collapse, BuiltInConstraint.NCName));

    public static readonly AtomicType Integer = Add(new AtomicType(TypeCodes.Integer, XsName("integer"), Decimal, isPrimitive: false, isCastPrimitive: true, WhitespaceFacet.Collapse));
    public static readonly AtomicType NonPositiveInteger = Add(Range(TypeCodes.NonPositiveInteger, "nonPositiveInteger", Integer, null, 0));
    public static readonly AtomicType NegativeInteger = Add(Range(TypeCodes.NegativeInteger, "negativeInteger", NonPositiveInteger, null, -1));
    public static readonly AtomicType Long = Add(Range(TypeCodes.Long, "long", Integer, long.MinValue, long.MaxValue));
    public static readonly AtomicType Int = Add(Range(TypeCodes.Int, "int", Long, int.MinValue, int.MaxValue));
    public static readonly AtomicType Short = Add(Range(TypeCodes.Short, "short", Int, short.MinValue, short.MaxValue));
    public static readonly AtomicType Byte = Add(Range(TypeCodes.Byte, "byte", Short, sbyte.MinValue, sbyte.MaxValue));
    public static readonly AtomicType NonNegativeInteger = Add(Range(TypeCodes.NonNegativeInteger, "nonNegativeInteger", Integer, 0, null));
    public static readonly AtomicType UnsignedLong = Add(Range(TypeCodes.UnsignedLong, "unsignedLong", NonNegativeInteger, 0, ulong.MaxValue));
    public static readonly AtomicType UnsignedInt = Add(Range(TypeCodes.UnsignedInt, "unsignedInt", UnsignedLong, 0, uint.MaxValue));
    public static readonly AtomicType UnsignedShort = Add(Range(TypeCodes.UnsignedShort, "unsignedShort", UnsignedInt, 0, ushort.MaxValue));
    public static readonly AtomicType UnsignedByte = Add(Range(TypeCodes.UnsignedByte, "unsignedByte", UnsignedShort, 0, byte.MaxValue));
    public static readonly AtomicType PositiveInteger = Add(Range(TypeCodes.PositiveInteger, "positiveInteger", NonNegativeInteger, 1, null));

    public static readonly AtomicType YearMonthDuration = Add(new AtomicType(TypeCodes.YearMonthDuration, XsName("yearMonthDuration"), Duration, isPrimitive: false, isCastPrimitive: true, WhitespaceFacet.Collapse));
    public static readonly AtomicType DayTimeDuration = Add(new AtomicType(TypeCodes.DayTimeDuration, XsName("dayTimeDuration"), Duration, isPrimitive: false, isCastPrimitive: true, WhitespaceFacet.Collapse));
    public static readonly AtomicType DateTimeStamp = Add(Derived(TypeCodes.DateTimeStamp, "dateTimeStamp", DateTime, WhitespaceFacet.Collapse, BuiltInConstraint.TimezoneRequired));

    public static readonly ListSchemaType NMTOKENS = Add(new ListSchemaType(TypeCodes.NMTOKENS, XsName("NMTOKENS"), AnySimpleType, NMTOKEN));
    public static readonly ListSchemaType IDREFS = Add(new ListSchemaType(TypeCodes.IDREFS, XsName("IDREFS"), AnySimpleType, IDREF));
    public static readonly ListSchemaType ENTITIES = Add(new ListSchemaType(TypeCodes.ENTITIES, XsName("ENTITIES"), AnySimpleType, ENTITY));

    /// <summary><c>xs:error</c>, the union with no member types (XSD 1.1 Part 2 §3.16.7.3).</summary>
    public static readonly SimpleSchemaType Error = Add(new SimpleSchemaType(TypeCodes.Error, XsName("error"), AnySimpleType, TypeVariety.Union));

    /// <summary>Returns the built-in type with code <paramref name="code"/>.</summary>
    public static SchemaType Get(int code) => ByCode[code];

    /// <summary>Returns every built-in type, in code order.</summary>
    public static IReadOnlyList<SchemaType> All => ByCode;

    /// <summary>Looks up a built-in type by its local name in the XML Schema namespace.</summary>
    public static bool TryGetByLocalName(string localName, out SchemaType type) =>
        ByLocalName.TryGetValue(localName, out type!);

    private static int XsName(string local) => NamePool.Shared.Allocate(NamespaceUris.Xs, local);

    private static AtomicType Primitive(int code, string local, SchemaType baseType, WhitespaceFacet ws, bool isAbstract = false) =>
        new(code, XsName(local), baseType, isPrimitive: true, isCastPrimitive: true, ws, isAbstract);

    private static AtomicType Derived(int code, string local, AtomicType baseType, WhitespaceFacet ws, BuiltInConstraint constraint = BuiltInConstraint.None) =>
        new(code, XsName(local), baseType, isPrimitive: false, isCastPrimitive: false, ws, constraint: constraint);

    private static AtomicType Range(int code, string local, AtomicType baseType, BigInteger? min, BigInteger? max) =>
        new(code, XsName(local), baseType, isPrimitive: false, isCastPrimitive: false, WhitespaceFacet.Collapse, constraint: BuiltInConstraint.IntegerRange, minInclusive: min, maxInclusive: max);

    private static T Add<T>(T type)
        where T : SchemaType
    {
        ByCode[type.Code] = type;
        ByLocalName.Add(NamePool.Shared.GetLocalName(type.NameCode), type);
        return type;
    }
}
