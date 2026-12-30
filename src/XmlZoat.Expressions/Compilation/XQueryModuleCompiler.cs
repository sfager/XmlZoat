using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Names;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Compilation;

// The XQuery 1.0 main module: the prolog's effect on the static context, then user functions, prolog
// variables and the query body (XQuery 1.0 §4).
internal sealed partial class XPathCompiler
{
    /// <summary>Parses and compiles an XQuery 1.0 main module. The prolog changes a copy of <paramref name="context"/>, not the original.</summary>
    public static CompiledExpression CompileModule(string source, StaticContext context)
    {
        ModuleNode module = XPathParser.ParseModule(source, new ParserOptions { Level = LanguageLevel.XQuery10, ModuleUri = context.BaseUri });
        if (module.IsLibrary)
        {
            throw new XmlZoatStaticException(ErrorCodes.XPST0003, "A library module cannot be evaluated; import it from a main module.");
        }

        StaticContext copy = context.Clone();
        copy.Level = LanguageLevel.XQuery10;
        var compiler = new XPathCompiler(copy, new ModuleGraph(context));
        return compiler.CompileMainModule(module);
    }

    // What each module declared and still has to compile: initializers and function bodies are compiled once every module is declared.
    private List<KeyValuePair<GlobalVariable, VarDeclNode>> _pendingInitializers = new();
    private List<KeyValuePair<FunctionDeclNode, UserFunction>> _pendingFunctions = new();
    private const string SerializationParameterNamespace = "http://www.w3.org/2010/xslt-xquery-serialization";
    private string? _targetNamespace;
    private readonly HashSet<object> _importedModules = new();
    private readonly List<XPathCompiler> _importedList = new();

    private CompiledExpression CompileMainModule(ModuleNode module)
    {
        // Variables the host declared are visible everywhere, as if the prolog had declared them external.
        foreach (StaticContext.ExternalVariable v in _context.ExternalVariables)
        {
            _globalDefinitions.Add(new GlobalVariable(
                new XdmQName(NamePool.Shared.GetNamespaceUri(v.NameCode), NamePool.Shared.GetLocalName(v.NameCode)),
                v.Type)
            {
                ExternalSlot = v.Slot,
                Owner = this,
            });
            _globalCodes.Add(v.NameCode);
        }

        DeclareModule(module);

        // Library modules were declared while the prolog's imports were read, so every variable and function exists
        // before any initializer or body is compiled.
        foreach (XPathCompiler library in _graph.Libraries)
        {
            library.CompileDeclarations();
        }

        CompileDeclarations();
        CheckModuleCycles(module);
        CheckVariableCycles(module);

        _globalVisible = _globalDefinitions.Count;
        Expression body = Compile(module.Body!);
        return new CompiledExpression(body, _maxSlot, _context, _globalDefinitions.ToArray(), _graph.Options.ToArray());
    }

    /// <summary>Applies the prolog and declares the module's variables and functions, which are compiled later by <see cref="CompileDeclarations"/>.</summary>
    private void DeclareModule(ModuleNode module)
    {
        if (module.TargetNamespace is not null)
        {
            _targetNamespace = module.TargetNamespace;
            _context.DeclareNamespace(module.TargetPrefix!, module.TargetNamespace);
        }

        ApplyProlog(module, out List<VarDeclNode> variables, out List<KeyValuePair<FunctionDeclNode, UserFunction>> functions);
        foreach (VarDeclNode decl in variables)
        {
            GlobalVariable variable = DeclareGlobal(decl);
            if (decl.Value is not null)
            {
                _pendingInitializers.Add(new KeyValuePair<GlobalVariable, VarDeclNode>(variable, decl));
            }
        }

        _pendingFunctions = functions;
    }

