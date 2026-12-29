using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

/// <summary>
/// Compiles a stylesheet into template rules whose bodies are the shared <see cref="Expression"/> tree (design.md Section 10).
/// Slice 1 covers the module structure (include, import, simplified stylesheets), template rules, patterns,
/// literal result elements, attribute value templates, <c>xsl:apply-templates</c>, <c>xsl:value-of</c> and <c>xsl:text</c>.
/// </summary>
internal sealed partial class XsltCompiler
{
    private readonly IResourceResolver _resolver;
    private readonly StylesheetLoader _loader;
    private readonly XsltProgram _program = new();
    private readonly List<XslElement> _declarations = new();
    private readonly List<string> _loading = new();
    private ConstructionSettings _settings;
    private readonly bool _raiseRecoverable;
    private readonly HashSet<string> _extensionNamespaces = new(StringComparer.Ordinal);
    private int _precedence;
    private int _ruleSequence;

    private static readonly char[] Whitespace = { (char)32, (char)9, (char)13, (char)10 };
    private static readonly string[] Predeclared = { "xs", "xsi", "fn", "local", "err" };

    private readonly XsltVersionMode _versionMode;

    public XsltCompiler(IResourceResolver resolver, XsltVersionMode versionMode = XsltVersionMode.Auto, bool raiseRecoverableErrors = false, IEnumerable<string>? extensionNamespaces = null, IEnumerable<SchemaSet>? schemas = null)
    {
        if (schemas is not null)
        {
            _hostSchemas = new SchemaSetProvider(schemas);
        }

        if (extensionNamespaces is not null)
        {
            _extensionNamespaces.UnionWith(extensionNamespaces);
        }

        _raiseRecoverable = raiseRecoverableErrors;
        _versionMode = versionMode;
        _resolver = resolver;
        _loader = new StylesheetLoader(resolver, EvaluateUseWhen);
        _settings = new ConstructionSettings { Strip = true, PreserveNamespaces = true, InheritNamespaces = true, XsltAttributes = true };
        RegisterXsltFunctions();
    }

    public XsltProgram CompileText(string stylesheet, string? baseUri)
    {
        _program.BaseUri = baseUri;
        Assemble(_loader.LoadText(stylesheet, baseUri), isMain: true);
        return Compile();
    }

    public XsltProgram CompileUri(string absoluteUri)
    {
        _program.BaseUri = absoluteUri;
        _loading.Add(absoluteUri);
        Assemble(_loader.LoadUri(absoluteUri), isMain: true);
        return Compile();
    }

    // ---- Assembling modules (XSLT 2.0 §3.10) ----

    private void Assemble(StylesheetModule module, bool isMain)
    {
        if (isMain)
        {
            bool recover = IsXslt10(module.Root) && !_raiseRecoverable;
            _settings = new ConstructionSettings { Strip = true, PreserveNamespaces = true, InheritNamespaces = true, XsltAttributes = true, RecoverMisplacedAttributes = recover };
            _program.RecoverMisplacedAttributes = recover;
            ReadDefaultValidation(module.Root);
            // With version 1.0 an implicit result tree in the XHTML namespace is serialized as XML, not XHTML (§20.1).
            _program.Outputs.PrincipalVersion = module.Root.Attr("version")?.Trim();
        }

        int floor = _precedence;
        var own = new List<XslElement>();
        CollectModule(module, own, allowImports: true);
        int precedence = ++_precedence;
        foreach (XslElement declaration in own)
        {
            declaration.Precedence = precedence;
            declaration.ImportFloor = floor;
            _declarations.Add(declaration);
        }
    }

    /// <summary>XSLT 2.0 §3.5: a default-collation attribute must name at least one collation URI the processor recognises (XTSE0125).</summary>
    private string? _inputTypeAnnotations;

    private void CheckDefaultCollations(XslElement element)
    {
        string? list = element.IsXsl ? element.Attr("default-collation") : element.AttrInXsl("default-collation");
        if (list is not null)
        {
            ICollationRegistry collations = CreateStaticContext(element).Collations;
            bool recognised = false;
            foreach (string token in list.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                if (collations.Find(token) is not null
                    || (element.BaseUri is { Length: > 0 } baseUri && XmlZoat.Expressions.Functions.UriResolver.IsAbsolute(baseUri) && collations.Find(XmlZoat.Expressions.Functions.UriResolver.Resolve(token, baseUri)) is not null))
                {
                    recognised = true;
                    break;
                }
            }

            if (!recognised)
            {
                throw XsltErrors.Error("XTSE0125", "The default-collation '" + list + "' names no collation this processor recognises.");
            }
        }

        foreach (XslNode child in element.Children)
        {
            if (child is XslElement childElement)
            {
                CheckDefaultCollations(childElement);
            }
        }
    }

