using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Compilation;

/// <summary>Builds the executable form of a function call once its arguments are compiled.</summary>
internal delegate Expression FunctionFactory(Expression[] arguments, StaticContext context);

/// <summary>An entry in the function library: one function name over a range of arities (XPath 2.0 §3.1.5).</summary>
internal sealed class FunctionDefinition
{
    public FunctionDefinition(XdmQName name, int minArity, int maxArity, LanguageLevel minLevel, FunctionFactory create, LanguageLevel maxLevel = (LanguageLevel)int.MaxValue)
    {
        Name = name;
        MinArity = minArity;
        MaxArity = maxArity;
        MinLevel = minLevel;
        MaxLevel = maxLevel;
        Create = create;
    }

    public XdmQName Name { get; }

    public int MinArity { get; }

    /// <summary>The largest arity accepted; <see cref="int.MaxValue"/> for a variadic function such as <c>concat</c>.</summary>
    public int MaxArity { get; }

    /// <summary>The lowest language level that has this function; XPath 1.0 has fewer functions than 2.0.</summary>
    public LanguageLevel MinLevel { get; }

    /// <summary>The highest language level that has this definition; a name can have a different definition at XPath 1.0 (XPath 1.0 §4).</summary>
    public LanguageLevel MaxLevel { get; }

    public FunctionFactory Create { get; }
}

/// <summary>Functions available to expressions, keyed by expanded name and arity.</summary>
internal sealed class FunctionLibrary
{
    private readonly Dictionary<string, List<FunctionDefinition>> _byName = new(StringComparer.Ordinal);
    private readonly FunctionLibrary? _parent;

    /// <summary>Creates a library that falls back to <paramref name="parent"/> for names it does not define.</summary>
    public FunctionLibrary(FunctionLibrary? parent = null) => _parent = parent;

    /// <summary>Adds a function. Registering overlapping arities for one name is a programming error.</summary>
    public void Register(FunctionDefinition definition)
    {
        string key = definition.Name.ClarkName;
        if (!_byName.TryGetValue(key, out List<FunctionDefinition>? list))
        {
            list = new List<FunctionDefinition>();
            _byName.Add(key, list);
        }

        foreach (FunctionDefinition existing in list)
        {
            if (existing.MinArity <= definition.MaxArity && definition.MinArity <= existing.MaxArity && existing.MinLevel <= definition.MaxLevel && definition.MinLevel <= existing.MaxLevel)
            {
                throw new InvalidOperationException("Function " + key + " is registered twice for an overlapping arity.");
            }
        }

        list.Add(definition);
    }

    private readonly List<FunctionLibrary> _imports = new();

    /// <summary>Makes the functions that <paramref name="module"/> declares itself visible here, as a module import does (XQuery 1.0 §4.11). Its own imports and parent are not.</summary>
    public void AddImport(FunctionLibrary module) => _imports.Add(module);

    /// <summary>The functions declared in this library only, not those of its parent or imports.</summary>
    public IEnumerable<FunctionDefinition> Declared
    {
        get
        {
            foreach (List<FunctionDefinition> list in _byName.Values)
            {
                foreach (FunctionDefinition d in list)
                {
                    yield return d;
                }
            }
        }
    }

    /// <summary>Whether this library itself (not its parent or imports) declares a function with this name that accepts <paramref name="arity"/> arguments.</summary>
    public bool Declares(string namespaceUri, string localName, int arity, LanguageLevel level) =>
        TryResolveOwn(namespaceUri, localName, arity, level, out _);

    private bool TryResolveOwn(string namespaceUri, string localName, int arity, LanguageLevel level, out FunctionDefinition? definition)
    {
        string key = namespaceUri.Length == 0 ? localName : "{" + namespaceUri + "}" + localName;
        if (_byName.TryGetValue(key, out List<FunctionDefinition>? list))
        {
            foreach (FunctionDefinition d in list)
            {
                if (arity >= d.MinArity && arity <= d.MaxArity && level >= d.MinLevel && level <= d.MaxLevel)
                {
                    definition = d;
                    return true;
                }
            }
        }

        definition = null;
        return false;
    }