    /// <summary>Compiles the initializers and function bodies. Initializers see the variables declared before them; functions see them all.</summary>
    private void CompileDeclarations()
    {
        foreach (KeyValuePair<GlobalVariable, VarDeclNode> init in _pendingInitializers)
        {
            _globalVisible = _globalDefinitions.IndexOf(init.Key);
            _currentDeclaration = init.Key;
            Expression value = CompileInFrame(init.Value.Value!, Array.Empty<ScopeEntry>(), out int slots);
            init.Key.Init = init.Key.Type.IsSubtypeOf(value.StaticType) && value.StaticType.IsSubtypeOf(init.Key.Type) || value.StaticType.IsSubtypeOf(init.Key.Type)
                ? value
                : new TypeMatchExpression(value, init.Key.Type);
            init.Key.SlotCount = slots;
        }

        _globalVisible = _globalDefinitions.Count;
        foreach (KeyValuePair<FunctionDeclNode, UserFunction> pair in _pendingFunctions)
        {
            CompileFunctionBody(pair.Key, pair.Value);
        }

        _currentDeclaration = null;
    }

    /// <summary>Whether the variable at <paramref name="index"/> can be named here: its own module's earlier variables, and those of the modules it imports.</summary>
    private bool IsGlobalVisible(int index)
    {
        object? owner = _globalDefinitions[index].Owner;
        return ReferenceEquals(owner, this) ? index < _globalVisible : owner is not null && _importedModules.Contains(owner);
    }

    /// <summary>
    /// <c>import schema</c> (XQuery 1.0 §4.10): asks the host's schema provider for the schemas that serve the namespace, binds the prefix or the
    /// default element namespace the import names, and makes the schemas available to <c>validate</c>.
    /// </summary>
    private void ImportSchema(ImportDeclNode import, HashSet<string> prefixes, HashSet<string> seen)
    {
        if (import.Prefix is { } prefix)
        {
            if (import.Uri.Length == 0)
            {
                throw _context.StaticError(ErrorCodes.XQST0057, "A schema import cannot bind the prefix '" + prefix + "' to the empty namespace.", import);
            }

            if (prefix is "xml" or "xmlns")
            {
                throw _context.StaticError(ErrorCodes.XQST0070, "The prefix '" + prefix + "' cannot be bound by a schema import.", import);
            }

            if (!prefixes.Add(prefix))
            {
                throw _context.StaticError(ErrorCodes.XQST0033, "The prefix '" + prefix + "' is declared twice in the prolog.", import);
            }

            _context.DeclareNamespace(prefix, import.Uri);
        }
        else if (import.DefaultElementNamespace)
        {
            if (!seen.Add("default-element"))
            {
                throw _context.StaticError(ErrorCodes.XQST0066, "The default element namespace is declared twice.", import);
            }

            _context.DefaultElementNamespace = import.Uri;
        }

        if (_context.SchemaProvider is not { } provider)
        {
            throw _context.StaticError(ErrorCodes.XQST0009, "Schema import is not supported: the host gave no schemas.", import);
        }

        IReadOnlyList<IImportedSchema> schemas = provider.Import(import.Uri, import.Locations, _context.BaseUri);
        if (schemas.Count == 0)
        {
            throw _context.StaticError(ErrorCodes.XQST0059, "No schema was found for the namespace '" + import.Uri + "'.", import);
        }

        foreach (IImportedSchema schema in schemas)
        {
            if (!_context.ImportedSchemas.Contains(schema))
            {
                _context.ImportedSchemas.Add(schema);
            }
        }
    }

