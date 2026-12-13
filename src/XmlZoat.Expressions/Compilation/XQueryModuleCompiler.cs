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
        StaticContext copy = context.Clone();
        copy.Level = LanguageLevel.XQuery10;
        var compiler = new XPathCompiler(copy);
        return compiler.CompileMainModule(module);
    }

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
            });
            _globalCodes.Add(v.NameCode);
        }

        ApplyProlog(module, out List<VarDeclNode> variables, out List<KeyValuePair<FunctionDeclNode, UserFunction>> functions);

        // Initializers see the variables declared before them; functions and the body see them all.
        var initializers = new List<KeyValuePair<GlobalVariable, VarDeclNode>>();
        foreach (VarDeclNode decl in variables)
        {
            GlobalVariable variable = DeclareGlobal(decl);
            if (decl.Value is not null)
            {
                initializers.Add(new KeyValuePair<GlobalVariable, VarDeclNode>(variable, decl));
            }
        }

        int total = _globalDefinitions.Count;
        foreach (KeyValuePair<GlobalVariable, VarDeclNode> init in initializers)
        {
            _globalVisible = _globalDefinitions.IndexOf(init.Key);
            _currentDeclaration = init.Key;
            Expression value = CompileInFrame(init.Value.Value!, Array.Empty<ScopeEntry>(), out int slots);
            init.Key.Init = init.Key.Type.IsSubtypeOf(value.StaticType) && value.StaticType.IsSubtypeOf(init.Key.Type) || value.StaticType.IsSubtypeOf(init.Key.Type)
                ? value
                : new TypeMatchExpression(value, init.Key.Type);
            init.Key.SlotCount = slots;
        }

        _globalVisible = total;
        foreach (KeyValuePair<FunctionDeclNode, UserFunction> pair in functions)
        {
            CompileFunctionBody(pair.Key, pair.Value);
        }

        _currentDeclaration = null;
        CheckVariableCycles(module);

        Expression body = Compile(module.Body);
        return new CompiledExpression(body, _maxSlot, _context, _globalDefinitions.ToArray());
    }

    private void ApplyProlog(ModuleNode module, out List<VarDeclNode> variables, out List<KeyValuePair<FunctionDeclNode, UserFunction>> functions)
    {
        variables = new List<VarDeclNode>();
        functions = new List<KeyValuePair<FunctionDeclNode, UserFunction>>();
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var signatures = new HashSet<string>(StringComparer.Ordinal);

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

                    // A zero-length URI removes the binding (XQuery 1.0 §4.11).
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
                    // Neither schema import nor module import is available yet (modules arrive in a later Phase 4 slice, schemas in Phase 7).
                    throw _context.StaticError(import.IsSchema ? ErrorCodes.XQST0009 : ErrorCodes.XQST0016, (import.IsSchema ? "Schema import" : "Module import") + " is not supported yet.", d);

                case OptionDeclNode o:
                    if (!o.Name.HasPrefix)
                    {
                        throw _context.StaticError(ErrorCodes.XPST0081, "The option name '" + o.Name + "' must have a prefix.", d);
                    }

                    _context.ResolvePrefix(o.Name.Prefix, d);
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
        SequenceType type = decl.Type is null ? SequenceType.AnyItems : CompileSequenceType(decl.Type);
        string lexical = decl.Name.ToString();

        for (int i = 0; i < _globalDefinitions.Count; i++)
        {
            if (_globalCodes[i] != code)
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

        var variable = new GlobalVariable(new XdmQName(NamePool.Shared.GetNamespaceUri(code), NamePool.Shared.GetLocalName(code)), type);
        MarkPrologDeclared(variable);
        _globalDefinitions.Add(variable);
        _globalCodes.Add(code);
        return variable;
    }

    // What each prolog variable initializer and function body refers to, to find a variable that depends on itself (XQST0054).
    private readonly Dictionary<object, HashSet<object>> _dependencies = new();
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

    /// <summary>Raises XQST0054 if any prolog variable can reach itself through the variables and functions its initializer uses (XQuery 1.0 §4.12).</summary>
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

    private readonly HashSet<GlobalVariable> _prologVariables = new();

    private bool IsDeclaredByProlog(GlobalVariable v) => _prologVariables.Contains(v);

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

        if (decl.Body is null)
        {
            throw _context.StaticError(ErrorCodes.XPST0017, "The external function " + decl.Name + " has no implementation.", decl);
        }

        var parameterNames = new HashSet<int>();
        var types = new SequenceType[decl.Parameters.Count];
        for (int i = 0; i < types.Length; i++)
        {
            ParamNode p = decl.Parameters[i];
            if (!parameterNames.Add(_context.ResolveUnprefixedName(p.Name, p)))
            {
                throw _context.StaticError(ErrorCodes.XQST0039, "The parameter $" + p.Name + " appears twice in the function " + decl.Name + ".", p);
            }

            types[i] = p.Type is null ? SequenceType.AnyItems : CompileSequenceType(p.Type);
        }

        string key = "{" + uri + "}" + decl.Name.Local + "#" + types.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!signatures.Add(key))
        {
            throw _context.StaticError(ErrorCodes.XQST0034, "The function " + decl.Name + " with " + types.Length + " arguments is declared twice.", decl);
        }

        SequenceType returnType = decl.ReturnType is null ? SequenceType.AnyItems : CompileSequenceType(decl.ReturnType);
        var function = new UserFunction(new XdmQName(uri, decl.Name.Local), types, returnType);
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