    /// <summary>Gathers the declarations of a module, with those of the modules it includes in place. Imported modules are assembled first, so they get lower precedence.</summary>
    private void CollectModule(StylesheetModule module, List<XslElement> own, bool allowImports)
    {
        AttributeRules.CheckTree(module.Root, IsXslt10(module.Root) ? 1.0 : 2.0);
        CheckDefaultCollations(module.Root);
        if (module.Root.Attr("input-type-annotations") is { } annotations && annotations.Trim() is "strip" or "preserve")
        {
            string value = annotations.Trim();
            if (_inputTypeAnnotations is not null && _inputTypeAnnotations != value)
            {
                throw XsltErrors.Error("XTSE0265", "One stylesheet module has input-type-annotations=\"" + _inputTypeAnnotations + "\" and another has \"" + value + "\".");
            }

            _inputTypeAnnotations = value;
        }

        bool importsAllowed = true;
        foreach (XslNode node in module.Root.Children)
        {
            if (node is XslText text)
            {
                throw XsltErrors.Error("XTSE0120", "A stylesheet module has the text '" + text.Text.Trim() + "' as a child of xsl:" + module.Root.LocalName + ".");
            }

            var element = (XslElement)node;
            if (element.IsXslNamed("import"))
            {
                if (!importsAllowed)
                {
                    throw XsltErrors.Error("XTSE0200", "xsl:import must come before the other children of xsl:" + module.Root.LocalName + ".");
                }

                StylesheetModule imported = LoadReferenced(element, module, "XTSE0210");
                Assemble(imported, isMain: false);
                _loading.RemoveAt(_loading.Count - 1);
                continue;
            }

            importsAllowed = false;
            if (element.IsXslNamed("include"))
            {
                StylesheetModule included = LoadReferenced(element, module, "XTSE0180");
                CollectModule(included, own, allowImports: false);
                _loading.RemoveAt(_loading.Count - 1);
                continue;
            }

            own.Add(element);
        }
    }

    private StylesheetModule LoadReferenced(XslElement element, StylesheetModule from, string cycleError)
    {
        string? href = element.Attr("href");
        if (href is null)
        {
            throw XsltErrors.Error("XTSE0010", "xsl:" + element.LocalName + " has no href attribute.");
        }

        string baseUri = element.BaseUri ?? from.BaseUri ?? string.Empty;
        string absolute = UriResolver.IsAbsolute(href) ? href : UriResolver.Resolve(href, baseUri);
        int fragmentStart = absolute.IndexOf('#');
        string? fragment = null;
        if (fragmentStart >= 0)
        {
            fragment = Uri.UnescapeDataString(absolute.Substring(fragmentStart + 1));
            absolute = absolute.Substring(0, fragmentStart);
        }

        if (_loading.Contains(absolute))
        {
            throw XsltErrors.Error(cycleError, "The stylesheet module '" + absolute + "' includes or imports itself.");
        }

        _loading.Add(absolute);
        return _loader.LoadUri(absolute, fragment);
    }

    // ---- Declarations ----

    private XsltProgram Compile()
    {
        ImportSchemas();
        _program.StripInputAnnotations = _inputTypeAnnotations == "strip";
        DeclareNamespaceAliases();
        DeclareGlobals();
        DeclareFunctions();
        DeclareDecimalFormats();
        int order = 0;
        var allModeRules = new List<KeyValuePair<PatternAlternative, TemplateRule>>();
        foreach (XslElement declaration in _declarations)
        {
            order++;
            if (!declaration.IsXsl)
            {
                if (declaration.NamespaceUri.Length == 0)
                {
                    throw XsltErrors.Error("XTSE0130", "The top-level element " + declaration + " is in no namespace.");
                }

                continue;
            }

            switch (declaration.LocalName)
            {
                case "template":
                    CompileTemplate(declaration, order, allModeRules);
                    break;
                case "attribute-set":
                    CompileAttributeSet(declaration, order);
                    break;
                case "strip-space" or "preserve-space":
                    CompileWhitespaceDeclaration(declaration, order);
                    break;
                case "output":
                    CompileOutput(declaration, order);
                    break;
                case "character-map" or "function" or "import-schema" when IsXslt10(declaration):
                    if (!IsForwardsCompatible(declaration))
                    {
                        throw XsltErrors.Error("XTSE0010", "xsl:" + declaration.LocalName + " is not an XSLT 1.0 declaration.");
                    }

                    break;
                case "character-map":
                    CompileCharacterMap(declaration);
                    break;
                case "variable":
                case "param":
                    CompileGlobal(declaration);
                    break;
                case "function":
                    CompileFunction(declaration);
                    break;
                case "key":
                    CompileKey(declaration);
                    break;
                case "namespace-alias":
                case "decimal-format":
                    break;
                case "import-schema":
                    // Read before the other declarations (ImportSchemas).
                    break;
                default:
                    // An element that is not a declaration is an error, except in forwards-compatible mode, where it is ignored (§3.9).
                    if (!IsForwardsCompatible(declaration))
                    {
                        throw XsltErrors.Error("XTSE0010", "xsl:" + declaration.LocalName + " is not an XSLT declaration.");
                    }

                    break;
            }
        }

        // Rules for mode="#all" belong to every mode, including the default one.
        _program.Modes.Get(string.Empty);
        foreach (KeyValuePair<PatternAlternative, TemplateRule> pair in allModeRules)
        {
            foreach (RuleSet set in new List<RuleSet>(_program.Modes.All))
            {
                set.Add(pair.Value);
            }
        }

        foreach (RuleSet set in _program.Modes.All)
        {
            set.Freeze();
        }

        _program.Whitespace.Freeze();
        BuildOutputs();
        _program.AttributeSets.Freeze();
        CheckAttributeSets();

        CheckCallSites();
        return _program;
    }

