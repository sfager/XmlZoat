using System;
using System.Collections.Generic;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.XPath;

/// <summary>
/// A compiled XPath 2.0 expression (XPath 2.0 §2.2.3, static analysis phase). It is immutable and safe to cache and to share between threads; each
/// run uses its own <see cref="XPathEvaluator"/>. For XPath 1.0, with its <c>System.Xml.XPath</c>-style navigator, use <see cref="XPathExpression"/>.
/// </summary>
public sealed class XPathExecutable
{
    private XPathExecutable(string expression, CompiledExpression compiled, KeyValuePair<XdmQName, int>[] variables)
    {
        Expression = expression;
        Compiled = compiled;
        Variables = variables;
    }

    /// <summary>The text the expression was compiled from.</summary>
    public string Expression { get; }

    internal CompiledExpression Compiled { get; }

    /// <summary>The frame slot of each variable the host declared.</summary>
    internal KeyValuePair<XdmQName, int>[] Variables { get; }

    /// <summary>Compiles <paramref name="xpath"/> as XPath 2.0 (XPath 2.0 §3).</summary>
    /// <param name="xpath">The expression.</param>
    /// <param name="options">The static context the host provides, or null for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="xpath"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The options bind an empty prefix, or declare a variable twice.</exception>
    /// <exception cref="XmlZoatStaticException">The expression has a static error (<c>XPST0003</c> for a syntax error, and the others of XPath 2.0 Appendix G).</exception>
    public static XPathExecutable Compile(string xpath, XPathOptions? options = null)
    {
        if (xpath is null)
        {
            throw new ArgumentNullException(nameof(xpath));
        }

        options ??= new XPathOptions();
        var context = new StaticContext
        {
            Level = LanguageLevel.XPath20,
            BaseUri = options.BaseUri,
            DefaultElementNamespace = options.DefaultElementNamespace,
            ResourceResolver = options.Resolver,
            CollectionResolver = options.CollectionResolver,
            XInclude = options.XInclude,
        };
        foreach (KeyValuePair<string, string> binding in options.Namespaces)
        {
            if (binding.Key.Length == 0)
            {
                throw new ArgumentException("Set XPathOptions.DefaultElementNamespace instead of binding the empty prefix.", nameof(options));
            }

            context.DeclareNamespace(binding.Key, binding.Value);
        }

        if (options.Schemas.Count > 0)
        {
            context.SchemaProvider = new SchemaSetProvider(options.Schemas);
        }

        var variables = new List<KeyValuePair<XdmQName, int>>();
        foreach (XdmQName name in options.Variables)
        {
            variables.Add(new KeyValuePair<XdmQName, int>(name, context.DeclareVariable(name)));
        }

        return new XPathExecutable(xpath, XPathCompiler.Compile(xpath, context), variables.ToArray());
    }

    /// <summary>Creates an evaluator for one run of this expression. Evaluators are cheap and are not thread-safe.</summary>
    public XPathEvaluator CreateEvaluator() => new(this);

    /// <inheritdoc />
    public override string ToString() => Expression;
}