    /// <summary>Finds the function with this name that accepts <paramref name="arity"/> arguments at <paramref name="level"/>.</summary>
    public bool TryResolve(string namespaceUri, string localName, int arity, LanguageLevel level, out FunctionDefinition? definition)
    {
        if (TryResolveOwn(namespaceUri, localName, arity, level, out definition))
        {
            return true;
        }

        foreach (FunctionLibrary import in _imports)
        {
            if (import.TryResolveOwn(namespaceUri, localName, arity, level, out definition))
            {
                return true;
            }
        }

        if (_parent is not null)
        {
            return _parent.TryResolve(namespaceUri, localName, arity, level, out definition);
        }

        definition = null;
        return false;
    }

    /// <summary>Whether any function has this name, at any arity (to tell XPST0017's two causes apart in messages).</summary>
    public bool HasName(string namespaceUri, string localName) =>
        _byName.ContainsKey(namespaceUri.Length == 0 ? localName : "{" + namespaceUri + "}" + localName) || (_parent?.HasName(namespaceUri, localName) ?? false);
}

/// <summary>
/// The static context of an expression (XPath 2.0 §2.1.1): what is known before evaluation. It is
/// configured by the host, then read by the compiler, and is not mutated while compiling.
/// </summary>
internal sealed class StaticContext : INamespaceResolver
{
    private Dictionary<string, string> _namespaces = new(StringComparer.Ordinal)
    {
        ["xml"] = NamespaceUris.Xml,
        ["xs"] = NamespaceUris.Xs,
        ["xsi"] = NamespaceUris.Xsi,
        ["fn"] = NamespaceUris.Fn,
        ["local"] = NamespaceUris.Local,
        ["err"] = NamespaceUris.Err,
    };

    private List<ExternalVariable> _externals = new();

    /// <summary>A variable the host supplies a value for.</summary>
    public readonly struct ExternalVariable
    {
        public ExternalVariable(int nameCode, int slot, SequenceType type)
        {
            NameCode = nameCode;
            Slot = slot;
            Type = type;
        }

        public int NameCode { get; }

        public int Slot { get; }

        public SequenceType Type { get; }
    }

    /// <summary>The language level, which gates syntax and functions.</summary>
    public LanguageLevel Level { get; set; } = LanguageLevel.XPath20;

    /// <summary>The namespace for unprefixed element and type names (XPath 2.0 §2.1.1 "default element/type namespace").</summary>
    public string DefaultElementNamespace { get; set; } = string.Empty;

    /// <summary>The namespace for unprefixed function names.</summary>
    public string DefaultFunctionNamespace { get; set; } = NamespaceUris.Fn;

    /// <summary>The static base URI, or null if absent.</summary>
    public string? BaseUri { get; set; }

    /// <summary>The default collation (XPath 2.0 §2.1.1); the Unicode codepoint collation unless configured.</summary>
    public ICollation DefaultCollation { get; set; } = CodepointCollation.Instance;

    /// <summary>The statically known collations, which a collation argument may name.</summary>
    public ICollationRegistry Collations { get; set; } = CollationRegistry.Create();

    /// <summary>Finds library modules for <c>import module</c>; if null, location hints are read through <see cref="ResourceResolver"/>.</summary>
    public IModuleResolver? ModuleResolver { get; set; }

    /// <summary>Finds the schemas for <c>import schema</c>; if null, a schema import is not supported (XQST0009).</summary>
    public ISchemaProvider? SchemaProvider { get; set; }

    /// <summary>A schema with no components of its own, which <c>validate</c> uses for the built-in types when no schema is imported (XQuery 1.0 §3.13).</summary>
    public IImportedSchema? BuiltInSchema { get; set; }

