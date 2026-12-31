using System;
using System.Collections.Generic;
using System.Globalization;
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
    private readonly CompiledSchema _schema;
    private Dictionary<object, string>? _owners;
    private readonly Dictionary<SimpleTypeDefinition, SchemaType> _simple = new();
    private readonly Dictionary<ComplexTypeDefinition, SchemaType> _complex = new();

    public SchemaTypeCodes(CompiledSchema schema) => _schema = schema;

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

        created.DeclarationKey = OwnerOf(definition);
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

        // A complex type with simple content that is derived from a simple type has that simple type as its base, so it is an xs:decimal if it extends xs:decimal (match-144).
        SchemaType baseType = definition.Base is not null ? ComplexLocked(definition.Base)
            : definition is { Content: ContentKind.Simple, SimpleContent: { } simpleBase } ? SimpleLocked(simpleBase)
            : BuiltInTypes.AnyType;
        int nameCode = NameOf(definition.Name, definition.TargetNamespace);
        ComplexContent content = definition.Content switch
        {
            ContentKind.ElementOnly => ComplexContent.ElementOnly,
            ContentKind.Empty => ComplexContent.Empty,
            ContentKind.Simple => ComplexContent.Simple,
            _ => ComplexContent.Mixed,
        };
        SchemaType created = Registry.Register(code => new ComplexSchemaType(code, nameCode, baseType, content));
        created.DeclarationKey = OwnerOf(definition);
        _complex.Add(definition, created);
        return created;
    }

    private string? OwnerOf(object definition) =>
        (_owners ??= _schema.AnonymousTypeOwners()).TryGetValue(definition, out string? key) ? key : null;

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
            else if (value is DoubleValue d)
            {
                lexical = CanonicalFloating(d.Value.ToString("R", CultureInfo.InvariantCulture), lexical);
            }
            else if (value is FloatValue f)
            {
                lexical = CanonicalFloating(f.Value.ToString("R", CultureInfo.InvariantCulture), lexical);
            }

            // A QName or NOTATION is checked by its expanded name, so the prefix of the value stands for its own namespace.
            INamespaceResolver? namespaces = value is QNameValue name ? new OwnPrefix(name.Prefix, name.NamespaceUri) : null;
            return _validator.Validate(_definition, lexical, namespaces).Outcome != ValidationOutcome.Invalid;
        }
    }

    private sealed class OwnPrefix : INamespaceResolver
    {
        private readonly string _prefix;
        private readonly string _namespace;

        public OwnPrefix(string prefix, string ns)
        {
            _prefix = prefix;
            _namespace = ns;
        }

        public string? LookupNamespace(string prefix) => prefix == _prefix ? _namespace : prefix.Length == 0 ? string.Empty : null;
    }

    /// <summary>The canonical form of an <c>xs:double</c> or <c>xs:float</c>: one digit, a fraction, <c>E</c> and the exponent (for example <c>9.37E1</c>).</summary>
    private static string CanonicalFloating(string shortest, string fallback)
    {
        if (shortest.IndexOf('N') >= 0 || shortest.IndexOf('I') >= 0)
        {
            return fallback;
        }

        bool negative = shortest.StartsWith("-", StringComparison.Ordinal);
        string unsigned = negative ? shortest.Substring(1) : shortest;
        int exponent = 0;
        int e = unsigned.IndexOfAny(new[] { 'E', 'e' });
        if (e >= 0)
        {
            exponent = int.Parse(unsigned.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            unsigned = unsigned.Substring(0, e);
        }

        int point = unsigned.IndexOf('.');
        string digits = point < 0 ? unsigned : unsigned.Remove(point, 1);
        int integerDigits = point < 0 ? unsigned.Length : point;
        int leading = 0;
        while (leading < digits.Length - 1 && digits[leading] == '0')
        {
            leading++;
        }

        digits = digits.Substring(leading).TrimEnd('0');
        if (digits.Length == 0)
        {
            return (negative ? "-" : string.Empty) + "0.0E0";
        }

        exponent += integerDigits - leading - 1;
        string fraction = digits.Length > 1 ? digits.Substring(1) : "0";
        return (negative ? "-" : string.Empty) + digits[0] + "." + fraction + "E" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    private static int NameOf(string? name, string? targetNamespace) =>
        name is null ? -1 : NamePool.Shared.Allocate(targetNamespace ?? string.Empty, name);
}