    /// <summary><c>import module</c> (XQuery 1.0 §4.11): loads each library module that serves the namespace and makes its functions and variables visible.</summary>
    private void ImportModule(ImportDeclNode import, HashSet<string> prefixes)
    {
        if (import.Uri.Length == 0)
        {
            throw _context.StaticError(ErrorCodes.XQST0088, "The target namespace of a module import cannot be empty.", import);
        }

        if (import.Prefix is { } prefix)
        {
            if (prefix is "xml" or "xmlns")
            {
                throw _context.StaticError(ErrorCodes.XQST0070, "The prefix '" + prefix + "' cannot be bound by a module import.", import);
            }

            if (!prefixes.Add(prefix))
            {
                throw _context.StaticError(ErrorCodes.XQST0033, "The prefix '" + prefix + "' is declared twice in the prolog.", import);
            }

            _context.DeclareNamespace(prefix, import.Uri);
        }

        IModuleResolver? resolver = _context.ModuleResolver ?? (_context.ResourceResolver is { } resources ? new ResourceModuleResolver(resources) : null);
        IReadOnlyList<ModuleSource> sources = resolver?.Resolve(import.Uri, import.Locations, _context.BaseUri) ?? Array.Empty<ModuleSource>();
        if (sources.Count == 0)
        {
            throw _context.StaticError(ErrorCodes.XQST0059, "No library module was found for the namespace '" + import.Uri + "'.", import);
        }

        foreach (ModuleSource source in sources)
        {
            XPathCompiler library = _graph.Load(source, import.Uri, this, import);
            if (library._targetNamespace != import.Uri)
            {
                throw _context.StaticError(ErrorCodes.XQST0059, "The module imported for '" + import.Uri + "' has the target namespace '" + library._targetNamespace + "'.", import);
            }

            foreach (XPathCompiler earlier in _importedList)
            {
                foreach (FunctionDefinition d in library._context.Functions.Declared)
                {
                    if (earlier._context.Functions.Declares(d.Name.NamespaceUri, d.Name.LocalName, d.MinArity, LanguageLevel.XQuery10))
                    {
                        throw _context.StaticError(ErrorCodes.XQST0034, "The function " + d.Name.LocalName + " is declared by two imported modules.", import);
                    }
                }

                for (int i = 0; i < _globalDefinitions.Count; i++)
                {
                    if (ReferenceEquals(_globalDefinitions[i].Owner, library))
                    {
                        for (int j = 0; j < _globalDefinitions.Count; j++)
                        {
                            if (ReferenceEquals(_globalDefinitions[j].Owner, earlier) && _globalCodes[i] == _globalCodes[j])
                            {
                                throw _context.StaticError(ErrorCodes.XQST0049, "The variable $" + _globalDefinitions[i].Name.LocalName + " is declared by two imported modules.", import);
                            }
                        }
                    }
                }
            }

            _importedList.Add(library);
            _context.Functions.AddImport(library._context.Functions);
            _importedModules.Add(library);
        }
    }

    /// <summary>
    /// Raises XQST0058 for two schema imports of one namespace (XQuery 1.0 §4.10) and XQST0047 for two module imports of one (§4.11), before
    /// any import is loaded: an import that cannot be resolved does not hide the fault of the prolog itself.
    /// </summary>
    private void CheckImportsNameDistinctNamespaces(ModuleNode module)
    {
        var schemas = new HashSet<string>(StringComparer.Ordinal);
        var modules = new HashSet<string>(StringComparer.Ordinal);
        foreach (PrologDeclNode d in module.Declarations)
        {
            if (d is ImportDeclNode { IsSchema: true } schema && !schemas.Add(schema.Uri))
            {
                throw _context.StaticError(ErrorCodes.XQST0058, "More than one schema import names the namespace '" + schema.Uri + "'.", d);
            }

            // An empty target namespace is a fault of its own (XQST0088), which the import raises.
            if (d is ImportDeclNode { IsSchema: false, Uri.Length: > 0 } library && !modules.Add(library.Uri))
            {
                throw _context.StaticError(ErrorCodes.XQST0047, "The namespace '" + library.Uri + "' is imported twice.", d);
            }
        }
    }