    private void CompileTemplate(XslElement template, int order, List<KeyValuePair<PatternAlternative, TemplateRule>> allModeRules)
    {
        string? match = template.Attr("match");
        string? name = template.Attr("name");
        string? mode = template.Attr("mode");
        string? priorityText = template.Attr("priority");
        if (match is null && name is null)
        {
            throw XsltErrors.Error("XTSE0500", "An xsl:template has neither a match nor a name attribute.");
        }

        if (match is null && (mode is not null || priorityText is not null))
        {
            throw XsltErrors.Error("XTSE0500", "An xsl:template without a match attribute has a mode or priority attribute.");
        }

        double? priority = null;
        if (priorityText is not null)
        {
            if (!AttributeRules.IsDecimal(priorityText) || !double.TryParse(priorityText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double p))
            {
                throw XsltErrors.Error("XTSE0530", "The priority '" + priorityText + "' is not a number.");
            }

            priority = p;
        }

        var scope = new TemplateScope();
        var parameters = new List<TemplateParam>();
        int first = 0;
        while (first < template.Children.Count && template.Children[first] is XslElement { IsXsl: true, LocalName: "param" } parameter)
        {
            parameters.Add(CompileParam(parameter, scope, parameters));
            first++;
        }

        Expression body = CompileSequence(first == 0 ? template.Children : new List<XslNode>(template.Children).GetRange(first, template.Children.Count - first), scope);
        if (template.Attr("as") is { } resultType)
        {
            body = new TypedExpression(body, ParseSequenceType(template, resultType), "XTTE0505", "the result of the template");
        }

        var templateBody = new TemplateBody(body, scope.SlotCount, parameters.ToArray());

        if (name is not null)
        {
            string key = ResolveQName(template, name, "template name");
            if (!_program.NamedTemplates.TryGetValue(key, out NamedTemplate? existing) || existing.Precedence < template.Precedence)
            {
                _program.NamedTemplates[key] = new NamedTemplate(templateBody, template.Precedence);
            }
            else if (existing.Precedence == template.Precedence)
            {
                throw XsltErrors.Error("XTSE0660", "There are two named templates called " + name + " with the same import precedence.");
            }
        }

        if (match is null)
        {
            return;
        }

        PatternAlternative[] alternatives = CompilePattern(template, match, scope);
        string[] modes = mode is null ? new[] { string.Empty } : ModeTokens(template, mode);
        foreach (PatternAlternative alternative in alternatives)
        {
            var rule = new TemplateRule(alternative, priority ?? alternative.DefaultPriority, template.Precedence, template.ImportFloor, order, _ruleSequence++, templateBody, priority is not null);
            foreach (string modeKey in modes)
            {
                if (modeKey == "#all")
                {
                    allModeRules.Add(new KeyValuePair<PatternAlternative, TemplateRule>(alternative, rule));
                }
                else
                {
                    _program.Modes.Get(modeKey).Add(rule);
                }
            }
        }
    }

    private static string[] ModeTokens(XslElement at, string mode)
    {
        string[] tokens = mode.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            throw XsltErrors.Error("XTSE0550", "The mode attribute is empty.");
        }

        for (int i = 0; i < tokens.Length; i++)
        {
            if (Array.IndexOf(tokens, tokens[i], i + 1) >= 0 || (tokens[i] == "#all" && tokens.Length > 1))
            {
                throw XsltErrors.Error("XTSE0550", "The mode attribute repeats a token or combines #all with other values.");
            }

            tokens[i] = tokens[i] switch
            {
                "#default" => string.Empty,
                "#all" => "#all",
                "#current" => throw XsltErrors.Error("XTSE0550", "#current is not allowed in the mode attribute of xsl:template."),
                _ => ResolveModeName(at, tokens[i]),
            };
        }

