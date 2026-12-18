using System;
using System.Collections.Generic;
using System.Xml;
using XmlZoat.Core.Items;
using XmlZoat.Xml.XInclude;

namespace XmlZoat.XPath;

/// <summary>Runs the XPath 1.0 expression of an XPointer <c>xpointer()</c> part (XInclude 1.0 §4.2), on the XPath 1.0 dialect.</summary>
internal sealed class XPointerXPathEvaluator : IXPointerXPath
{
    public static XPointerXPathEvaluator Instance { get; } = new();

    /// <inheritdoc />
    public NodeItem[]? Select(NodeItem root, string expression, IReadOnlyList<KeyValuePair<string, string>> namespaces)
    {
        try
        {
            var resolver = new XmlNamespaceManager(new NameTable());
            foreach (KeyValuePair<string, string> binding in namespaces)
            {
                resolver.AddNamespace(binding.Key, binding.Value);
            }

            object result = new XPathNavigator(root).Evaluate(XPathExpression.Compile(expression, resolver));
            if (result is not XPathNodeIterator nodes)
            {
                return null;
            }

            var list = new List<NodeItem>();
            while (nodes.MoveNext())
            {
                list.Add(nodes.Current.Node);
            }

            return list.ToArray();
        }
        catch (XmlZoatException)
        {
            // An expression that is not valid XPath 1.0 (including the XPointer extension functions) identifies nothing.
            return null;
        }
    }
}
