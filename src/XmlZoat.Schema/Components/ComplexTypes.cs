using System.Collections.Generic;

namespace XmlZoat.Schema.Components;

/// <summary>What a complex type allows as content (XSD 1.1 Part 1 §3.4.1, {content type}).</summary>
internal enum ContentKind : byte
{
    /// <summary>No children and no character data.</summary>
    Empty,

    /// <summary>A simple type (<c>xs:simpleContent</c>).</summary>
    Simple,

    /// <summary>Element children only; whitespace between them.</summary>
    ElementOnly,

    /// <summary>Element children and character data.</summary>
    Mixed,
}

internal enum Compositor : byte
{
    Sequence,
    Choice,
    All,
}

internal enum AttributeUseKind : byte
{
    Optional,
    Required,
    Prohibited,
}

/// <summary>The term of a particle: an element declaration or a model group.</summary>
internal abstract class Term
{
}

/// <summary>A particle (XSD 1.1 Part 1 §3.9): a term with an occurrence range.</summary>
internal sealed class Particle
{
    /// <summary>The value of <c>maxOccurs="unbounded"</c>.</summary>
    public const int Unbounded = int.MaxValue;

    public Particle(int min, int max, Term term)
    {
        Min = min;
        Max = max;
        Term = term;
    }

    public int Min { get; }

    public int Max { get; }

    public Term Term { get; }
}

/// <summary>A model group (XSD 1.1 Part 1 §3.8): a compositor over particles.</summary>
internal sealed class ModelGroup : Term
{
    public ModelGroup(Compositor compositor)
    {
        Compositor = compositor;
    }

    public Compositor Compositor { get; }

    public List<Particle> Particles { get; } = new();
}

/// <summary>An attribute declaration (XSD 1.1 Part 1 §3.2).</summary>
internal sealed class AttributeDeclaration
{
    /// <summary>Whether descendant elements inherit the attribute for type alternative tests and assertions (XSD 1.1 Part 1 §3.2.1 {inheritable}).</summary>
    public bool Inheritable { get; set; }

    public AttributeDeclaration(string name, string targetNamespace, SimpleTypeDefinition type)
    {
        Name = name;
        TargetNamespace = targetNamespace;
        Type = type;
    }

    public string Name { get; }

    public string TargetNamespace { get; }

    public SimpleTypeDefinition Type { get; }

    public string? Default { get; set; }

    public string? Fixed { get; set; }
}

/// <summary>An attribute use (XSD 1.1 Part 1 §3.5).</summary>
internal sealed class AttributeUse
{
    public AttributeUse(AttributeDeclaration declaration, AttributeUseKind kind, string? defaultValue, string? fixedValue)
    {
        Declaration = declaration;
        Kind = kind;
        Default = defaultValue;
        Fixed = fixedValue;
    }

    public AttributeDeclaration Declaration { get; }

    public AttributeUseKind Kind { get; }

    /// <summary>Whether descendants inherit the attribute: the use's own setting wins over the declaration's (XSD 1.1 Part 1 §3.5 {inheritable}).</summary>
    public bool Inheritable { get; init; }

    /// <summary>The use's <c>default</c> if it has one, else the declaration's.</summary>
    public string? Default { get; }

    /// <summary>The use's <c>fixed</c> if it has one, else the declaration's.</summary>
    public string? Fixed { get; }
}

/// <summary>A complex type definition (XSD 1.1 Part 1 §3.4).</summary>
internal sealed class ComplexTypeDefinition
{
    public ComplexTypeDefinition(string? name, string? targetNamespace)
    {
        Name = name;
        TargetNamespace = targetNamespace;
    }

    /// <summary><c>xs:anyType</c>: mixed content of any elements, processed laxly, and any attributes (XSD 1.1 Part 1 §3.4.7).</summary>
    public static ComplexTypeDefinition AnyType { get; } = CreateAnyType();

    private static ComplexTypeDefinition CreateAnyType()
    {
        var type = new ComplexTypeDefinition("anyType", "http://www.w3.org/2001/XMLSchema") { IsAnyType = true, Content = ContentKind.Mixed };
        var sequence = new ModelGroup(Compositor.Sequence);
        sequence.Particles.Add(new Particle(0, Particle.Unbounded, new Wildcard(NamespaceConstraintKind.Any, System.Array.Empty<string>(), ProcessContents.Lax)));
        type.Particle = new Particle(1, 1, sequence);
        type.AttributeWildcard = new Wildcard(NamespaceConstraintKind.Any, System.Array.Empty<string>(), ProcessContents.Lax);
        return type;
    }

    public string? Name { get; }

    public string? TargetNamespace { get; }

    public bool IsAnyType { get; private init; }

    public ContentKind Content { get; set; }