        return tokens;
    }

    private static string ResolveModeName(XslElement at, string token, string errorCode = "XTSE0550")
    {
        try
        {
            return ResolveQName(at, token, "mode name");
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "XTSE0020")
        {
            throw XsltErrors.Error(errorCode, "The mode name '" + token + "' is not a valid QName.");
        }
    }

    /// <summary>Resolves a lexical QName with no default namespace and returns its Clark name (XSLT 2.0 §5.1).</summary>
    private static string ResolveQName(XslElement at, string lexical, string what)
    {
        XdmQName name = ResolveName(at, lexical, what);
        return name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
    }

    /// <summary>Resolves a lexical QName with no default namespace (XSLT 2.0 §5.1).</summary>
    private static XdmQName ResolveName(XslElement at, string lexical, string what)
    {
        string text = lexical.Trim();
        int colon = text.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : text.Substring(0, colon);
        string local = colon < 0 ? text : text.Substring(colon + 1);
        if (!XmlZoat.Expressions.Runtime.Nodes.ConstructorSupport.IsNCName(local) || (colon >= 0 && !XmlZoat.Expressions.Runtime.Nodes.ConstructorSupport.IsNCName(prefix)))
        {
            throw XsltErrors.Error("XTSE0020", "The " + what + " '" + lexical + "' is not a valid QName.");
        }

        if (colon < 0)
        {
            return new XdmQName(string.Empty, local);
        }

        if (!at.Namespaces.TryGetValue(prefix, out string? uri) && !(prefix == "xml" && (uri = XslNamespaces.Xml) is not null))
        {
            throw XsltErrors.Error("XTSE0280", "The prefix of the " + what + " '" + lexical + "' is not declared.");
        }

        if (!(uri == XslNamespaces.Xsl && local == "initial-template") && uri is XslNamespaces.Xsl or "http://www.w3.org/2001/XMLSchema" or "http://www.w3.org/2001/XMLSchema-instance" or "http://www.w3.org/2005/xpath-functions")
        {
            throw XsltErrors.Error("XTSE0080", "The " + what + " '" + lexical + "' is in a namespace reserved for the processor.");
        }

        return new XdmQName(prefix, uri, local);
    }

    // ---- Patterns (XSLT 2.0 §5.5, §6.4) ----

    private PatternAlternative[] CompilePattern(XslElement at, string text, TemplateScope scope)
    {
        AstNode ast = XPathParser.Parse(text, new ParserOptions { Level = IsXslt10(at) ? LanguageLevel.XPath10 : LanguageLevel.Xslt20 });
        var alternatives = new List<AstNode>();
        Flatten(ast, alternatives);
        var result = new PatternAlternative[alternatives.Count];
        for (int i = 0; i < result.Length; i++)
        {
            AstNode alternative = alternatives[i];
            CheckPattern(alternative, text, at.EffectiveVersion() is not > 2.0);
            alternative = DocumentNodeStep(alternative);
            StaticContext context = CreateStaticContext(at);
            int currentSlot = text.IndexOf("current", StringComparison.Ordinal) >= 0 ? context.DeclareVariable(CurrentName) : -1;
            _inPattern = true;
            CompiledExpression compiled;
            try
            {
                compiled = XPathCompiler.Compile(alternative, context);
            }
            finally
            {
                _inPattern = false;
            }

            scope.Note(compiled.SlotCount);
            result[i] = new PatternAlternative(compiled.Root, compiled.SlotCount, DefaultPriority(alternative), currentSlot);
        }

        return result;
    }

    private static void Flatten(AstNode node, List<AstNode> into)
    {
        if (node is BinaryNode { Operator: BinaryOperator.Union } union)
        {
            Flatten(union.Left, into);
            Flatten(union.Right, into);
        }
        else
        {
            into.Add(node);
        }
    }

    /// <summary>
    /// A pattern is a union of path patterns: steps on the child, attribute or descendant-or-self axes, rooted at <c>/</c>, <c>id()</c> or <c>key()</c> (XSLT 2.0 §5.5.2).
    /// With an effective version above 2.0 the wider patterns of later versions are accepted too.
    /// </summary>
    private static void CheckPattern(AstNode node, string text, bool strict, bool atStart = true)
    {
        switch (node)
        {
            case RootNode:
                return;
            case AxisStepNode step:
                if (step.Axis is not (AxisKind.Child or AxisKind.Attribute or AxisKind.DescendantOrSelf))
                {
                    throw XsltErrors.Error("XTSE0340", "The pattern '" + text + "' uses the " + step.Axis + " axis, which a pattern cannot use.");
                }

                return;
            case PathNode path:
                CheckPattern(path.Left, text, strict, atStart);
                CheckPattern(path.Right, text, strict, atStart: false);
                return;
            case FilterNode filter:
                CheckPattern(filter.Primary, text, strict, atStart);
                return;
            case FunctionCallNode call when strict:
                bool idOrKey = atStart && ((call.Name.Local == "id" && call.Arguments.Count == 1 && IsPatternValue(call.Arguments[0]))
                    || (call.Name.Local == "key" && call.Arguments.Count == 2 && call.Arguments[0] is LiteralNode && IsPatternValue(call.Arguments[1])));
                if (!idOrKey)
                {
                    throw XsltErrors.Error("XTSE0340", "'" + text + "' is not a valid XSLT 2.0 pattern: only id() and key() with literal or variable arguments can start a path pattern.");
                }

                return;
            case FunctionCallNode { Name.Local: "id" or "key" or "doc" or "document" or "root" }:
                return;
            case VarRefNode when !strict:
                return;
            default:
                throw XsltErrors.Error("XTSE0340", "'" + text + "' is not a valid pattern.");
        }
    }

    /// <summary>A document node has no parent, so a first step <c>document-node()</c> of a pattern tests the node itself (XSLT 2.0 §5.5.2).</summary>
    private static AstNode DocumentNodeStep(AstNode node) => node switch
    {
        AxisStepNode { Axis: AxisKind.Child, ImplicitAxis: true, Test: KindTestNode { Kind: KindTestKind.Document } } step => new AxisStepNode(AxisKind.Self, step.Test, step.Predicates),
        PathNode path => new PathNode(DocumentNodeStep(path.Left), path.Right),
        _ => node,
    };

    private static bool IsPatternValue(AstNode node) => node is LiteralNode or VarRefNode;

    /// <summary>The default priority of a pattern alternative (XSLT 2.0 §6.4).</summary>
    private static double DefaultPriority(AstNode alternative)
    {
        if (alternative is RootNode)
        {
            // "/" is document-node() (§6.4).
            return -0.5;
        }

        if (alternative is not AxisStepNode { Predicates.Count: 0 } step || step.Axis is not (AxisKind.Child or AxisKind.Attribute))
        {
            return 0.5;
        }

        switch (step.Test)
        {
            case NameTestNode name:
                if (name.IsAnyName)
                {
                    return -0.5;
                }

                return name.Prefix is not null && name.Local is not null ? 0 : -0.25;
            case KindTestNode kind:
                return KindPriority(kind);

            default:
                return 0.5;
        }
    }

    private static double KindPriority(KindTestNode kind)
    {
        switch (kind.Kind)
        {
            case KindTestKind.Element or KindTestKind.Attribute:
                return kind.Name is not null && kind.TypeName is null ? 0 : kind.Name is not null ? 0.25 : kind.TypeName is not null ? 0.25 : -0.5;
            case KindTestKind.SchemaElement or KindTestKind.SchemaAttribute:
                return 0.25;
            case KindTestKind.ProcessingInstruction:
                return kind.PITarget is not null ? 0 : -0.5;
            case KindTestKind.Document when kind.Inner is not null:
                // document-node(element(N)) has the priority of its element test (§6.4).
                return KindPriority(kind.Inner);
            default:
                return -0.5;
        }
    }

    // ---- Static contexts and use-when ----

    /// <summary>Whether <paramref name="at"/> is compiled as XSLT 1.0: the XPath 1.0 dialect and the 1.0 instruction set (design.md Section 10, "XSLT 1.0 mode").</summary>
    private bool IsXslt10(XslElement at)
    {
        switch (_versionMode)
        {
            case XsltVersionMode.Force10:
                return true;
            case XsltVersionMode.Force20:
                return false;
            default:
                XslElement root = at;
                while (root.Parent is { } parent)
                {
                    root = parent;
                }

                return root.EffectiveVersion() < 2.0;
        }
    }

    /// <summary>Whether a call in <paramref name="uri"/> is a call of an extension function: any namespace of the host's own in XSLT 1.0 mode, where an unknown function is not a static error, and the namespaces of the extension objects given at compile time otherwise.</summary>
    private bool IsExtensionNamespace(string uri, bool xslt10) =>
        uri.Length > 0
        && uri is not (NamespaceUris.Fn or XslNamespaces.Xsl or "http://www.w3.org/2001/XMLSchema" or "http://www.w3.org/2001/XMLSchema-instance" or NamespaceUris.Err)
        && (xslt10 || _extensionNamespaces.Contains(uri));

    private StaticContext CreateStaticContext(XslElement at, TemplateScope? scope = null, bool useWhen = false)
    {
        bool xslt10 = IsXslt10(at);
        var context = new StaticContext
        {
            Level = xslt10 ? LanguageLevel.XPath10 : LanguageLevel.Xslt20,
            BaseUri = at.BaseUri,
            Functions = useWhen ? _useWhenFunctions : _functions,
            XPath10Compatibility = !xslt10 && at.EffectiveVersion() < 2.0,
            DeferUnknownFunctions = xslt10 || at.EffectiveVersion() is not 2.0 and not null,
            ExtensionFunctions = (uri, name, args) => IsExtensionNamespace(uri, xslt10) ? new ExtensionCallExpression(uri, name, args) : null,
        };
        _defaultNamespace = at.Namespaces.TryGetValue(string.Empty, out string? defaultNamespace) ? defaultNamespace : string.Empty;

        // An XSLT expression sees only the namespaces in scope on the stylesheet element (XSLT 2.0 §5.2), not the XQuery predeclared ones.
        foreach (string predeclared in Predeclared)
        {
            context.UndeclareNamespace(predeclared);
        }

        foreach (KeyValuePair<string, string> ns in at.Namespaces)
        {
            if (ns.Key.Length > 0)
            {
                context.DeclareNamespace(ns.Key, ns.Value);
            }
        }

        context.DefaultElementNamespace = at.Inherited("xpath-default-namespace")?.Trim() ?? string.Empty;
        context.ImportedSchemas.AddRange(_importedSchemas);
        foreach (KeyValuePair<XdmQName, GlobalVariable> global in _hostGlobals)
        {
            context.DeclareHostGlobal(global.Key, global.Value);
        }

        // The local variables in scope take the first frame slots, in the order they were bound. A variable that a later one
        // shadows keeps its slot under a name no expression can write.
        if (scope is not null)
        {
            IReadOnlyList<ScopeVariable> visible = scope.Visible;
            for (int i = 0; i < visible.Count; i++)
            {
                bool shadowed = false;
                for (int j = i + 1; j < visible.Count; j++)
                {
                    if (visible[j].Name.Equals(visible[i].Name))
                    {
                        shadowed = true;
                        break;
                    }
                }

                XdmQName name = shadowed ? new XdmQName(string.Empty, "urn:xmlzoat:shadowed", "v" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)) : visible[i].Name;
                context.DeclareVariable(name, visible[i].Type);
            }
        }

        return context;
    }

    private bool EvaluateUseWhen(XslElement at, string expression)
    {
        if (IsXslt10(at))
        {
            // use-when is an XSLT 2.0 attribute; XSLT 1.0 mode ignores it (§3.12).
            return true;
        }

        CompiledExpression compiled = XPathCompiler.Compile(expression, CreateStaticContext(at, null, useWhen: true));
        DynamicContext context = compiled.CreateDynamicContext();
        return compiled.Root.EffectiveBooleanValue(context);
    }

    private Expression Xpath(XslElement at, string text, TemplateScope scope)
    {
        if (text.IndexOf('$') >= 0 && IsXslt10(at))
        {
            CheckResultTreeFragmentUse(XPathParser.Parse(text, new ParserOptions { Level = LanguageLevel.XPath10 }), scope);
        }

        StaticContext context = CreateStaticContext(at, scope);

        // An expression that calls current() records its context item in one more frame slot, after the variables in scope.
        bool usesCurrent = text.IndexOf("current", StringComparison.Ordinal) >= 0;
        int currentSlot = usesCurrent ? context.DeclareVariable(CurrentName) : -1;
        CompiledExpression compiled = XPathCompiler.Compile(text, context);
        scope.Note(compiled.SlotCount);
        return usesCurrent ? new CurrentBindingExpression(currentSlot, compiled.Root) : compiled.Root;
    }

    // ---- Sequence constructors (XSLT 2.0 §5.7) ----

    private Expression CompileSequence(IReadOnlyList<XslNode> children, TemplateScope scope) => CompileSequenceFrom(children, 0, scope);

    /// <summary>Compiles children[start..]; an <c>xsl:variable</c> binds its value for the instructions after it (XSLT 2.0 §9.3).</summary>
    private Expression CompileSequenceFrom(IReadOnlyList<XslNode> children, int start, TemplateScope scope)
    {
        var parts = new List<Expression>(children.Count - start);
        bool tail = _tail;
        try
        {
            for (int i = start; i < children.Count; i++)
            {
                if (children[i] is XslElement { IsXsl: true, LocalName: "variable" } variable)
                {
                    XdmQName name = BindingName(variable);
                    _tail = false;
                    Expression value = CompileBinding(variable, scope, "XTTE0570", "the variable $" + name.LocalName, out SequenceType? type);
                    int slot = scope.Push(name, type, IsRtfBinding(variable));
                    Expression rest;
                    try
                    {
                        _tail = tail;
                        rest = CompileSequenceFrom(children, i + 1, scope);
                    }
                    finally
                    {
                        scope.Pop();
                    }

                    parts.Add(new LetExpression(slot, value, rest));
                    break;
                }

                // Only the last instruction of a sequence can be a tail call (XSLT 2.0 §10.3).
                _tail = tail && i == children.Count - 1;
                Expression? compiled = CompileNode(children[i], scope);
                if (compiled is not null)
                {
                    parts.Add(compiled);
                }
            }
        }
        finally
        {
            _tail = tail;
        }

        return parts.Count == 0 ? ConstantExpression.Empty : parts.Count == 1 ? parts[0] : new SequenceExpression(parts.ToArray());
    }

    private Expression? CompileNode(XslNode node, TemplateScope scope)
    {
        bool tail = _tail;
        _tail = false;
        if (node is XslText text)
        {
            return TextOf(text.Text);
        }

        var element = (XslElement)node;
        if (!element.IsXsl)
        {
            return IsExtensionInstruction(element) ? CompileUnsupportedInstruction(element, scope) : CompileLiteralElement(element, scope);
        }

        switch (element.LocalName)
        {
            case "text":
                return CompileText(element);
            case "value-of":
                return CompileValueOf(element, scope);
            case "apply-templates":
                return CompileApplyTemplates(element, scope);
            default:
                // The instructions that pass on the result of their last child pass on tail position too.
                _tail = tail && element.LocalName is "if" or "choose" or "sequence";
                try
                {
                    return CompileInstruction(element, scope);
                }
                finally
                {
                    _tail = false;
                }
        }
    }

    private Expression TextOf(string text) =>
        text.Length == 0 ? ConstantExpression.Empty : new TextConstructorExpression(new ConstantExpression(StringValue.Of(text)), _settings);

    private Expression CompileText(XslElement element)
    {
        if (element.Attr("disable-output-escaping")?.Trim() is "yes" or "true" or "1")
        {
            throw new XsltNotImplementedException("disable-output-escaping");
        }

        foreach (XslNode child in element.Children)
        {
            if (child is XslElement)
            {
                throw XsltErrors.Error("XTSE0010", "xsl:text contains the element " + child + ".");
            }
        }

        return TextOf(element.TextContent);
    }

    private ValueOfExpression CompileValueOf(XslElement element, TemplateScope scope)
    {
        if (element.Attr("disable-output-escaping")?.Trim() is "yes" or "true" or "1")
        {
            throw new XsltNotImplementedException("disable-output-escaping");
        }

        string? select = element.Attr("select");
        if (select is not null && element.Children.Count > 0)
        {
            throw XsltErrors.Error("XTSE0870", "xsl:value-of has both a select attribute and content.");
        }

        string? separator = element.Attr("separator");
        Expression content = select is not null
            ? (separator is null ? FirstIfBackwardsCompatible(element, Xpath(element, select, scope)) : Xpath(element, select, scope))
            : Temporary(element.Children, scope);
        Expression? separatorExpression = separator is null ? null : new AvtExpression(CompileAvt(element, separator, scope));
        return new ValueOfExpression(content, separatorExpression, select is not null ? " " : string.Empty);
    }

    private ApplyTemplatesExpression CompileApplyTemplates(XslElement element, TemplateScope scope)
    {
        SortKey[] sorts = CompileSorts(element, scope, out int afterSorts);
        WithParam[] parameters = CompileWithParams(element, afterSorts, scope);
        string? select = element.Attr("select");
        Expression selectExpression = Xpath(element, select ?? "child::node()", scope);
        if (select is null)
        {
            selectExpression = new ImplicitSelectExpression(selectExpression);
        }

        string? mode = element.Attr("mode")?.Trim();
        string? modeKey = mode switch
        {
            null or "#default" => string.Empty,
            "#current" => null,
            _ => ResolveModeName(element, mode, "XTSE0020"),
        };

        if (modeKey is not null)
        {
            _program.Modes.Get(modeKey);
        }

        return new ApplyTemplatesExpression(selectExpression, modeKey, _program.Modes, sorts, parameters);
    }

    // ---- Literal result elements (XSLT 2.0 §11.1) ----

    private Expression CompileLiteralElement(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: true);
        ConstructionSettings settings = SettingsFor(spec);
        var parts = new List<Expression>();
        if (UseAttributeSets(element, "use-attribute-sets", inXslNamespace: true) is { } literalSets)
        {
            parts.Add(literalSets);
        }

        foreach (XslAttribute attribute in element.Attributes)
        {
            if (attribute.NamespaceUri == XslNamespaces.Xsl)
            {
                continue;
            }

            string attributeUri = attribute.NamespaceUri;
            string attributePrefix = attribute.Prefix;
            if (attributeUri.Length > 0)
            {
                Alias(ref attributeUri, ref attributePrefix);
            }

            int code = NamePool.Shared.Allocate(attributeUri, attribute.LocalName);
            parts.Add(new AttributeConstructorExpression(NameSpec.Fixed(code, attributePrefix), CompileAvt(element, attribute.Value, scope), settings));
        }

        if (element.Children.Count > 0)
        {
            parts.Add(CompileSequence(element.Children, scope));
        }

        string elementUri = element.NamespaceUri;
        string elementPrefix = element.Prefix;
        Alias(ref elementUri, ref elementPrefix);
        int nameCode = NamePool.Shared.Allocate(elementUri, element.LocalName);
        return Validated(element, spec, new ElementConstructorExpression(NameSpec.Fixed(nameCode, elementPrefix), AliasNamespaces(NamespacesToCopy(element)), parts.ToArray(), settings));
    }

    /// <summary>
    /// The namespace nodes a literal result element gets: its in-scope namespaces except the XSLT namespace and the
    /// excluded prefixes (§11.1.3). A literal element inside another one repeats only what it declares itself.
    /// </summary>
    /// <summary>Replaces the namespace nodes of aliased namespaces by those of their result namespaces (§11.1.4).</summary>
    private KeyValuePair<string, string>[] AliasNamespaces(KeyValuePair<string, string>[] namespaces)
    {
        if (_aliases.Count == 0)
        {
            return namespaces;
        }

        var result = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> ns in namespaces)
        {
            string uri = ns.Value;
            string prefix = ns.Key;
            Alias(ref uri, ref prefix);
            result.Add(new KeyValuePair<string, string>(prefix, uri));
        }

        return result.ToArray();
    }

    private static KeyValuePair<string, string>[] NamespacesToCopy(XslElement element)
    {
        HashSet<string> excluded = ExcludedPrefixes(element);
        var result = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> ns in element.Namespaces)
        {
            if (ns.Value == XslNamespaces.Xsl || excluded.Contains(ns.Key) || (excluded.Contains("#all")))
            {
                continue;
            }

            if (element.Parent is { IsXsl: false } parent && parent.Namespaces.TryGetValue(ns.Key, out string? inherited) && inherited == ns.Value)
            {
                continue;
            }

            result.Add(ns);
        }

        return result.ToArray();
    }

    private static HashSet<string> ExcludedPrefixes(XslElement element)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        for (XslElement? e = element; e is not null; e = e.Parent)
        {
            AddPrefixes(excluded, e, e.IsXsl ? e.Attr("exclude-result-prefixes") : e.AttrInXsl("exclude-result-prefixes"));
            AddPrefixes(excluded, e, e.IsXsl ? e.Attr("extension-element-prefixes") : e.AttrInXsl("extension-element-prefixes"), "XTSE1430");
        }

        return excluded;
    }

    private static void AddPrefixes(HashSet<string> into, XslElement at, string? list, string errorCode = "XTSE0808")
    {
        if (list is null)
        {
            return;
        }

        foreach (string token in list.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "#all")
            {
                into.Add("#all");
            }
            else if (token == "#default")
            {
                if (!at.Namespaces.TryGetValue(string.Empty, out string? defaultNamespace) || defaultNamespace.Length == 0)
                {
                    throw XsltErrors.Error(errorCode == "XTSE1430" ? "XTSE1430" : "XTSE0809", "#default is used in an exclude-result-prefixes or extension-element-prefixes attribute, but there is no default namespace.");
                }

                into.Add(string.Empty);
            }
            else if (at.Namespaces.ContainsKey(token))
            {
                into.Add(token);
            }
            else
            {
                throw XsltErrors.Error(errorCode, "The prefix '" + token + "' in an exclude-result-prefixes or extension-element-prefixes attribute is not declared.");
            }
        }
    }

    /// <summary>With an effective version below 2.0 only the first item of the value counts (XSLT 2.0 §3.8: value-of, AVTs, sort keys).</summary>
    private Expression FirstIfBackwardsCompatible(XslElement at, Expression expression) =>
        IsXslt10(at)
            ? new CompatibilityArgumentExpression(expression, CompatibilityArgumentExpression.Target.XPath10String, allowsZero: true)
            : at.EffectiveVersion() < 2.0
                ? new CompatibilityArgumentExpression(expression, CompatibilityArgumentExpression.Target.Item, allowsZero: true)
                : expression;

    // ---- Attribute value templates (XSLT 2.0 §5.6.2) ----

    private Expression[] CompileAvt(XslElement at, string value, TemplateScope scope)
    {
        var parts = new List<Expression>();
        var literal = new StringBuilder();
        int i = 0;
        while (i < value.Length)
        {
            char c = value[i];
            if (c == '{')
            {
                if (i + 1 < value.Length && value[i + 1] == '{')
                {
                    literal.Append('{');
                    i += 2;
                    continue;
                }

                FlushLiteral(literal, parts);
                int end = FindExpressionEnd(value, i + 1);
                if (end < 0)
                {
                    throw XsltErrors.Error("XTSE0350", "The attribute value template '" + value + "' has a '{' with no matching '}'.");
                }

                parts.Add(FirstIfBackwardsCompatible(at, Xpath(at, value.Substring(i + 1, end - i - 1), scope)));
                i = end + 1;
            }
            else if (c == '}')
            {
                if (i + 1 < value.Length && value[i + 1] == '}')
                {
                    literal.Append('}');
                    i += 2;
                    continue;
                }

                throw XsltErrors.Error("XTSE0370", "The attribute value template '" + value + "' has a '}' that is not doubled.");
            }
            else
            {
                literal.Append(c);
                i++;
            }
        }

        FlushLiteral(literal, parts);
        return parts.ToArray();
    }

    private static void FlushLiteral(StringBuilder literal, List<Expression> parts)
    {
        if (literal.Length > 0)
        {
            parts.Add(new ConstantExpression(StringValue.Of(literal.ToString())));
            literal.Clear();
        }
    }

    /// <summary>The index of the <c>}</c> that closes an expression starting at <paramref name="start"/>, skipping string literals; -1 if there is none.</summary>
    private static int FindExpressionEnd(string value, int start)
    {
        char quote = '\0';
        for (int i = start; i < value.Length; i++)
        {
            char c = value[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c == '"' || c == '\'')
            {
                quote = c;
            }
            else if (c == '(' && i + 1 < value.Length && value[i + 1] == ':')
            {
                // An XPath comment, which may hold quotes and braces.
                int depth = 1;
                i += 2;
                while (i < value.Length && depth > 0)
                {
                    if (value[i] == '(' && i + 1 < value.Length && value[i + 1] == ':')
                    {
                        depth++;
                        i++;
                    }
                    else if (value[i] == ':' && i + 1 < value.Length && value[i + 1] == ')')
                    {
                        depth--;
                        i++;
                    }

                    i++;
                }

                i--;
            }
            else if (c == '}')
            {
                return i;
            }
        }

        return -1;
    }

}
