using System;
using System.Collections.Generic;
using System.Xml.Linq;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.Schema.Validation;

/// <summary>The outcome of validating a document and keeping the types it was given: the verdict, and the tree when the document is valid.</summary>
internal sealed class AnnotatedValidation
{
    public AnnotatedValidation(ValidationResult result, NodeItem? document)
    {
        Result = result;
        Document = document;
    }

    public ValidationResult Result { get; }

    /// <summary>The document as a tree whose nodes carry their type annotations; null unless <see cref="Result"/> is valid.</summary>
    public NodeItem? Document { get; }
}

/// <summary>The typed values the validator computed for the nodes of a validated document (XDM 1.0 §5.15).</summary>
internal interface ITypedValues
{
    /// <summary>The typed value of <paramref name="element"/>: its atoms, none for a nilled element or empty content; null when it atomizes as untyped text. <paramref name="elementOnly"/> is set for element-only content, which has no typed value.</summary>
    AtomicValue[]? ForElement(XElement element, out bool elementOnly);

    /// <summary>The typed value of <paramref name="attribute"/>, or null when it atomizes as untyped text.</summary>
    AtomicValue[]? ForAttribute(XAttribute attribute);

    /// <summary>The attributes <paramref name="element"/> does not write and the schema supplies by a default or fixed value, or null when there are none.</summary>
    IReadOnlyList<DefaultedValue>? DefaultsOf(XElement element);
}

/// <summary>An attribute a schema supplies (XSD 1.1 Part 1 §3.4.5.1, default and fixed values).</summary>
internal sealed class DefaultedValue
{
    public DefaultedValue(XName name, string value, int typeCode, AtomicValue[]? typedValue)
    {
        Name = name;
        Value = value;
        TypeCode = typeCode;
        TypedValue = typedValue;
    }

    public XName Name { get; }

    public string Value { get; }

    public int TypeCode { get; }

    public AtomicValue[]? TypedValue { get; }
}

/// <summary>
/// A prefix an element undeclares. An <see cref="XElement"/> cannot hold <c>xmlns:p=""</c>, which the data model allows, so the validating sink
/// notes it on the element and the annotated tree undeclares it again.
/// </summary>
internal sealed class UndeclaredPrefix(string prefix)
{
    public string Prefix { get; } = prefix;
}

/// <summary>
/// Builds the tree of a validated document with the type annotations the validator assigned. An element carries the code of its type
/// (xs:anyType when the validator did not assess it), an attribute the code of its simple type (xs:untypedAtomic when it was not assessed),
/// and an element with <c>xsi:nil</c> true is nilled. The type codes come from the schema's own registry, which the tree keeps.
/// </summary>
internal static class AnnotatedTree
{
    public static NodeItem Build(
        XDocument document,
        TypeRegistry types,
        IReadOnlyDictionary<XElement, int> elementCodes,
        IReadOnlyDictionary<XAttribute, int> attributeCodes,
        ISet<XElement> nilled,
        ITypedValues? typedValues = null,
        string? baseUri = null)
    {
        baseUri ??= string.IsNullOrEmpty(document.BaseUri) ? null : document.BaseUri;
        var builder = new TreeBuilder(fragment: false, baseUri);
        builder.UseTypes(types);
        builder.StartDocument(baseUri);
        XNode? next = document.FirstNode;
        XContainer current = document;
        var elementOnlyElements = new HashSet<XElement>();
        while (true)
        {
            if (next is null)
            {
                if (ReferenceEquals(current, document))
                {
                    break;
                }

                builder.EndElement();
                next = current.NextNode;
                XContainer? up = current.Parent;
                current = up ?? document;
                continue;
            }

            switch (next)
            {
                case XElement element:
                    StartElement(builder, element, elementCodes, attributeCodes, nilled, typedValues, elementOnlyElements);
                    current = element;
                    next = element.FirstNode;
                    continue;
                case XText text:
                    // The whitespace between the children of an element with element-only content is not in the tree (inferred from the suite, not read from the specification).
                    if (!(text.Parent is { } textParent && elementOnlyElements.Contains(textParent) && IsWhitespace(text.Value)))
                    {
                        builder.Text(text.Value.AsSpan());
                    }

                    break;
                case XComment comment:
                    builder.Comment(comment.Value);
                    break;
                case XProcessingInstruction instruction:
                    builder.ProcessingInstruction(instruction.Target, instruction.Data);
                    break;
            }

            next = next.NextNode;
        }

        builder.EndDocument();
        return NodeItem.Root(builder.Build());
    }

