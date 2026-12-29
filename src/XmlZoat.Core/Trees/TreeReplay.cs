using System;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;

namespace XmlZoat.Core.Trees;

/// <summary>Replays a tree, or a subtree, as events: the way trees are copied and serialized (design.md Section 6).</summary>
internal static class TreeReplay
{
    /// <summary>Sends the events for <paramref name="node"/> and its subtree. A document node produces document events.</summary>
    public static void Replay(NodeItem node, IXdmEventSink sink, bool inheritNamespaces = false, Action? afterRootNamespaces = null)
    {
        if (node.IsAttribute || node.IsNamespace)
        {
            throw new ArgumentException("Attribute and namespace nodes cannot be replayed on their own.", nameof(node));
        }

        TinyTree tree = node.Tree;
        int start = node.Index;
        int end = tree.SubtreeEnd(start);
        var annotationSink = sink as IXdmAnnotationSink;
        if (tree.Types is { } types)
        {
            annotationSink?.UseTypes(types);
        }

        // Open elements, innermost last, so EndElement events are emitted when the depth drops.
        var depths = new int[16];
        int open = 0;
        for (int i = start; i < end; i++)
        {
            int depth = tree.Depth(i);
            while (open > 0 && depths[open - 1] >= depth)
            {
                sink.EndElement();
                open--;
            }

            switch (tree.Kind(i))
            {
                case NodeKind.Document:
                    sink.StartDocument(tree.DocumentUri);
                    if (tree.Dtd is { } dtd && sink is IXdmDtdSink dtdSink)
                    {
                        foreach (UnparsedEntityInfo entity in dtd.UnparsedEntities.Values)
                        {
                            dtdSink.UnparsedEntity(entity);
                        }

                        foreach (NotationInfo notation in dtd.Notations.Values)
                        {
                            dtdSink.Notation(notation);
                        }
                    }

                    break;
                case NodeKind.Element:
                    sink.StartElement(tree.NameCode(i), tree.Prefix(i), tree.TypeCode(i));
                    if (annotationSink is not null && tree.IsNilled(i))
                    {
                        annotationSink.Nilled();
                    }

                    if (annotationSink is not null && tree.ElementIdProperties(i) is not IdProperties.None and var elementIds)
                    {
                        annotationSink.ElementIdProperties(elementIds);
                    }

                    if (annotationSink is not null && tree.Annotations is { } annotated)
                    {
                        if (annotated.ElementValue(i) is { } elementValue)
                        {
                            annotationSink.TypedValue(elementValue);
                        }
                        else if (annotated.IsElementOnly(i))
                        {
                            annotationSink.ElementOnlyContent();
                        }
                    }

                    if (inheritNamespaces && i == start)
                    {
                        EmitInheritedNamespaces(tree, i, sink);
                    }

                    IndexRange ns = tree.NamespaceBindings(i);
                    for (int n = ns.First; n < ns.End; n++)
                    {
                        sink.Namespace(tree.NsPrefix[n], tree.NsUri[n]);
                    }

                    if (i == start)
                    {
                        afterRootNamespaces?.Invoke();
                    }

                    IndexRange atts = tree.Attributes(i);
                    for (int a = atts.First; a < atts.End; a++)
                    {
                        sink.Attribute(tree.AttName[a], tree.Prefixes[tree.AttPrefix[a]], tree.AttValue[a], tree.AttType[a]);
                        if (annotationSink is not null && tree.Annotations?.AttributeValue(a) is { } attributeValue)
                        {
                            annotationSink.AttributeTypedValue(attributeValue);
                        }

                        if (annotationSink is not null && tree.AttributeIdProperties(a) is not IdProperties.None and var attributeIds)
                        {
                            annotationSink.AttributeIdProperties(attributeIds);
                        }
                    }

                    if (open == depths.Length)
                    {
                        Array.Resize(ref depths, open * 2);
                    }

                    depths[open++] = depth;
                    break;
                case NodeKind.Text:
                    sink.Text(tree.Content(i));
                    break;
                case NodeKind.Comment:
                    sink.Comment(tree.Content(i).ToString());
                    break;
                case NodeKind.ProcessingInstruction:
                    sink.ProcessingInstruction(Names.NamePool.Shared.GetLocalName(tree.NameCode(i)), tree.Content(i).ToString());
                    break;
            }
        }

        while (open > 0)
        {
            sink.EndElement();
            open--;
        }

        if (tree.Kind(start) == NodeKind.Document)
        {
            sink.EndDocument();
        }
    }

    /// <summary>Emits the bindings of the ancestors of <paramref name="element"/>, outermost first, so that the copy keeps every namespace that was in scope.</summary>
    private static void EmitInheritedNamespaces(TinyTree tree, int element, IXdmEventSink sink)
    {
        var ancestors = new System.Collections.Generic.List<int>();
        for (int p = tree.Parent(element); p >= 0; p = tree.Parent(p))
        {
            ancestors.Add(p);
        }

        for (int a = ancestors.Count - 1; a >= 0; a--)
        {
            IndexRange ns = tree.NamespaceBindings(ancestors[a]);
            for (int n = ns.First; n < ns.End; n++)
            {
                sink.Namespace(tree.NsPrefix[n], tree.NsUri[n]);
            }
        }
    }
}
