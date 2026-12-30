using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// Lax validation of an element that has neither a declaration nor <c>xsi:type</c> (XQuery 1.0 §3.13, which requires the recursive checking
/// of its children and attributes). Each outermost element below it that a schema declares, or that names a type, is validated on its own; one
/// that is not valid is left as <c>xs:anyType</c> and raises nothing, as the validity of the element above it is notKnown whatever it holds.
/// </summary>
internal sealed class LaxAssessment
{
    private readonly IReadOnlyList<IImportedSchema> _schemas;
    private readonly Func<IImportedSchema, NodeItem, NodeItem?> _byXsiType;
    private TreeBuilder _builder = null!;

    // One tree resolves its user type codes through one registry, and each schema set numbers its types on its own.
    private TypeRegistry? _types;

    public LaxAssessment(IReadOnlyList<IImportedSchema> schemas, Func<IImportedSchema, NodeItem, NodeItem?> byXsiType)
    {
        _schemas = schemas;
        _byXsiType = byXsiType;
    }

    /// <summary>A copy of an element or document node with the types that assessment gives its content.</summary>
    public NodeItem Assess(NodeItem node)
    {
        TinyTree tree = node.Tree;
        int start = node.Index;
        int end = tree.SubtreeEnd(start);
        string? baseUri = node.Parent is { } parent ? StandardFunctions.NodeBaseUri(parent) : tree.DocumentUri;
        _builder = new TreeBuilder(fragment: node.NodeKind != NodeKind.Document, baseUri) { HasNoDocumentUri = true };

        // Open elements, innermost last; iterative, so the depth of the data does not reach the stack.
        var depths = new Stack<int>();
        int skippedEnd = start;
        for (int i = start; i < end; i++)
        {
            int depth = tree.Depth(i);
            while (depths.Count > 0 && depths.Peek() >= depth)
            {
                _builder.EndElement();
                depths.Pop();
            }

            switch (tree.Kind(i))
            {
                case NodeKind.Document:
                    _builder.StartDocument(tree.DocumentUri);
                    break;
                case NodeKind.Element:
                    // The element itself has no declaration and no xsi:type; below an element that is not valid nothing more is assessed.
                    bool assess = i != start && i >= skippedEnd && !(node.NodeKind == NodeKind.Document && depth == tree.Depth(start) + 1);
                    if (assess)
                    {
                        NodeItem? validated = Validate(NodeItem.ForTreeNode(tree, i), out bool invalid);
                        if (validated is not null)
                        {
                            TreeReplay.Replay(validated, _builder);
                            i = tree.SubtreeEnd(i) - 1;
                            break;
                        }

                        if (invalid)
                        {
                            skippedEnd = tree.SubtreeEnd(i);
                        }
                    }

                    CopyElement(tree, i, inheritNamespaces: i == start, typeAttributes: i >= skippedEnd || i == start);
                    depths.Push(depth);
                    break;
                case NodeKind.Text:
                    _builder.Text(tree.Content(i));
                    break;
                case NodeKind.Comment:
                    _builder.Comment(tree.Content(i).ToString());
                    break;
                case NodeKind.ProcessingInstruction:
                    _builder.ProcessingInstruction(NamePool.Shared.GetLocalName(tree.NameCode(i)), tree.Content(i).ToString());
                    break;
            }
        }

        while (depths.Count > 0)
        {
            _builder.EndElement();
            depths.Pop();
        }

        if (node.NodeKind == NodeKind.Document)
        {
            _builder.EndDocument();
        }

        return NodeItem.Root(_builder.Build());
    }

    private NodeItem? Validate(NodeItem element, out bool invalid)
    {
        invalid = false;
        try
        {
            NodeItem? validated = null;
            for (int s = 0; s < _schemas.Count && validated is null; s++)
            {
                validated = _schemas[s].Validate(element);
            }

            for (int s = 0; s < _schemas.Count && validated is null; s++)
            {
                validated = _byXsiType(_schemas[s], element);
            }

            if (validated?.Tree.Annotations?.Types is { } types)
            {
                if (_types is not null && !ReferenceEquals(_types, types))
                {
                    return null;
                }

                _types = types;
            }

            return validated;
        }
        catch (XmlZoatException e) when (e.ErrorCode.LocalName == "XQDY0027")
        {
            invalid = true;
            return null;
        }
    }

    private void CopyElement(TinyTree tree, int element, bool inheritNamespaces, bool typeAttributes)
    {
        _builder.StartElement(tree.NameCode(element), tree.Prefix(element), TypeCodes.AnyType);
        if (inheritNamespaces)
        {
            var ancestors = new Stack<int>();
            for (int p = tree.Parent(element); p >= 0; p = tree.Parent(p))
            {
                ancestors.Push(p);
            }

            foreach (int ancestor in ancestors)
            {
                Bindings(tree, ancestor);
            }
        }

        Bindings(tree, element);
        IndexRange attributes = tree.Attributes(element);
        for (int a = attributes.First; a < attributes.End; a++)
        {
            Attribute(tree, element, a, typeAttributes);
        }
    }

    private void Bindings(TinyTree tree, int element)
    {
        IndexRange bindings = tree.NamespaceBindings(element);
        for (int n = bindings.First; n < bindings.End; n++)
        {
            _builder.Namespace(tree.NsPrefix[n], tree.NsUri[n]);
        }
    }

    /// <summary>An attribute with the type of its global declaration if it has one and its value is valid, and xs:untypedAtomic otherwise.</summary>
    private void Attribute(TinyTree tree, int element, int a, bool typed)
    {
        NamePool pool = NamePool.Shared;
        int name = tree.AttName[a];
        string value = tree.AttValue[a];
        AttributeAnnotation? annotation = null;
        for (int s = 0; typed && s < _schemas.Count && annotation is null; s++)
        {
            annotation = _schemas[s].AnnotateAttributeByDeclaration(pool.GetNamespaceUri(name), pool.GetLocalName(name), value, prefix => Lookup(tree, element, prefix));
        }

        if (annotation is { Error: null } && annotation.Types is { } types && (_types is null || ReferenceEquals(_types, types)))
        {
            _types = types;
            _builder.UseTypes(types);
            _builder.Attribute(name, tree.Prefixes[tree.AttPrefix[a]], value, annotation.TypeCode);
            if (annotation.Values is { } values)
            {
                _builder.AttributeTypedValue(values);
            }

            return;
        }

        _builder.Attribute(name, tree.Prefixes[tree.AttPrefix[a]], value, TypeCodes.UntypedAtomic);
    }

    private static string? Lookup(TinyTree tree, int element, string prefix)
    {
        for (int e = element; e >= 0; e = tree.Parent(e))
        {
            IndexRange bindings = tree.NamespaceBindings(e);
            for (int n = bindings.First; n < bindings.End; n++)
            {
                if (tree.NsPrefix[n] == prefix)
                {
                    return tree.NsUri[n];
                }
            }
        }

        return prefix == "xml" ? NamespaceUris.Xml : null;
    }
}
