using System.Collections.Generic;

namespace XmlZoat.Schema.Components;

/// <summary>"Type Derivation OK" (XSD 1.1 Part 1 §3.4.6, Part 2 §3.16.6.3): whether one type may stand in for another.</summary>
internal static class TypeDerivation
{
    /// <summary>
    /// Returns null if the actual type is the declared type or validly derived from it, else the reason it is not.
    /// <paramref name="disallowed"/> holds the blocked derivation methods (<c>extension</c>, <c>restriction</c>); when
    /// <paramref name="useTypeBlock"/> is set, the declared complex type's own <c>block</c> adds to them.
    /// </summary>
    public static string? Check(SimpleTypeDefinition? simple, ComplexTypeDefinition? complex, SimpleTypeDefinition? actualSimple, ComplexTypeDefinition? actualComplex, ICollection<string>? disallowed, bool useTypeBlock)
    {
        if (complex is not null)
        {
            if (complex.IsAnyType)
            {
                // Every complex type derives from xs:anyType, and a type with no explicit base derives from it by restriction. A step that is
                // blocked on the way up blocks the type (suite particlesIg003).
                for (ComplexTypeDefinition? t = actualComplex; t is not null && !t.IsAnyType; t = t.Base)
                {
                    bool viaExtension = t.DerivedBy == ComplexDerivation.Extension;
                    if (disallowed is not null && disallowed.Contains(viaExtension ? "extension" : "restriction"))
                    {
                        return "the derivation of " + t.DisplayName + " is blocked";
                    }
                }

                // Every simple type derives from xs:anyType by restriction, which a blocked restriction forbids.
                return actualSimple is not null && disallowed is not null && disallowed.Contains("restriction")
                    ? "the restriction of xs:anyType is blocked"
                    : null;
            }

            if (actualComplex is null)
            {
                return "a simple type cannot stand for the complex type " + complex.DisplayName;
            }

            for (ComplexTypeDefinition? t = actualComplex; t is not null; t = t.Base)
            {
                if (ReferenceEquals(t, complex))
                {
                    return null;
                }

                if (t.Base is null)
                {
                    break;
                }

                bool extension = t.DerivedBy == ComplexDerivation.Extension;
                bool blocked = disallowed is not null && disallowed.Contains(extension ? "extension" : "restriction");
                if (blocked || (useTypeBlock && (complex.Block & (extension ? DerivationSet.Extension : DerivationSet.Restriction)) != 0))
                {
                    return "the derivation of " + actualComplex.DisplayName + " from " + complex.DisplayName + " is blocked";
                }
            }

            return "the type " + actualComplex.DisplayName + " is not derived from " + complex.DisplayName;
        }

        if (simple is not null && actualComplex is { Content: ContentKind.Simple, SimpleContent: not null } && actualComplex.SimpleContent.IsValidlyDerivedFrom(simple))
        {
            // A complex type with simple content derived from the simple type by extension or restriction may stand for it.
            bool restricted = actualComplex.DerivedBy == ComplexDerivation.Restriction;
            return disallowed is not null && disallowed.Contains(restricted ? "restriction" : "extension")
                ? "the derivation of " + actualComplex.DisplayName + " from the simple type is blocked"
                : null;
        }

        if (simple is not null && actualComplex is { Content: ContentKind.Simple, SimpleContent: null })
        {
            // The simple content was not modelled (a restriction of simple content), so nothing can be said.
            return null;
        }

        if (simple is null || actualSimple is null)
        {
            return "a complex type cannot stand for a simple type";
        }

        if (!actualSimple.IsValidlyDerivedFrom(simple))
        {
            return "the type is not derived from " + (simple.Name ?? "the declared type");
        }

        return disallowed is not null && disallowed.Contains("restriction") && !ReferenceEquals(actualSimple, simple) ? "the restriction of the declared type is blocked" : null;
    }
}