    /// <summary>Loads a library module: parses it, and declares its prolog in a static context of its own.</summary>
    internal XPathCompiler LoadLibrary(ModuleSource source, string namespaceUri, AstNode at)
    {
        ModuleNode module = XPathParser.ParseModule(source.Text, new ParserOptions { Level = LanguageLevel.XQuery10, ModuleUri = source.BaseUri });
        if (!module.IsLibrary)
        {
            throw _context.StaticError(ErrorCodes.XQST0059, "The module found for '" + namespaceUri + "' is a main module.", at);
        }

        StaticContext context = _graph.Base.Clone(keepExternals: false);
        context.Level = LanguageLevel.XQuery10;
        context.BaseUri = source.BaseUri;
        var library = new XPathCompiler(context, _graph);
        _graph.Register(source, library);
        library.DeclareModule(module);
        return library;
    }

    private void ApplyProlog(ModuleNode module, out List<VarDeclNode> variables, out List<KeyValuePair<FunctionDeclNode, UserFunction>> functions)
    {
        variables = new List<VarDeclNode>();
        functions = new List<KeyValuePair<FunctionDeclNode, UserFunction>>();
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        CheckImportsNameDistinctNamespaces(module);

        foreach (PrologDeclNode d in module.Declarations)
        {
            switch (d)
            {
                case NamespaceDeclNode ns:
                    if (ns.Prefix is "xml" or "xmlns" || ns.Uri == NamespaceUris.Xml || ns.Uri == NamespaceUris.Xmlns)
                    {
                        throw _context.StaticError(ErrorCodes.XQST0070, "The prefix or namespace in 'declare namespace " + ns.Prefix + "' cannot be redeclared.", d);
                    }

                    if (!prefixes.Add(ns.Prefix))
                    {
                        throw _context.StaticError(ErrorCodes.XQST0033, "The prefix '" + ns.Prefix + "' is declared twice in the prolog.", d);
                    }

                    // A zero-length URI removes the binding (XQuery 1.0 §4.12).
                    if (ns.Uri.Length == 0)
                    {
                        _context.UndeclareNamespace(ns.Prefix);
                    }
                    else
                    {
                        _context.DeclareNamespace(ns.Prefix, ns.Uri);
                    }

                    break;

                case DefaultNamespaceDeclNode dn:
                    if (dn.Uri == NamespaceUris.Xml || dn.Uri == NamespaceUris.Xmlns)
                    {
                        throw _context.StaticError(ErrorCodes.XQST0070, "The XML and XMLNS namespaces cannot be a default namespace.", d);
                    }

                    if (!seen.Add(dn.IsElement ? "default-element" : "default-function"))
                    {
                        throw _context.StaticError(ErrorCodes.XQST0066, "The default " + (dn.IsElement ? "element" : "function") + " namespace is declared twice.", d);
                    }

                    if (dn.IsElement)
                    {
                        _context.DefaultElementNamespace = dn.Uri;
                    }
                    else
                    {
                        _context.DefaultFunctionNamespace = dn.Uri;
                    }

                    break;

                case SetterDeclNode s:
                    ApplySetter(s, seen);
                    break;

                case ImportDeclNode import:
                    if (!import.IsSchema)
                    {
                        ImportModule(import, prefixes);
                        break;
                    }

                    ImportSchema(import, prefixes, seen);
                    break;

                case OptionDeclNode o:
                    if (!o.Name.HasPrefix)
                    {
                        throw _context.StaticError(ErrorCodes.XPST0081, "The option name '" + o.Name + "' must have a prefix.", d);
                    }

                    string optionUri = _context.ResolvePrefix(o.Name.Prefix, d);
                    string optionValue = o.Value;
                    if (optionUri == SerializationParameterNamespace && o.Name.Local == "cdata-section-elements")
                    {
                        // The names are QNames of the prolog, so they are resolved here and passed on as {uri}local.
                        var tokens = new List<string>();
                        foreach (string token in optionValue.Split(new[] { (char)32, (char)9, (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int colon = token.IndexOf((char)58);
                            tokens.Add(colon < 0 ? token : "{" + _context.ResolvePrefix(token.Substring(0, colon), d) + "}" + token.Substring(colon + 1));
                        }

                        optionValue = string.Join(" ", tokens);
                    }

                    if (_targetNamespace is null)
                    {
                        _graph.Options.Add(new KeyValuePair<XdmQName, string>(new XdmQName(optionUri, o.Name.Local), optionValue));
                    }

                    break;

                case VarDeclNode v:
                    variables.Add(v);
                    break;

                case FunctionDeclNode f:
                    functions.Add(new KeyValuePair<FunctionDeclNode, UserFunction>(f, DeclareFunction(f, signatures)));
                    break;
            }
        }
    }

    private void ApplySetter(SetterDeclNode s, HashSet<string> seen)
    {
        XdmQName code;
        string what;
        switch (s.Kind)
        {
            case SetterKind.BoundarySpace: code = ErrorCodes.XQST0068; what = "boundary-space"; break;
            case SetterKind.BaseUri: code = ErrorCodes.XQST0032; what = "base-uri"; break;
            case SetterKind.DefaultCollation: code = ErrorCodes.XQST0038; what = "default collation"; break;
            case SetterKind.Construction: code = ErrorCodes.XQST0067; what = "construction"; break;
            case SetterKind.Ordering: code = ErrorCodes.XQST0065; what = "ordering"; break;
            case SetterKind.EmptyOrder: code = ErrorCodes.XQST0069; what = "default order"; break;
            default: code = ErrorCodes.XQST0055; what = "copy-namespaces"; break;
        }
        if (!seen.Add(what))
        {
            throw new XmlZoatStaticException(code, "The " + what + " declaration appears twice in the prolog.");
        }

        switch (s.Kind)
        {
            case SetterKind.BoundarySpace:
                _context.BoundarySpacePreserve = s.Value == "preserve";
                break;
            case SetterKind.Construction:
                _context.ConstructionPreserve = s.Value == "preserve";
                break;
            case SetterKind.Ordering:
                _context.OrderingOrdered = s.Value == "ordered";
                break;
            case SetterKind.EmptyOrder:
                _context.EmptyLeast = s.Value == "least";
                break;
            case SetterKind.CopyNamespaces:
                _context.CopyNamespacesPreserve = s.Value == "preserve";
                _context.CopyNamespacesInherit = s.Second == "inherit";
                break;
            case SetterKind.BaseUri:
                _context.BaseUri = _context.BaseUri is string current && Functions.UriResolver.IsAbsolute(current) && !Functions.UriResolver.IsAbsolute(s.Value)
                    ? Functions.UriResolver.Resolve(s.Value, current)
                    : s.Value;
                break;
            default:
                string collationUri = s.Value;
                ICollation? collation = _context.Collations.Find(collationUri);
                if (collation is null && _context.BaseUri is string baseUri && !Functions.UriResolver.IsAbsolute(collationUri) && Functions.UriResolver.IsAbsolute(baseUri))
                {
                    collation = _context.Collations.Find(Functions.UriResolver.Resolve(collationUri, baseUri));
                }

                _context.DefaultCollation = collation ?? throw new XmlZoatStaticException(ErrorCodes.XQST0038, "The collation '" + collationUri + "' is not supported.");
                break;
        }
    }

    private GlobalVariable DeclareGlobal(VarDeclNode decl)
    {
        int code = _context.ResolveUnprefixedName(decl.Name, decl);
        var needs = new List<SchemaNeed>();
        _schemaNeeds = needs;
        SequenceType type = decl.Type is null ? SequenceType.AnyItems : CompileSequenceType(decl.Type);
        _schemaNeeds = null;
        string lexical = decl.Name.ToString();

        if (_targetNamespace is not null && NamePool.Shared.GetNamespaceUri(code) != _targetNamespace)
        {
            throw _context.StaticError(ErrorCodes.XQST0048, "The variable $" + lexical + " is not in the target namespace of the library module.", decl);
        }

        for (int i = 0; i < _globalDefinitions.Count; i++)
        {
            if (_globalCodes[i] != code || (!ReferenceEquals(_globalDefinitions[i].Owner, this) && !_importedModules.Contains(_globalDefinitions[i].Owner!)))
            {
                continue;
            }

            // A host-declared variable can be declared external in the prolog to give it a type.
            if (decl.Value is null && _globalDefinitions[i].Init is null && _globalDefinitions[i].ExternalSlot >= 0 && !IsDeclaredByProlog(_globalDefinitions[i]))
            {
                _globalDefinitions[i].Type = type;
                MarkPrologDeclared(_globalDefinitions[i]);
                return _globalDefinitions[i];
            }

            throw _context.StaticError(ErrorCodes.XQST0049, "The variable $" + lexical + " is declared twice.", decl);
        }

        var variable = new GlobalVariable(new XdmQName(NamePool.Shared.GetNamespaceUri(code), NamePool.Shared.GetLocalName(code)), type)
        {
            Owner = this,
        };
        MarkPrologDeclared(variable);
        _graph.SchemaNeeds[variable] = needs;
        _globalDefinitions.Add(variable);
        _globalCodes.Add(code);
        return variable;
    }

    // What each prolog variable initializer and function body refers to, to find a variable that depends on itself (XQST0054).
    private readonly Dictionary<object, HashSet<object>> _dependencies;
    private object? _currentDeclaration;

    private void NoteDependency(object target)
    {
        if (_currentDeclaration is not null)
        {
            if (!_dependencies.TryGetValue(_currentDeclaration, out HashSet<object>? set))
            {
                _dependencies[_currentDeclaration] = set = new HashSet<object>();
            }

            set.Add(target);
        }
    }

    /// <summary>Raises XQST0093 if a variable's initializer reaches a declaration of a module that imports the variable's own module, directly or through other imports (XQuery 1.0 §4.11).</summary>
    private void CheckModuleCycles(AstNode at)
    {
        foreach (GlobalVariable start in _globalDefinitions)
        {
            if (start.Owner is not XPathCompiler home)
            {
                continue;
            }

            var visited = new HashSet<object>();
            var stack = new Stack<object>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                if (!_dependencies.TryGetValue(stack.Pop(), out HashSet<object>? next))
                {
                    continue;
                }

                foreach (object target in next)
                {
                    object? owner = target is GlobalVariable g ? g.Owner : (target as UserFunction)?.Owner;
                    if (owner is XPathCompiler other && !ReferenceEquals(other, home) && other.ImportsTransitively(home))
                    {
                        throw _context.StaticError(ErrorCodes.XQST0093, "The variable $" + start.Name.LocalName + " depends on a module that imports its own module.", at);
                    }

                    if (visited.Add(target))
                    {
                        stack.Push(target);
                    }
                }
            }
        }
    }

    private bool ImportsTransitively(XPathCompiler module)
    {
        var seen = new HashSet<XPathCompiler>();
        var stack = new Stack<XPathCompiler>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            foreach (XPathCompiler imported in stack.Pop()._importedList)
            {
                if (ReferenceEquals(imported, module))
                {
                    return true;
                }

                if (seen.Add(imported))
                {
                    stack.Push(imported);
                }
            }
        }

        return false;
    }

    /// <summary>Raises XQST0054 if any prolog variable can reach itself through the variables and functions its initializer uses (XQuery 1.0 §4.14).</summary>
    private void CheckVariableCycles(AstNode at)
    {
        foreach (GlobalVariable start in _globalDefinitions)
        {
            var visited = new HashSet<object>();
            var stack = new Stack<object>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                if (!_dependencies.TryGetValue(stack.Pop(), out HashSet<object>? next))
                {
                    continue;
                }

                foreach (object target in next)
                {
                    if (ReferenceEquals(target, start))
                    {
                        throw _context.StaticError(ErrorCodes.XQST0054, "The variable $" + start.Name.LocalName + " depends on itself.", at);
                    }

                    if (visited.Add(target))
                    {
                        stack.Push(target);
                    }
                }
            }
        }
    }

