using System;
using XmlZoat.Core.Events;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static readonly char[] Whitespace = { (char)32, (char)9, (char)10, (char)13 };
    private static readonly ConditionalWeakTable<TinyTree, TreeIdIndex> IdIndexes = new();

    private static void RegisterIdLangErrorTrace(Registrar r)
    {
        // fn:id (F&O 1.0 §15.5.2), fn:idref (§15.5.3), fn:lang (§14.5).
        r.AddWithTrailingContextItem("id", Sig.NodeStar, new FunctionBody { Sequence = (c, a) => Lookup(c, a, idrefs: false) }, Sig.StringStar, Sig.NodeOne);
        r.AddWithTrailingContextItem("idref", Sig.NodeStar, new FunctionBody { Sequence = (c, a) => Lookup(c, a, idrefs: true) }, Sig.StringStar, Sig.NodeOne);
        r.AddWithTrailingContextItem("lang", Sig.Boolean, new FunctionBody { Boolean = (c, a) => Lang(Str(a[0], c), (NodeItem)a[1].EvaluateItem(c)!) }, Sig.StringOpt, Sig.NodeOne);

        // fn:error (§3.1.1) always raises; fn:trace (§3.2.1) returns its first argument.
        var raise = new FunctionBody { Sequence = (c, a) => throw RaisedError(c, a) };
        r.Add("error", Sig.AnyItems, raise, Dependencies.NonDeterministic);
        r.Add("error", Sig.AnyItems, raise, Dependencies.NonDeterministic, Sig.Of(BuiltInTypes.QName, false, false));
        r.Add("error", Sig.AnyItems, raise, Dependencies.NonDeterministic, Sig.QNameOpt, Sig.String);
        r.Add("error", Sig.AnyItems, raise, Dependencies.NonDeterministic, Sig.QNameOpt, Sig.String, Sig.AnyItems);
        r.Add("trace", Sig.AnyItems, new FunctionBody { Sequence = Trace }, Dependencies.NonDeterministic, Sig.AnyItems, Sig.String);
    }

    private static XmlZoatException RaisedError(DynamicContext c, Expression[] a)
    {
        XdmQName code = ErrorCodes.FOER0000;
        if (a.Length > 0 && a[0].EvaluateItem(c) is QNameValue q)
        {
            code = q.ToXdmQName();
        }

        string message = a.Length > 1 ? Str(a[1], c) : "An error was raised by fn:error().";
        return ErrorCodes.CreateException(code, message);
    }

    private static SequenceIterator Trace(DynamicContext c, Expression[] a)
    {
        SequenceIterator value = a[0].Iterate(c);
        if (c.TraceHandler is null)
        {
            return value;
        }

        Item[] items = value.ToArray();
        c.TraceHandler(Str(a[1], c), items);
        return SequenceIterator.Of(items);
    }

    private static bool Lang(string test, NodeItem node)
    {
        for (NodeItem? n = node; n is not null; n = n.Parent)
        {
            if (n.NodeKind != NodeKind.Element || n.IsAttribute)
            {
                continue;
            }

            string? lang = XmlAttribute(n, "lang");
            if (lang is null)
            {
                continue;
            }

            return lang.Equals(test, StringComparison.OrdinalIgnoreCase)
                || (lang.Length > test.Length && lang[test.Length] == '-' && lang.StartsWith(test, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private static string? XmlAttribute(NodeItem element, string local)
    {
        TinyTree tree = element.Tree;
        IndexRange attributes = tree.Attributes(element.Index);
        for (int i = attributes.First; i < attributes.End; i++)
        {
            int code = tree.AttName[i];
            if (NamePool.Shared.GetNamespaceUri(code) == NamespaceUris.Xml && NamePool.Shared.GetLocalName(code) == local)
            {
                return tree.AttValue[i];
            }
        }

        return null;
    }

    private static SequenceIterator Lookup(DynamicContext c, Expression[] a, bool idrefs)
    {
        var node = (NodeItem)a[1].EvaluateItem(c)!;
        var values = new List<string>();
        SequenceIterator args = a[0].Iterate(c);
        while (args.MoveNext())
        {
            values.Add(args.Current.GetStringValue());
        }

        return LookupValues(node, values, idrefs);
    }

    /// <summary>Finds the elements whose ID is a token of <paramref name="values"/> (or the IDREF holders), in document order.</summary>
    private static SequenceIterator LookupValues(NodeItem node, List<string> values, bool idrefs)
    {
        NodeItem root = node;
        while (root.Parent is NodeItem p)
        {
            root = p;
        }

        if (root.NodeKind != NodeKind.Document)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODC0001, "The root of the tree containing the node is not a document node.");
        }

        TreeIdIndex index = IdIndexes.GetValue(node.Tree, t => new TreeIdIndex(t));
        Dictionary<string, List<NodeItem>> map = idrefs ? index.IdRefs : index.Ids;
        var found = new List<NodeItem>();
        foreach (string value in values)
        {
            foreach (string token in value.Split(Whitespace,StringSplitOptions.RemoveEmptyEntries))
            {
                if (map.TryGetValue(token, out List<NodeItem>? hits))
                {
                    found.AddRange(hits);
                }
            }
        }

        NodeItem[] nodes = found.ToArray();
        int n = NodeSorter.SortDistinct(nodes, nodes.Length);
        var result = new Item[n];
        Array.Copy(nodes, result, n);
        return SequenceIterator.Of(result);
    }

    /// <summary>The ID and IDREF values of one tree, found once on first use (XPath 2.0 §15.5.2–§15.5.3).</summary>
    private sealed class TreeIdIndex
    {
        public TreeIdIndex(TinyTree tree)
        {
            Ids = new Dictionary<string, List<NodeItem>>(StringComparer.Ordinal);
            IdRefs = new Dictionary<string, List<NodeItem>>(StringComparer.Ordinal);
            // xml:id is an ID attribute whatever built the tree (xml:id 1.0 §4).
            int xmlId = NamePool.Shared.TryGetNameCode(NamespaceUris.Xml, "id", out int code) ? code : -1;
            for (int e = 0; e < tree.Count; e++)
            {
                if (tree.Kind(e) != NodeKind.Element)
                {
                    continue;
                }

                var element = NodeItem.ForTreeNode(tree, e);
                IdProperties elementIds = tree.ElementIdProperties(e);
                if ((elementIds & IdProperties.Id) != 0)
                {
                    AddFirst(Ids, element.GetStringValue().Trim(), element);
                }
                else if ((elementIds & IdProperties.IdRef) != 0)
                {
                    AddRefs(element.GetStringValue(), element);
                }

                IndexRange attributes = tree.Attributes(e);
                for (int i = attributes.First; i < attributes.End; i++)
                {
                    IdProperties attributeIds = tree.AttributeIdProperties(i);
                    if ((attributeIds & IdProperties.Id) != 0 || (xmlId >= 0 && tree.AttName[i] == xmlId))
                    {
                        AddFirst(Ids, tree.AttValue[i].Trim(), element);
                    }
                    else if ((attributeIds & IdProperties.IdRef) != 0)
                    {
                        AddRefs(tree.AttValue[i], NodeItem.ForAttribute(tree, i));
                    }
                }
            }
        }

        /// <summary>ID value to the element that carries it (first in document order wins).</summary>
        public Dictionary<string, List<NodeItem>> Ids { get; }

        /// <summary>IDREF value to the attributes and elements that refer to it.</summary>
        public Dictionary<string, List<NodeItem>> IdRefs { get; }

        private static void AddFirst(Dictionary<string, List<NodeItem>> map, string key, NodeItem node)
        {
            if (!map.ContainsKey(key))
            {
                map[key] = new List<NodeItem> { node };
            }
        }

        private void AddRefs(string value, NodeItem node)
        {
            foreach (string token in value.Split(Whitespace,StringSplitOptions.RemoveEmptyEntries))
            {
                if (!IdRefs.TryGetValue(token, out List<NodeItem>? list))
                {
                    IdRefs[token] = list = new List<NodeItem>();
                }

                list.Add(node);
            }
        }
    }
}