    /// <summary>The schemas the module has imported so far, in the order of the imports; <c>validate</c> assesses a node against them.</summary>
    public List<IImportedSchema> ImportedSchemas { get; private set; } = new();

    /// <summary>
    /// The schemas whose definitions are in scope: the imported ones, in the order of the imports, then the others the host supplied, by which an
    /// implementation may augment the in-scope schema definitions (XQuery 1.0 Appendix C.1). A prolog's imports precede its declarations.
    /// </summary>
    public IReadOnlyList<IImportedSchema> InScopeSchemas()
    {
        if (SchemaProvider is not { Supplied.Count: > 0 } provider)
        {
            return ImportedSchemas;
        }

        var schemas = new List<IImportedSchema>(ImportedSchemas);
        foreach (IImportedSchema supplied in provider.Supplied)
        {
            if (!schemas.Contains(supplied))
            {
                schemas.Add(supplied);
            }
        }

        return schemas;
    }

    /// <summary>The resolver given to each dynamic context created from this static context.</summary>
    public IResourceResolver? ResourceResolver { get; set; }

    /// <summary>When set, documents read by <c>fn:doc</c> have their XInclude inclusions expanded with these options; null leaves them as written.</summary>
    public XIncludeOptions? XInclude { get; set; }

    /// <summary>The collection resolver given to each dynamic context created from this static context.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }

    /// <summary>The functions available.</summary>
    public FunctionLibrary Functions { get; set; } = new(XmlZoat.Expressions.Functions.StandardFunctions.Library);

    /// <summary>Whether boundary whitespace in element content is kept (<c>declare boundary-space preserve</c>, XQuery 1.0 §4.3). The default is strip.</summary>
    public bool BoundarySpacePreserve { get; set; }

    /// <summary>Whether constructed nodes keep their type annotations (<c>declare construction preserve</c>, XQuery 1.0 §4.6). The default is strip.</summary>
    public bool ConstructionPreserve { get; set; }

    /// <summary>The ordering mode (<c>declare ordering</c>, XQuery 1.0 §4.7). The default is ordered.</summary>
    public bool OrderingOrdered { get; set; } = true;

    /// <summary>Whether an empty sort key sorts as least (<c>declare default order empty</c>, XQuery 1.0 §4.8). The implementation-defined default is least.</summary>
    public bool EmptyLeast { get; set; } = true;

    /// <summary>Whether a copied element keeps its in-scope namespaces (<c>declare copy-namespaces</c>, XQuery 1.0 §4.9). The default is preserve.</summary>
    public bool CopyNamespacesPreserve { get; set; } = true;

    /// <summary>Whether a copied element's namespaces are inherited by its children. The default is inherit.</summary>
    public bool CopyNamespacesInherit { get; set; } = true;

    /// <summary>Which XSD version governs casts.</summary>
    public XsdVersion XsdVersion { get; set; } = XsdVersion.Xsd11;

    /// <summary>Whether XPath 1.0 compatibility mode is on (XPath 2.0 §3.6): an XSLT stylesheet sets it where the effective version is below 2.0 (XSLT 2.0 §3.8).</summary>
    public bool XPath10Compatibility { get; set; }

    /// <summary>Whether a call to a function that does not exist is an error only if it is evaluated (XSLT 2.0 §3.8 and §3.9: backwards and forwards-compatible processing).</summary>
    public bool DeferUnknownFunctions { get; set; }

    /// <summary>Resolves a call to a function that the library does not have, from the namespace, local name and arguments; null if the host does not serve it (extension functions, XSLT 2.0 §18.1).</summary>
    internal Func<string, string, Expression[], Expression?>? ExtensionFunctions { get; set; }

    /// <summary>Variables a host (such as an XSLT stylesheet) declares for every expression. They are read through the dynamic context rather than a frame slot, so functions and templates see them, and they are evaluated on first use.</summary>
    internal List<XmlZoat.Expressions.Runtime.Nodes.GlobalVariable> HostGlobals { get; } = new();