    private readonly HashSet<GlobalVariable> _prologVariables;

    private bool IsDeclaredByProlog(GlobalVariable v) => _prologVariables.Contains(v);

    // Where the schema components a declared signature names are collected while it is compiled.
    private List<SchemaNeed>? _schemaNeeds;

    private void NoteSchemaNeed(SchemaNeedKind kind, string namespaceUri, string local)
    {
        if (namespaceUri != NamespaceUris.Xs)
        {
            _schemaNeeds?.Add(new SchemaNeed(kind, namespaceUri, local));
        }
    }

    /// <summary>
    /// XQuery 1.0 §4.11: a module that refers to an imported variable or function must itself have, in its in-scope schema definitions, the
    /// types its declaration names and the element and attribute declarations of its <c>schema-element</c> and <c>schema-attribute</c> tests
    /// (XQST0036). Only what is referred to is checked, as the second edition reads.
    /// </summary>
    private void CheckImportedSignature(object declaration, object? owner, string what, AstNode at)
    {
        if (owner is null || ReferenceEquals(owner, this) || !_graph.SchemaNeeds.TryGetValue(declaration, out List<SchemaNeed>? needs))
        {
            return;
        }

        foreach (SchemaNeed need in needs)
        {
            // Only imports count here, not the other schemas the host supplied, which are otherwise in scope. This is narrower than XQuery 1.0 §4.11,
            // which asks for the in-scope schema definitions of the importing module; QT3 expects the error with the schema supplied (docs/conformance.md).
            bool known = false;
            foreach (IImportedSchema schema in _context.ImportedSchemas)
            {
                known |= need.Kind == SchemaNeedKind.Type && schema.FindType(need.NamespaceUri, need.Local) is not null;
                known |= need.Kind == SchemaNeedKind.Element && schema.CreateElementTest(need.NamespaceUri, need.Local) is not null;
                known |= need.Kind == SchemaNeedKind.Attribute && schema.CreateAttributeTest(need.NamespaceUri, need.Local) is not null;
            }

            if (!known)
            {
                throw _context.StaticError(ErrorCodes.XQST0036, "The declaration of " + what + " names {" + need.NamespaceUri + "}" + need.Local + ", which is not in the in-scope schema definitions of this module.", at);
            }
        }
    }

