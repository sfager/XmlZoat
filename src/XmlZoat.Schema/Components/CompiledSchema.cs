using System;
using System.Collections.Generic;

namespace XmlZoat.Schema.Components;

/// <summary>The components of a checked schema that instance validation needs.</summary>
internal sealed class CompiledSchema
{
    private readonly Dictionary<string, ElementDeclaration> _elements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AttributeDeclaration> _attributes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SimpleTypeDefinition> _simpleTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComplexTypeDefinition> _complexTypes = new(StringComparer.Ordinal);

    private SchemaTypeCodes? _typeCodes;

    /// <summary>The type codes of the types of this schema, created when first asked for.</summary>
    public SchemaTypeCodes TypeCodes
    {
        get
        {
            if (_typeCodes is null)
            {
                System.Threading.Interlocked.CompareExchange(ref _typeCodes, new SchemaTypeCodes(this), null);
            }

            return _typeCodes;
        }
    }

    /// <summary>
    /// For each anonymous type that a global element or attribute declaration has, a key naming that declaration. Where several share one definition
    /// (a substitution group member takes its head's type), the first key in ordinal order, so that every compilation chooses the same one.
    /// </summary>
    public Dictionary<object, string> AnonymousTypeOwners()
    {
        var owners = new Dictionary<object, string>();
        foreach (KeyValuePair<string, ElementDeclaration> e in _elements)
        {
            Own((object?)e.Value.ComplexType ?? e.Value.SimpleType, "element " + e.Key);
        }

        foreach (KeyValuePair<string, AttributeDeclaration> a in _attributes)
        {
            Own(a.Value.Type, "attribute " + a.Key);
        }

        return owners;

        void Own(object? type, string key)
        {
            bool anonymous = type is ComplexTypeDefinition { Name: null } or SimpleTypeDefinition { Name: null, BuiltIn: null };
            if (anonymous && (!owners.TryGetValue(type!, out string? known) || string.CompareOrdinal(key, known) < 0))
            {
                owners[type!] = key;
            }
        }
    }

    /// <summary>Whether any element declares an identity constraint, so the validator must track field types.</summary>
    public bool HasIdentityConstraints { get; set; }

    /// <summary>Whether any attribute declaration is inheritable, so the validator tracks inherited attributes.</summary>
    public bool HasInheritable { get; set; }

    /// <summary>Whether any complex type has an <c>xs:assert</c>, so the validator tracks types and builds trees.</summary>
    public bool HasAssertions { get; set; }

    /// <summary>Whether the schema was assembled with every schema location hint of the instance, so an undeclared name is a real error and not a hint left unread.</summary>
    public bool HintsFollowed { get; set; }

    /// <summary>In XSD 1.0, the namespace that two schema location hints of the instance give different documents for, which makes the instance invalid; null if none.</summary>
    public string? ConflictingHintNamespace { get; set; }

    public void Add(AttributeDeclaration attribute) => _attributes[Key(attribute.TargetNamespace, attribute.Name)] = attribute;

    public AttributeDeclaration? FindAttribute(string ns, string local) => _attributes.TryGetValue(Key(ns, local), out AttributeDeclaration? a) ? a : null;

    public void Add(ElementDeclaration element) => _elements[Key(element.TargetNamespace, element.Name)] = element;

    public ElementDeclaration? FindElement(string ns, string local) => _elements.TryGetValue(Key(ns, local), out ElementDeclaration? e) ? e : null;

    /// <summary>Records a named top-level simple type, which <c>xsi:type</c> may name.</summary>
    public void AddType(string ns, string local, SimpleTypeDefinition type) => _simpleTypes[Key(ns, local)] = type;

    /// <summary>Records a named top-level complex type, which <c>xsi:type</c> may name.</summary>
    public void AddType(string ns, string local, ComplexTypeDefinition type) => _complexTypes[Key(ns, local)] = type;

    public SimpleTypeDefinition? FindSimpleType(string ns, string local) => _simpleTypes.TryGetValue(Key(ns, local), out SimpleTypeDefinition? t) ? t : null;

    public ComplexTypeDefinition? FindComplexType(string ns, string local) => _complexTypes.TryGetValue(Key(ns, local), out ComplexTypeDefinition? t) ? t : null;

    /// <summary>The expanded-name key used by every symbol table: <c>{namespace}local</c>.</summary>
    public static string Key(string ns, string local) => "{" + ns + "}" + local;

    /// <summary>The namespaces the schema has element, attribute or type declarations in; the empty string stands for no namespace.</summary>
    public IReadOnlyCollection<string> TargetNamespaces
    {
        get
        {
            var namespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (IEnumerable<string> keys in new IEnumerable<string>[] { _elements.Keys, _attributes.Keys, _simpleTypes.Keys, _complexTypes.Keys })
            {
                foreach (string key in keys)
                {
                    namespaces.Add(key.Substring(1, key.IndexOf('}') - 1));
                }
            }

            return namespaces;
        }
    }
}
