using System;
using System.Collections.Generic;
using System.Xml.Linq;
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
        ISet<XElement> nilled)
    {
        var builder = new TreeBuilder(fragment: false, baseUri: string.IsNullOrEmpty(document.BaseUri) ? null : document.BaseUri);
        builder.UseTypes(types);
        builder.StartDocument(string.IsNullOrEmpty(document.BaseUri) ? null : document.BaseUri);
        XNode? next = document.FirstNode;
        XContainer current = document;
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
                    StartElement(builder, element, elementCodes, attributeCodes, nilled);
                    current = element;
                    next = element.FirstNode;
                    continue;
                case XText text:
                    builder.Text(text.Value.AsSpan());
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

    private static void StartElement(
        TreeBuilder builder, XElement element, IReadOnlyDictionary<XElement, int> elementCodes, IReadOnlyDictionary<XAttribute, int> attributeCodes, ISet<XElement> nilled)
    {
        string prefix = element.GetPrefixOfNamespace(element.Name.Namespace) ?? string.Empty;
        int code = elementCodes.TryGetValue(element, out int known) ? known : TypeCodes.AnyType;
        builder.StartElement(NamePool.Shared.Allocate(element.Name.NamespaceName, element.Name.LocalName), prefix, code);
        if (nilled.Contains(element))
        {
            builder.Nilled();
        }

        foreach (XAttribute a in element.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                builder.Namespace(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName, a.Value);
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
        }
    }
}