    internal List<int> HostGlobalCodes { get; } = new();

    /// <summary>Declares a host global variable; its index in <see cref="HostGlobals"/> is the index <c>DynamicContext.SetGlobals</c> must use.</summary>
    internal void DeclareHostGlobal(XdmQName name, XmlZoat.Expressions.Runtime.Nodes.GlobalVariable variable)
    {
        HostGlobals.Add(variable);
        HostGlobalCodes.Add(NamePool.Shared.Allocate(name.NamespaceUri, name.LocalName));
    }

    /// <summary>The variables the host supplies, in slot order. Their slots come first in the frame.</summary>
    public IReadOnlyList<ExternalVariable> ExternalVariables => _externals;

    /// <summary>
    /// A copy to which a query's prolog can add declarations without changing this one: it has its own namespaces
    /// and function library (falling back to this library), and the same external variables.
    /// </summary>
    public StaticContext Clone(bool keepExternals = true)
    {
        var copy = (StaticContext)MemberwiseClone();
        copy._namespaces = new Dictionary<string, string>(_namespaces, StringComparer.Ordinal);
        copy._externals = keepExternals ? new List<ExternalVariable>(_externals) : new List<ExternalVariable>();
        copy.Functions = new FunctionLibrary(Functions);
        copy.ImportedSchemas = new List<IImportedSchema>();
        return copy;
    }

    /// <summary>Binds <paramref name="prefix"/> to <paramref name="uri"/>.</summary>
    public void DeclareNamespace(string prefix, string uri) => _namespaces[prefix] = uri;

    /// <summary>
    /// Adds the namespace declarations of a direct element constructor for the duration of its content (XQuery 1.0 §3.7.1.2).
    /// The dictionary is replaced, never edited, so earlier snapshots stay valid. Pass the result to <see cref="PopNamespaces"/>.
    /// </summary>
    public NamespaceScope PushNamespaces(IReadOnlyList<KeyValuePair<string, string>> declarations)
    {
        var saved = new NamespaceScope(_namespaces, DefaultElementNamespace);
        var copy = new Dictionary<string, string>(_namespaces, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> d in declarations)
        {
            if (d.Key.Length == 0)
            {
                DefaultElementNamespace = d.Value;
            }
            else if (d.Value.Length == 0)
            {
                copy.Remove(d.Key);
            }
            else
            {
                copy[d.Key] = d.Value;
            }
        }

        _namespaces = copy;
        return saved;
    }

    /// <summary>Restores the namespaces saved by <see cref="PushNamespaces"/>.</summary>
    public void PopNamespaces(NamespaceScope saved)
    {
        _namespaces = saved.Namespaces;
        DefaultElementNamespace = saved.DefaultElementNamespace;
    }

    /// <summary>The namespaces in scope now, as a resolver that later changes to this context do not affect (for names computed at run time).</summary>
    public INamespaceResolver Snapshot() => new NamespaceSnapshot(_namespaces, DefaultElementNamespace);

    /// <summary>Removes the binding of <paramref name="prefix"/>, as a zero-length namespace declaration does (XQuery 1.0 §4.12).</summary>
    public void UndeclareNamespace(string prefix) => _namespaces.Remove(prefix);

    /// <summary>Declares an external variable and returns its frame slot.</summary>
    public int DeclareVariable(XdmQName name, SequenceType? type = null)
    {
        int code = NamePool.Shared.Allocate(name.NamespaceUri, name.LocalName);
        foreach (ExternalVariable v in _externals)
        {
            if (v.NameCode == code)
            {
                throw new ArgumentException("The variable " + name.ClarkName + " is already declared.", nameof(name));
            }
        }

        int slot = _externals.Count;
        _externals.Add(new ExternalVariable(code, slot, type ?? SequenceType.AnyItems));
        return slot;
    }