    private void MarkPrologDeclared(GlobalVariable v) => _prologVariables.Add(v);

    private UserFunction DeclareFunction(FunctionDeclNode decl, HashSet<string> signatures)
    {
        string uri = decl.Name.HasPrefix ? _context.ResolvePrefix(decl.Name.Prefix, decl) : _context.DefaultFunctionNamespace;
        if (uri.Length == 0)
        {
            throw _context.StaticError(ErrorCodes.XQST0060, "The function " + decl.Name + " must be in a namespace.", decl);
        }

        if (uri is NamespaceUris.Fn or NamespaceUris.Xs or NamespaceUris.Xsi or NamespaceUris.Xml or NamespaceUris.Xmlns)
        {
            throw _context.StaticError(ErrorCodes.XQST0045, "The function " + decl.Name + " is in a reserved namespace.", decl);
        }

        if (_targetNamespace is not null && uri != _targetNamespace)
        {
            throw _context.StaticError(ErrorCodes.XQST0048, "The function " + decl.Name + " is not in the target namespace of the library module.", decl);
        }

        if (decl.Body is null)
        {
            throw _context.StaticError(ErrorCodes.XPST0017, "The external function " + decl.Name + " has no implementation.", decl);
        }

        var parameterNames = new HashSet<int>();
        var types = new SequenceType[decl.Parameters.Count];
        var needs = new List<SchemaNeed>();
        _schemaNeeds = needs;
        for (int i = 0; i < types.Length; i++)
        {
            ParamNode p = decl.Parameters[i];
            if (!parameterNames.Add(_context.ResolveUnprefixedName(p.Name, p)))
            {
                throw _context.StaticError(ErrorCodes.XQST0039, "The parameter $" + p.Name + " appears twice in the function " + decl.Name + ".", p);
            }

            types[i] = p.Type is null ? SequenceType.AnyItems : CompileSequenceType(p.Type);
        }

        foreach (XPathCompiler imported in _importedList)
        {
            if (imported._context.Functions.Declares(uri, decl.Name.Local, decl.Parameters.Count, LanguageLevel.XQuery10))
            {
                throw _context.StaticError(ErrorCodes.XQST0034, "The function " + decl.Name + " with " + decl.Parameters.Count + " arguments is also declared by an imported module.", decl);
            }
        }

        // A constructor function is in effect declared for every user-defined atomic type in scope (XQuery 1.0 §4.15).
        if (decl.Parameters.Count == 1 && _context.FindImportedType(uri, decl.Name.Local) is XmlZoat.Core.Types.AtomicType { IsAbstract: false })
        {
            throw _context.StaticError(ErrorCodes.XQST0034, "The function " + decl.Name + " has the name of the constructor function of an imported type.", decl);
        }

        string key = "{" + uri + "}" + decl.Name.Local + "#" + types.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!signatures.Add(key))
        {
            throw _context.StaticError(ErrorCodes.XQST0034, "The function " + decl.Name + " with " + types.Length + " arguments is declared twice.", decl);
        }

