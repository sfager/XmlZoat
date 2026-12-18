using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.XInclude;

namespace XmlZoat.Expressions.Functions;

/// <summary>Runs the XPath 1.0 expression of an XPointer <c>xpointer()</c> part (XInclude 1.0 §4.2), on the XPath 1.0 dialect.</summary>
internal sealed class XPointerXPathEvaluator : IXPointerXPath
{
    public static XPointerXPathEvaluator Instance { get; } = new();

    /// <inheritdoc />
    public NodeItem[]? Select(NodeItem root, string expression, IReadOnlyList<KeyValuePair<string, string>> namespaces)
    {
        try
        {
            var context = new StaticContext { Level = LanguageLevel.XPath10 };
            foreach (KeyValuePair<string, string> binding in namespaces)
            {
                context.DeclareNamespace(binding.Key, binding.Value);
            }

            CompiledExpression compiled = XPathCompiler.Compile(expression, context);
            DynamicContext dynamic = compiled.CreateDynamicContext();
            dynamic.SetFocus(root, 1, 1);
            Item[] items = compiled.Evaluate(dynamic);
            var nodes = new NodeItem[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is not NodeItem node)
                {
                    return null;
                }

                nodes[i] = node;
            }

            return nodes;
        }
        catch (XmlZoatException)
        {
            // An expression that is not valid XPath 1.0 (including the XPointer extension functions) identifies nothing.
            return null;
        }
    }
}
