using System;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;

namespace XmlZoat.Core.Trees;

/// <summary>Replays a tree, or a subtree, as events: the way trees are copied and serialized (design.md Section 6).</summary>
internal static class TreeReplay
{
    /// <summary>Sends the events for <paramref name="node"/> and its subtree. A document node produces document events.</summary>
    public static void Replay(NodeItem node, IXdmEventSink sink)
    {
        if (node.IsAttribute || node.IsNamespace)
        {
            throw new ArgumentException("Attribute and namespace nodes cannot be replayed on their own.", nameof(node));
        }

        TinyTree tree = node.Tree;
        int start = node.Index;
        int end = tree.SubtreeEnd(start);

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
                    break;
                case NodeKind.Element:
                    sink.StartElement(tree.NameCode(i), tree.Prefix(i), tree.TypeCode(i));
                    IndexRange ns = tree.NamespaceBindings(i);
                    for (int n = ns.First; n < ns.End; n++)
                    {
                        sink.Namespace(tree.NsPrefix[n], tree.NsUri[n]);
                    }

                    IndexRange atts = tree.Attributes(i);
                    for (int a = atts.First; a < atts.End; a++)
                    {
                        sink.Attribute(tree.AttName[a], tree.Prefixes[tree.AttPrefix[a]], tree.AttValue[a], tree.AttType[a]);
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
}
