using System;
using System.Collections.Generic;
using System.Xml;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Types;

namespace XmlZoat.XPath;

/// <summary>
/// A compiled XPath 1.0 expression. It is immutable and safe to cache and to use from many threads. It is the
/// counterpart of <c>System.Xml.XPath.XPathExpression</c>, without <c>SetContext</c>: the namespace bindings are
/// fixed when the expression is compiled.
/// </summary>
public sealed class XPathExpression
{
    private static readonly SequenceType Nodes = new(ItemType.AnyNode, true, true);

    private XPathExpression(string expression, CompiledExpression compiled)
    {
        Expression = expression;
        Compiled = compiled;
    }

    /// <summary>The text the expression was compiled from.</summary>
    public string Expression { get; }

    /// <summary>The type the expression returns, when it can be known before evaluation.</summary>
    public XPathResultType ReturnType
    {
        get
        {
            SequenceType type = Compiled.Root.StaticType;
            if (type.IsSubtypeOf(SequenceType.One(BuiltInTypes.Double)))
            {
                return XPathResultType.Number;
            }

            if (type.IsSubtypeOf(SequenceType.One(BuiltInTypes.String)))
            {
                return XPathResultType.String;
            }

            if (type.IsSubtypeOf(SequenceType.One(BuiltInTypes.Boolean)))
            {
                return XPathResultType.Boolean;
            }

            return type.IsSubtypeOf(Nodes) ? XPathResultType.NodeSet : XPathResultType.Any;
        }
    }

    internal CompiledExpression Compiled { get; }

    /// <summary>
    /// Compiles <paramref name="xpath"/> as XPath 1.0 (XPath 1.0 §3). Prefixes in the expression are resolved with the
    /// bindings <paramref name="namespaces"/> has in scope when this is called.
    /// </summary>
    /// <param name="xpath">The expression.</param>
    /// <param name="namespaces">The prefix bindings, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xpath"/> is <see langword="null"/>.</exception>
    /// <exception cref="XmlZoatException">The expression is not valid XPath 1.0 (error <c>XPST0003</c> and the other static errors).</exception>
    public static XPathExpression Compile(string xpath, IXmlNamespaceResolver? namespaces = null)
    {
        if (xpath is null)
        {
            throw new ArgumentNullException(nameof(xpath));
        }

        var context = new StaticContext { Level = LanguageLevel.XPath10 };
        if (namespaces is not null)
        {
            foreach (KeyValuePair<string, string> binding in namespaces.GetNamespacesInScope(XmlNamespaceScope.All))
            {
                if (binding.Key.Length > 0)
                {
                    context.DeclareNamespace(binding.Key, binding.Value);
                }
            }
        }

        return new XPathExpression(xpath, XPathCompiler.Compile(xpath, context));
    }

    /// <inheritdoc />
    public override string ToString() => Expression;
}
