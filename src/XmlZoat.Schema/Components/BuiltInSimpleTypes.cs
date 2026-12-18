using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Schema.Components;

/// <summary>The built-in simple types as schema components, wrapping the Core types (XSD 1.1 Part 2 §3).</summary>
internal static class BuiltInSimpleTypes
{
    private static readonly object Gate = new();
    private static readonly Dictionary<int, SimpleTypeDefinition> ByCode = new();

    /// <summary><c>xs:anySimpleType</c>.</summary>
    public static SimpleTypeDefinition AnySimpleType => Wrap(BuiltInTypes.AnySimpleType);

    /// <summary>Looks up a built-in simple type of the XML Schema namespace as <paramref name="version"/> defines them.</summary>
    public static bool TryGet(string localName, XsdVersion version, out SimpleTypeDefinition? type)
    {
        type = null;
        if (!BuiltInTypes.TryGetByLocalName(localName, out SchemaType core) || !core.IsSimple || core.Variety == TypeVariety.Complex)
        {
            return false;
        }

        switch (core.Code)
        {
            case TypeCodes.UntypedAtomic:
                return false;
            case TypeCodes.AnyAtomicType:
            case TypeCodes.Error:
            case TypeCodes.YearMonthDuration:
            case TypeCodes.DayTimeDuration:
            case TypeCodes.DateTimeStamp:
                if (version == XsdVersion.Xsd10)
                {
                    return false;
                }

                break;
        }

        type = Wrap(core);
        return true;
    }

    /// <summary>Whether <paramref name="localName"/> names <c>xs:anyType</c>, a complex type this slice does not model.</summary>
    public static bool IsComplexBuiltIn(string localName) => BuiltInTypes.TryGetByLocalName(localName, out SchemaType core) && core.Variety == TypeVariety.Complex;

    private static SimpleTypeDefinition Wrap(SchemaType core)
    {
        lock (Gate)
        {
            return WrapLocked(core);
        }
    }

    private static SimpleTypeDefinition WrapLocked(SchemaType core)
    {
        if (ByCode.TryGetValue(core.Code, out SimpleTypeDefinition? existing))
        {
            return existing;
        }

        string name = NamePool.Shared.GetLocalName(core.NameCode);
        SimpleTypeDefinition? baseDef;
        if (core.Code == TypeCodes.AnySimpleType)
        {
            baseDef = null;
        }
        else if (core.Code == TypeCodes.AnyAtomicType || core.BaseType is null || core.BaseType.Variety == TypeVariety.Complex)
        {
            baseDef = WrapLocked(BuiltInTypes.AnySimpleType);
        }
        else if (core.BaseType.Code == TypeCodes.AnyAtomicType)
        {
            // A primitive type's base in XSD is xs:anySimpleType; xs:anyAtomicType (XSD 1.1) sits between them.
            baseDef = WrapLocked(BuiltInTypes.AnyAtomicType);
        }
        else
        {
            baseDef = WrapLocked(core.BaseType);
        }

        var def = SimpleTypeDefinition.CreateBuiltIn(core, baseDef, name);
        ByCode[core.Code] = def;
        SimpleTypeDefinition? primitive = null;
        SimpleTypeDefinition? item = null;
        if (core is AtomicType atomic && core.Code != TypeCodes.AnyAtomicType)
        {
            primitive = atomic.PrimitiveType.Code == core.Code ? def : WrapLocked(atomic.PrimitiveType);
            def.Facets.WhiteSpace = atomic.Whitespace;
            if (atomic.Constraint == BuiltInConstraint.TimezoneRequired)
            {
                def.Facets.ExplicitTimezone = "required";
            }

            if (atomic.Constraint == BuiltInConstraint.IntegerRange || core.Code == TypeCodes.Integer)
            {
                def.Facets.FractionDigits = 0;
                def.Facets.Fixed.Add("fractionDigits");
                if (atomic.MinInclusive is { } min)
                {
                    def.Facets.MinInclusive = Integer(min);
                }

                if (atomic.MaxInclusive is { } max)
                {
                    def.Facets.MaxInclusive = Integer(max);
                }
            }
        }
        else if (core is ListSchemaType list)
        {
            item = WrapLocked(list.ItemType);
            def.Facets.WhiteSpace = WhitespaceFacet.Collapse;
            if (core.Code != TypeCodes.Error)
            {
                def.Facets.MinLength = 1;
            }
        }

        def.LinkBuiltIn(primitive, item);
        return def;
    }

    private static AtomicValue? Integer(BigInteger value) =>
        AtomicCaster.TryCastString(value.ToString(CultureInfo.InvariantCulture), BuiltInTypes.Integer, fromUntyped: true, CastContext.Default, out AtomicValue? v, out _) ? v : null;
}
