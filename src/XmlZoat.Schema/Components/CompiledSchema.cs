using System;
using System.Collections.Generic;

namespace XmlZoat.Schema.Components;

/// <summary>The components of a checked schema that instance validation needs.</summary>
internal sealed class CompiledSchema
{
    private readonly Dictionary<string, ElementDeclaration> _elements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AttributeDeclaration> _attributes = new(StringComparer.Ordinal);

    public void Add(AttributeDeclaration attribute) => _attributes[Key(attribute.TargetNamespace, attribute.Name)] = attribute;

    public AttributeDeclaration? FindAttribute(string ns, string local) => _attributes.TryGetValue(Key(ns, local), out AttributeDeclaration? a) ? a : null;

    public void Add(ElementDeclaration element) => _elements[Key(element.TargetNamespace, element.Name)] = element;

    public ElementDeclaration? FindElement(string ns, string local) => _elements.TryGetValue(Key(ns, local), out ElementDeclaration? e) ? e : null;

    /// <summary>The expanded-name key used by every symbol table: <c>{namespace}local</c>.</summary>
    public static string Key(string ns, string local) => "{" + ns + "}" + local;
}
