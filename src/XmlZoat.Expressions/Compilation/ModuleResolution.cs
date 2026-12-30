using System;
using System.Collections.Generic;
using System.IO;
using XmlZoat.Core;
using System.Text;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Expressions.Compilation;

/// <summary>The text of a library module and where it was found.</summary>
internal sealed class ModuleSource
{
    public ModuleSource(string text, string? baseUri)
    {
        Text = text;
        BaseUri = baseUri;
    }

    public string Text { get; }

    /// <summary>The absolute URI the module was read from, which is its static base URI, or null.</summary>
    public string? BaseUri { get; }
}

/// <summary>
/// Finds the library modules for a <c>import module</c> declaration (XQuery 1.0 §4.11). The result is every module
/// that serves the namespace, in the order of the location hints; it is empty if none can be found.
/// </summary>
internal interface IModuleResolver
{
    IReadOnlyList<ModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri);
}

/// <summary>
/// Reads each location hint through the host's <see cref="IResourceResolver"/>, so a query can load a module only
/// when the host has allowed it to fetch (design.md §6).
/// </summary>
internal sealed class ResourceModuleResolver : IModuleResolver
{
    private readonly IResourceResolver _resources;

    public ResourceModuleResolver(IResourceResolver resources) => _resources = resources;

    public IReadOnlyList<ModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri)
    {
        var found = new List<ModuleSource>();
        foreach (string hint in locationHints)
        {
            string absolute = hint;
            if (!Functions.UriResolver.IsAbsolute(hint))
            {
                if (baseUri is null || !Functions.UriResolver.IsAbsolute(baseUri))
                {
                    continue;
                }

                absolute = Functions.UriResolver.Resolve(hint, baseUri);
            }

            using Stream? stream = _resources.Open(new ResourceRequest(absolute));
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            found.Add(new ModuleSource(reader.ReadToEnd(), absolute));
        }

        return found;
    }
}

/// <summary>
/// What every module of one query shares: the host's static context, the prolog variables of all modules in one
/// list (so a frame slot or index means the same thing everywhere), the dependency graph used to find variable
/// cycles, and the library modules loaded so far (a module imported twice, or in a cycle, is loaded once).
/// </summary>
internal sealed class ModuleGraph
{
    private readonly Dictionary<string, XPathCompiler> _loaded = new(StringComparer.Ordinal);

    public ModuleGraph(StaticContext baseContext) => Base = baseContext;

    /// <summary>The host's static context, before any prolog changed it. Each library module starts from a copy.</summary>
    public StaticContext Base { get; }

    public List<GlobalVariable> Globals { get; } = new();

    public List<int> Codes { get; } = new();

    public Dictionary<object, HashSet<object>> Dependencies { get; } = new();

    /// <summary>The schema components each library declaration's signature names (XQST0036).</summary>
    public Dictionary<object, List<SchemaNeed>> SchemaNeeds { get; } = new();

    public HashSet<GlobalVariable> PrologVariables { get; } = new();

    /// <summary>The library modules, in the order they were first imported.</summary>
    public List<XPathCompiler> Libraries { get; } = new();

    /// <summary>The option declarations of the main module, with a prefixed name resolved to its namespace.</summary>
    public List<KeyValuePair<XdmQName, string>> Options { get; } = new();

    private static string KeyOf(ModuleSource source) => source.BaseUri ?? ("text:" + source.Text);

    public void Register(ModuleSource source, XPathCompiler library)
    {
        _loaded[KeyOf(source)] = library;
        Libraries.Add(library);
    }

    public XPathCompiler Load(ModuleSource source, string namespaceUri, XPathCompiler importer, XmlZoat.Expressions.Parsing.AstNode at) =>
        _loaded.TryGetValue(KeyOf(source), out XPathCompiler? existing) ? existing : importer.LoadLibrary(source, namespaceUri, at);
}
