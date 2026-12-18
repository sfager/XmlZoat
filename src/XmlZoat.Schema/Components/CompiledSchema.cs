using System.Collections.Generic;

namespace XmlZoat.Schema.Components;

/// <summary>A top-level element declaration whose type is a simple type (XSD 1.1 Part 1 §3.3).</summary>
internal sealed class ElementDeclaration
{
    public ElementDeclaration(string name, string targetNamespace, SimpleTypeDefinition? type, bool isSupported)
    {
        Name = name;
        TargetNamespace = targetNamespace;
        Type = type;
        IsSupported = isSupported;
    }

    public string Name { get; }

    /// <summary>The target namespace, or the empty string.</summary>
    public string TargetNamespace { get; }

    /// <summary>The simple type, or null when the element has no simple type (it is <c>xs:anyType</c> or complex).</summary>
    public SimpleTypeDefinition? Type { get; }

    /// <summary>False when the declaration has features the validator does not model yet (nillable, defaults, substitution groups...).</summary>
    public bool IsSupported { get; }
}

/// <summary>The components of a checked schema that instance validation needs.</summary>
internal sealed class CompiledSchema
{
    private readonly Dictionary<string, ElementDeclaration> _elements = new(System.StringComparer.Ordinal);

    public void Add(ElementDeclaration element) => _elements[Key(element.TargetNamespace, element.Name)] = element;

    public ElementDeclaration? FindElement(string ns, string local) => _elements.TryGetValue(Key(ns, local), out ElementDeclaration? e) ? e : null;

    private static string Key(string ns, string local) => "{" + ns + "}" + local;
}