        SequenceType returnType = decl.ReturnType is null ? SequenceType.AnyItems : CompileSequenceType(decl.ReturnType);
        _schemaNeeds = null;
        var function = new UserFunction(new XdmQName(uri, decl.Name.Local), types, returnType)
        {
            Owner = this,
        };
        _graph.SchemaNeeds[function] = needs;
        _context.Functions.Register(new FunctionDefinition(
            function.Name,
            types.Length,
            types.Length,
            LanguageLevel.XQuery10,
            (args, _) =>
            {
                var converted = new Expression[args.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    converted[i] = args[i].StaticType.IsSubtypeOf(types[i]) ? args[i] : new ArgumentConversion(args[i], types[i]);
                }

                return new UserFunctionCall(function, converted);
            },
            LanguageLevel.XQuery10));
        return function;
    }

    private void CompileFunctionBody(FunctionDeclNode decl, UserFunction function)
    {
        var parameters = new ScopeEntry[decl.Parameters.Count];
        for (int i = 0; i < parameters.Length; i++)
        {
            parameters[i] = new ScopeEntry(_context.ResolveUnprefixedName(decl.Parameters[i].Name, decl.Parameters[i]), i, function.ParameterTypes[i]);
        }

        _currentDeclaration = function;
        Expression body = CompileInFrame(decl.Body!, parameters, out int slots);
        function.Body = body.StaticType.IsSubtypeOf(function.ReturnType) ? body : new ArgumentConversion(body, function.ReturnType);
        function.SlotCount = slots;
    }

    /// <summary>Compiles an expression that runs in a frame of its own (a function body or a variable initializer), seeing only <paramref name="parameters"/> and the prolog variables.</summary>
    private Expression CompileInFrame(AstNode node, ScopeEntry[] parameters, out int slotCount)
    {
        List<ScopeEntry> savedScope = new(_scope);
        int savedNext = _nextSlot, savedMax = _maxSlot;
        _scope.Clear();
        _scope.AddRange(parameters);
        _nextSlot = _maxSlot = parameters.Length;
        try
        {
            Expression result = Compile(node);
            slotCount = _maxSlot;
            return result;
        }
        finally
        {
            _scope.Clear();
            _scope.AddRange(savedScope);
            _nextSlot = savedNext;
            _maxSlot = savedMax;
        }
    }
}