    /// <inheritdoc />
    public string? LookupNamespace(string prefix)
    {
        if (prefix.Length == 0)
        {
            return DefaultElementNamespace;
        }

        return _namespaces.TryGetValue(prefix, out string? uri) ? uri : null;
    }

    /// <summary>Resolves a prefix, raising XPST0081 when it is not bound.</summary>
    public string ResolvePrefix(string prefix, AstNode at)
    {
        if (prefix.Length == 0)
        {
            return string.Empty;
        }

        if (_namespaces.TryGetValue(prefix, out string? uri))
        {
            return uri;
        }

        throw StaticError(ErrorCodes.XPST0081, "The namespace prefix '" + prefix + "' is not declared.", at);
    }

    /// <summary>Resolves an element or type name: an unprefixed name takes the default element namespace.</summary>
    public int ResolveElementName(LexicalName name, AstNode at) =>
        NamePool.Shared.Allocate(name.HasPrefix ? ResolvePrefix(name.Prefix, at) : DefaultElementNamespace, name.Local);

    /// <summary>Resolves an attribute or variable name: an unprefixed name is in no namespace.</summary>
    public int ResolveUnprefixedName(LexicalName name, AstNode at) =>
        NamePool.Shared.Allocate(name.HasPrefix ? ResolvePrefix(name.Prefix, at) : string.Empty, name.Local);

    /// <summary>The user-defined type named <paramref name="local"/> in <paramref name="namespaceUri"/> in the imported schemas, or null.</summary>
    public SchemaType? FindImportedType(string namespaceUri, string local)
    {
        foreach (IImportedSchema schema in InScopeSchemas())
        {
            if (schema.FindType(namespaceUri, local) is { } type)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Resolves an atomic type name for <c>cast</c>, <c>instance of</c> and the like (XPath 2.0 §3.10.2).</summary>
    public AtomicType ResolveAtomicType(LexicalName name, AstNode at)
    {
        string uri = name.HasPrefix ? ResolvePrefix(name.Prefix, at) : DefaultElementNamespace;
        if (uri == NamespaceUris.Xs && BuiltInTypes.TryGetByLocalName(name.Local, out SchemaType? type) && type is AtomicType atomic)
        {
            return atomic;
        }

        if (FindImportedType(uri, name.Local) is AtomicType imported)
        {
            return imported;
        }

        throw StaticError(ErrorCodes.XPST0051, "'" + name + "' is not an atomic type in the in-scope schema types.", at);
    }

    /// <summary>Creates a static error located at an AST node.</summary>
    public XmlZoatStaticException StaticError(XdmQName code, string message, AstNode at) =>
        new(code, message, new SourceLocation(BaseUri, at.Line, at.Column));
}

/// <summary>The namespace bindings of a <see cref="StaticContext"/>, saved by <see cref="StaticContext.PushNamespaces"/>.</summary>
internal readonly struct NamespaceScope
{
    public NamespaceScope(Dictionary<string, string> namespaces, string defaultElementNamespace)
    {
        Namespaces = namespaces;
        DefaultElementNamespace = defaultElementNamespace;
    }

    public Dictionary<string, string> Namespaces { get; }

    public string DefaultElementNamespace { get; }
}

/// <summary>An immutable view of a static context's namespaces.</summary>
internal sealed class NamespaceSnapshot : INamespaceResolver
{
    private readonly Dictionary<string, string> _namespaces;
    private readonly string _defaultElementNamespace;

    public NamespaceSnapshot(Dictionary<string, string> namespaces, string defaultElementNamespace)
    {
        _namespaces = namespaces;
        _defaultElementNamespace = defaultElementNamespace;
    }

    /// <inheritdoc />
    public string? LookupNamespace(string prefix) =>
        prefix.Length == 0 ? _defaultElementNamespace : _namespaces.TryGetValue(prefix, out string? uri) ? uri : null;
}
