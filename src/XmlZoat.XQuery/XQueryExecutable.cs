using System;
using System.Collections.Generic;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.XQuery;

/// <summary>
/// A compiled XQuery 1.0 query (XQuery 1.0 §2.2.3, static analysis phase). It is immutable and safe to cache and
/// to share between threads; each run uses its own <see cref="XQueryEvaluator"/>.
/// </summary>
public sealed class XQueryExecutable
{
    private readonly CompiledExpression _compiled;
    private readonly KeyValuePair<XdmQName, int>[] _variables;

    private XQueryExecutable(string query, CompiledExpression compiled, KeyValuePair<XdmQName, int>[] variables)
    {
        Query = query;
        _compiled = compiled;
        _variables = variables;
    }

    /// <summary>The text the query was compiled from.</summary>
    public string Query { get; }

    internal CompiledExpression Compiled => _compiled;

    /// <summary>The frame slot of each external variable the host declared.</summary>
    internal KeyValuePair<XdmQName, int>[] Variables => _variables;

    /// <summary>Compiles <paramref name="query"/>, a main module (XQuery 1.0 §4).</summary>
    /// <param name="query">The query text.</param>
    /// <param name="options">The static context the host provides, or null for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="XmlZoatStaticException">The query has a static error (<c>XPST0003</c> for a syntax error, and the others of XQuery 1.0 Appendix F).</exception>
    public static XQueryExecutable Compile(string query, XQueryOptions? options = null)
    {
        if (query is null)
        {
            throw new ArgumentNullException(nameof(query));
        }

        options ??= new XQueryOptions();
        var context = new StaticContext
        {
            Level = LanguageLevel.XQuery10,
            BaseUri = options.BaseUri,
            ResourceResolver = options.Resolver,
            CollectionResolver = options.CollectionResolver,
            XInclude = options.XInclude,
        };
        foreach (KeyValuePair<string, string> binding in options.Namespaces)
        {
            context.DeclareNamespace(binding.Key, binding.Value);
        }

        context.BuiltInSchema = ImportedSchema.WithBuiltInTypesOnly;
        if (options.Schemas.Count > 0 || options.ReadSchemaLocationHints)
        {
            context.SchemaProvider = new SchemaSetProvider(options.Schemas, options.ReadSchemaLocationHints ? options.Resolver : null);
        }

        if (options.ModuleResolver is { } modules)
        {
            context.ModuleResolver = new ModuleResolverAdapter(modules);
        }

        var variables = new List<KeyValuePair<XdmQName, int>>();
        foreach (XdmQName name in options.ExternalVariables)
        {
            variables.Add(new KeyValuePair<XdmQName, int>(name, context.DeclareVariable(name)));
        }

        return new XQueryExecutable(query, XPathCompiler.CompileModule(query, context), variables.ToArray());
    }

    /// <summary>Creates an evaluator for one run of this query. Evaluators are cheap and are not thread-safe.</summary>
    public XQueryEvaluator CreateEvaluator() => new(this);

    /// <inheritdoc />
    public override string ToString() => Query;

    private sealed class ModuleResolverAdapter : IModuleResolver
    {
        private readonly IXQueryModuleResolver _inner;

        public ModuleResolverAdapter(IXQueryModuleResolver inner) => _inner = inner;

        public IReadOnlyList<ModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri)
        {
            IReadOnlyList<XQueryModuleSource> found = _inner.Resolve(namespaceUri, locationHints, baseUri);
            var result = new List<ModuleSource>(found.Count);
            foreach (XQueryModuleSource source in found)
            {
                result.Add(new ModuleSource(source.Text, source.BaseUri));
            }

            return result;
        }
    }
}