    /// <summary>
    /// The is-id and is-idrefs properties a typed value gives (XDM 1.0 §6.2.4 and §6.3.4, mapping of is-id and is-idrefs): the type annotation does not say them for a
    /// list or a union, whose values carry the types of the members that validated them.
    /// </summary>
    private static IdProperties IdPropertiesOf(AtomicValue[] values)
    {
        foreach (AtomicValue value in values)
        {
            if (value.Type.IsSameOrDerivedFrom(BuiltInTypes.IDREF))
            {
                return IdProperties.IdRef;
            }
        }

        return values.Length == 1 && values[0].Type.IsSameOrDerivedFrom(BuiltInTypes.ID) ? IdProperties.Id : IdProperties.None;
    }

    private static bool IsWhitespace(string value)
    {
        foreach (char c in value)
        {
            if (c is not (' ' or '\t' or '\r' or '\n'))
            {
                return false;
            }
        }

        return true;
    }

    private static void StartElement(
        TreeBuilder builder, XElement element, IReadOnlyDictionary<XElement, int> elementCodes, IReadOnlyDictionary<XAttribute, int> attributeCodes, ISet<XElement> nilled, ITypedValues? typedValues, HashSet<XElement> elementOnlyElements)
    {
        string prefix = element.GetPrefixOfNamespace(element.Name.Namespace) ?? string.Empty;
        int code = elementCodes.TryGetValue(element, out int known) ? known : TypeCodes.AnyType;
        builder.StartElement(NamePool.Shared.Allocate(element.Name.NamespaceName, element.Name.LocalName), prefix, code);
        if (nilled.Contains(element))
        {
            builder.Nilled();
        }

        if (typedValues is not null)
        {
            if (typedValues.ForElement(element, out bool elementOnly) is { } elementValue)
            {
                // Given before the typed value: ID properties follow StartElement directly.
                if (IdPropertiesOf(elementValue) is not IdProperties.None and var elementIds)
                {
                    builder.ElementIdProperties(elementIds);
                }

                builder.TypedValue(elementValue);
            }
            else if (elementOnly)
            {
                builder.ElementOnlyContent();
                elementOnlyElements.Add(element);
            }
        }

        foreach (XAttribute a in element.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                builder.Namespace(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName, a.Value);
            }
        }

        foreach (UndeclaredPrefix undeclared in element.Annotations<UndeclaredPrefix>())
        {
            builder.Namespace(undeclared.Prefix, string.Empty);
        }

        // A supplied attribute in a namespace the element does not bind needs a declaration, which goes before the attributes.
        IReadOnlyList<DefaultedValue>? defaults = typedValues?.DefaultsOf(element);
        var defaultPrefixes = new Dictionary<XNamespace, string>();
        if (defaults is not null)
        {
            foreach (DefaultedValue d in defaults)
            {
                XNamespace ns = d.Name.Namespace;
                if (ns == XNamespace.None || defaultPrefixes.ContainsKey(ns))
                {
                    continue;
                }

                string? bound = ns == XNamespace.Xml ? "xml" : element.GetPrefixOfNamespace(ns);
                if (bound is null)
                {
                    int n = 0;
                    do
                    {
                        bound = "ns" + (n++).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    while (element.GetNamespaceOfPrefix(bound) is not null || defaultPrefixes.ContainsValue(bound));

                    builder.Namespace(bound, ns.NamespaceName);
                }

                defaultPrefixes[ns] = bound;
            }
        }

        foreach (XAttribute a in element.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                continue;
            }

            string attributePrefix = a.Name.Namespace == XNamespace.None ? string.Empty : element.GetPrefixOfNamespace(a.Name.Namespace) ?? string.Empty;
            int attributeCode = attributeCodes.TryGetValue(a, out int typed) ? typed : TypeCodes.UntypedAtomic;
            builder.Attribute(NamePool.Shared.Allocate(a.Name.NamespaceName, a.Name.LocalName), attributePrefix, a.Value, attributeCode);
            if (typedValues?.ForAttribute(a) is { } attributeValue)
            {
                builder.AttributeTypedValue(attributeValue);
                if (IdPropertiesOf(attributeValue) is not IdProperties.None and var attributeIds)
                {
                    builder.AttributeIdProperties(attributeIds);
                }
            }
        }

        if (defaults is not null)
        {
            foreach (DefaultedValue d in defaults)
            {
                string defaultPrefix = d.Name.Namespace == XNamespace.None ? string.Empty : defaultPrefixes[d.Name.Namespace];
                builder.Attribute(NamePool.Shared.Allocate(d.Name.NamespaceName, d.Name.LocalName), defaultPrefix, d.Value, d.TypeCode);
                if (d.TypedValue is { } supplied)
                {
                    builder.AttributeTypedValue(supplied);
                }
            }
        }
    }
}