    /// <summary>The open content (XSD 1.1), or null.</summary>
    public OpenContent? Open { get; set; }

    /// <summary>The open content wildcard with the siblings of this type's content model filled in, built on first use (see <see cref="ContentModel.EffectiveOpenWildcard"/>).</summary>
    public Wildcard? EffectiveOpen { get; set; }

    /// <summary>For element-only and mixed content, the content model; null means an empty particle.</summary>
    public Particle? Particle { get; set; }

    /// <summary>For simple content, the simple type of the text.</summary>
    public SimpleTypeDefinition? SimpleContent { get; set; }

    public List<AttributeUse> Attributes { get; } = new();

    /// <summary>The <c>xs:assert</c> tests of this type itself, not those of its base types (XSD 1.1 Part 1 §3.4 {assertions}).</summary>
    public List<SchemaXPath> Assertions { get; } = new();

    /// <summary>The complete attribute wildcard, or null.</summary>
    public Wildcard? AttributeWildcard { get; set; }

    public bool IsAbstract { get; set; }

    /// <summary>The derivation methods this type forbids (<c>final</c>).</summary>
    public DerivationSet Final { get; set; }

    /// <summary>The derivation methods that may not be used to substitute a type derived from this one (<c>block</c>).</summary>
    public DerivationSet Block { get; set; }

    /// <summary>How this type derives from <see cref="Base"/>.</summary>
    public ComplexDerivation DerivedBy { get; set; }

    /// <summary>The base type when derived by extension.</summary>
    public ComplexTypeDefinition? Base { get; set; }

    /// <summary>The compiled content model, built on first use.</summary>
    public ContentModelNode? Model { get; set; }

    /// <summary>For messages.</summary>
    public string DisplayName => Name is null ? "(anonymous complex type)" : TargetNamespace is { Length: > 0 } ? "{" + TargetNamespace + "}" + Name : Name;
}

/// <summary>A top-level or local element declaration (XSD 1.1 Part 1 §3.3).</summary>
internal sealed class ElementDeclaration : Term
{
    public ElementDeclaration(string name, string targetNamespace)
    {
        Name = name;
        TargetNamespace = targetNamespace;
    }

    public string Name { get; }

    /// <summary>The namespace of the element's expanded name (empty for an unqualified local element).</summary>
    public string TargetNamespace { get; }

    /// <summary>The simple type when the element has simple type; null otherwise.</summary>
    public SimpleTypeDefinition? SimpleType { get; set; }

    /// <summary>The complex type when the element has complex type; null otherwise.</summary>
    public ComplexTypeDefinition? ComplexType { get; set; }

    /// <summary>False when the declaration has features the validator does not model yet.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>
    /// True when the declaration names a type or a substitution group head that no schema document declares (XSD 1.0
    /// accepts such a schema, and an element that uses the declaration is invalid; XSD 1.0 Part 1 §5.3).
    /// </summary>
    public bool IsUnresolved { get; set; }

    public string? Default { get; set; }

    public string? Fixed { get; set; }

    public bool IsAbstract { get; set; }

    public bool Nillable { get; set; }

    /// <summary>The identity constraints declared on the element.</summary>
    public List<IdentityConstraint> Constraints { get; } = new();

    /// <summary>The type table of an element with <c>xs:alternative</c> children, in order (XSD 1.1).</summary>
    public List<TypeAlternative> Alternatives { get; } = new();

    /// <summary>The type used when no alternative with a test holds and the table has a default alternative.</summary>
    public TypeAlternative? DefaultAlternative { get; set; }

    /// <summary>The heads of the substitution groups this global element belongs to directly (<c>substitutionGroup</c>).</summary>
    public List<ElementDeclaration> Heads { get; } = new();

    /// <summary>Every element that may stand for this one in a content model, through any chain of heads, honouring <c>block</c>.</summary>
    public List<ElementDeclaration> Members { get; } = new();

    /// <summary>The <c>final</c> tokens of a global element (<c>extension</c>, <c>restriction</c>).</summary>
    public HashSet<string> Final { get; } = new(System.StringComparer.Ordinal);

    /// <summary>Whether an element named <paramref name="local"/> in <paramref name="ns"/> may appear where this declaration is expected.</summary>
    public bool Matches(string ns, string local)
    {
        if (Name == local && TargetNamespace == ns)
        {
            return true;
        }

        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Name == local && Members[i].TargetNamespace == ns)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The <c>block</c> tokens in effect (<c>extension</c>, <c>restriction</c>, <c>substitution</c>).</summary>
    public HashSet<string> Block { get; } = new(System.StringComparer.Ordinal);
}

/// <summary>How a complex type is derived from its base.</summary>
internal enum ComplexDerivation : byte
{
    None,
    Extension,
    Restriction,
}
