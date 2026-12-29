using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

/// <summary>A local variable or parameter in scope at some point of a template body, and the frame slot that holds it.</summary>
internal sealed class ScopeVariable
{
    public ScopeVariable(XdmQName name, SequenceType? type, int slot, bool isRtf = false)
    {
        IsRtf = isRtf;
        Name = name;
        Type = type;
        Slot = slot;
    }

    public XdmQName Name { get; }

    public SequenceType? Type { get; }

    public int Slot { get; }

    /// <summary>True for an XSLT 1.0 variable whose value is a result tree fragment (a binding with content and no <c>select</c>).</summary>
    public bool IsRtf { get; }
}

/// <summary>
/// The variables in scope while a template body is compiled, innermost last, and the frame size the body needs. A
/// variable's slot is its depth in this stack, so a static context lists the visible variables as its first frame slots.
/// </summary>
internal sealed class TemplateScope
{
    private readonly List<ScopeVariable> _visible = new();

    public int SlotCount { get; private set; }

    public IReadOnlyList<ScopeVariable> Visible => _visible;

    public int Push(XdmQName name, SequenceType? type, bool isRtf = false)
    {
        int slot = _visible.Count;
        _visible.Add(new ScopeVariable(name, type, slot, isRtf));
        Note(slot + 1);
        return slot;
    }

    public void Pop() => _visible.RemoveAt(_visible.Count - 1);

    public void Note(int slots)
    {
        if (slots > SlotCount)
        {
            SlotCount = slots;
        }
    }
}

internal sealed partial class XsltCompiler
{
    private readonly List<KeyValuePair<XdmQName, GlobalVariable>> _hostGlobals = new();
    private readonly List<CallSite> _callSites = new();

    private sealed class CallSite
    {
        public CallSite(XslElement at, string key, List<string> supplied)
        {
            At = at;
            Key = key;
            Supplied = supplied;
        }

        public XslElement At { get; }

        public string Key { get; }

        public List<string> Supplied { get; }
    }

    // ---- Global variables and parameters (XSLT 2.0 §9.5) ----

    /// <summary>Declares every global variable and parameter before any expression is compiled, so each can refer to the others whatever the order (§9.5).</summary>
    private void DeclareGlobals()
    {
        var winners = new Dictionary<string, XslElement>(StringComparer.Ordinal);
        foreach (XslElement declaration in _declarations)
        {
            if (!declaration.IsXsl || declaration.LocalName is not ("variable" or "param"))
            {
                continue;
            }

            string key = ResolveQName(declaration, RequiredAttribute(declaration, "name"), "variable name");
            if (winners.TryGetValue(key, out XslElement? existing))
            {
                if (existing.Precedence == declaration.Precedence)
                {
                    throw XsltErrors.Error("XTSE0630", "The global variable or parameter " + key + " is declared twice with the same import precedence.");
                }

                if (existing.Precedence > declaration.Precedence)
                {
                    continue;
                }
            }

            winners[key] = declaration;
        }

        foreach (XslElement declaration in _declarations)
        {
            if (!declaration.IsXsl || declaration.LocalName is not ("variable" or "param"))
            {
                continue;
            }

            XdmQName name = BindingName(declaration);
            string key = name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
            if (!ReferenceEquals(winners[key], declaration))
            {
                continue;
            }

            SequenceType? type = declaration.Attr("as") is { } text ? ParseSequenceType(declaration, text) : null;
            var variable = new GlobalVariable(name, type ?? SequenceType.AnyItems)
            {
                CircularityError = new XdmQName("err", NamespaceUris.Err, "XTDE0640"),
            };
            _globalOf[declaration] = variable;
            if (IsRtfBinding(declaration))
            {
                _rtfGlobals.Add(LexicalKey(name));
            }

            if (declaration.LocalName == "param")
            {
                _program.Parameters[key] = new GlobalParameter(_hostGlobals.Count, type, IsRequired(declaration));
            }

            _hostGlobals.Add(new KeyValuePair<XdmQName, GlobalVariable>(name, variable));
        }

        _program.Globals = _hostGlobals.ConvertAll(pair => pair.Value).ToArray();
    }

    private readonly Dictionary<XslElement, GlobalVariable> _globalOf = new();
    private readonly HashSet<string> _rtfGlobals = new(StringComparer.Ordinal);

    private void CompileGlobal(XslElement declaration)
    {
        if (!_globalOf.TryGetValue(declaration, out GlobalVariable? variable))
        {
            return;
        }

        if (declaration.Attr("tunnel")?.Trim() is "yes" or "true" or "1")
        {
            throw XsltErrors.Error("XTSE0020", "A global parameter cannot be tunnel.");
        }

        var scope = new TemplateScope();
        if (declaration.LocalName == "param" && IsRequired(declaration))
        {
            variable.Init = new MissingParameterExpression(variable.Name.LocalName);
        }
        else
        {
            variable.Init = CompileBinding(declaration, scope, declaration.LocalName == "param" ? "XTTE0590" : "XTTE0570", "the variable $" + variable.Name.LocalName, out _);
        }

        variable.SlotCount = scope.SlotCount;
    }

    // ---- Bindings: xsl:variable, xsl:param, xsl:with-param (XSLT 2.0 §9) ----

    private static string RequiredAttribute(XslElement element, string name) =>
        element.Attr(name) ?? throw XsltErrors.Error("XTSE0010", "xsl:" + element.LocalName + " has no " + name + " attribute.");

    private static XdmQName BindingName(XslElement element) => ResolveName(element, RequiredAttribute(element, "name"), "name");

    private static bool IsRequired(XslElement element) => YesNo(element, "required", false);

    private static bool YesNo(XslElement element, string attribute, bool defaultValue)
    {
        string? text = element.Attr(attribute)?.Trim();
        return text switch
        {
            null => defaultValue,
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => throw XsltErrors.Error("XTSE0020", "The value '" + text + "' of the " + attribute + " attribute is not yes or no."),
        };
    }

    private SequenceType ParseSequenceType(XslElement at, string text) => XPathCompiler.CompileSequenceType(text, CreateStaticContext(at));

    /// <summary>
    /// The value of a binding: the <c>select</c> expression, or the content as a temporary tree when there is no <c>as</c>
    /// (or as a sequence when there is), converted to the declared type (XSLT 2.0 §9.3).
    /// </summary>
    private Expression CompileBinding(XslElement element, TemplateScope scope, string errorCode, string what, out SequenceType? type)
    {
        string? select = element.Attr("select");
        bool hasContent = false;
        foreach (XslNode child in element.Children)
        {
            if (child is not XslElement { IsXsl: true, LocalName: "fallback" })
            {
                hasContent = true;
            }
        }

        if (select is not null && hasContent)
        {
            throw XsltErrors.Error("XTSE0620", "xsl:" + element.LocalName + " has both a select attribute and content.");
        }

        type = element.Attr("as") is { } asText ? ParseSequenceType(element, asText) : null;
        Expression value;
        if (select is not null)
        {
            value = Xpath(element, select, scope);
        }
        else if (!hasContent)
        {
            value = type is null ? new ConstantExpression(StringValue.Of(string.Empty)) : ConstantExpression.Empty;
        }
        else
        {
            Expression content = Temporary(element.Children, scope);
            // The content of a variable is a temporary tree whose document node is made as if by xsl:document with validation="preserve": the
            // annotations of what it holds are kept (inferred from the suite, not read from the specification).
            value = type is null ? new DocumentConstructorExpression(content, WithStrip(_settings, false)) : content;
        }

        return type is null ? value : new TypedExpression(value, type, errorCode, what);
    }

    private TemplateParam CompileParam(XslElement element, TemplateScope scope, List<TemplateParam> earlier)
    {
        XdmQName name = BindingName(element);
        string key = name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
        foreach (TemplateParam other in earlier)
        {
            if (other.Key == key)
            {
                throw XsltErrors.Error("XTSE0580", "The parameter " + key + " is declared twice in one template.");
            }
        }

        bool tunnel = YesNo(element, "tunnel", false);
        bool required = IsRequired(element);
        if (required && (element.Attr("select") is not null || element.Children.Count > 0))
        {
            throw XsltErrors.Error("XTSE0010", "A required parameter has a select attribute or content.");
        }

        Expression? defaultValue = null;
        SequenceType? type;
        if (required)
        {
            type = element.Attr("as") is { } asText ? ParseSequenceType(element, asText) : null;
        }
        else
        {
            // A default that is given explicitly must convert to the declared type (XTTE0600); an implied empty default that does not match makes the parameter required (XTDE0610).
            bool explicitDefault = element.Attr("select") is not null || element.Children.Count > 0;
            defaultValue = CompileBinding(element, scope, explicitDefault ? "XTTE0600" : "XTDE0610", "the parameter $" + name.LocalName, out type);
        }

        int slot = scope.Push(name, type, IsRtfBinding(element));
        return new TemplateParam(key, slot, defaultValue, type, required, tunnel);
    }

    private WithParam[] CompileWithParams(XslElement element, int start, TemplateScope scope)
    {
        var result = new List<WithParam>();
        for (int i = start; i < element.Children.Count; i++)
        {
            if (element.Children[i] is not XslElement { IsXsl: true } child || child.LocalName is not ("with-param" or "fallback") || (child.LocalName == "fallback" && element.LocalName != "next-match"))
            {
                throw XsltErrors.Error("XTSE0010", "xsl:" + element.LocalName + " contains something other than xsl:with-param.");
            }

            if (child.LocalName == "fallback")
            {
                continue;
            }

            XdmQName name = BindingName(child);
            string key = name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
            foreach (WithParam other in result)
            {
                if (other.Key == key && other.Tunnel == YesNo(child, "tunnel", false))
                {
                    throw XsltErrors.Error("XTSE0670", "The parameter " + key + " is supplied twice.");
                }
            }

            result.Add(new WithParam(key, CompileBinding(child, scope, "XTTE0590", "the parameter $" + name.LocalName, out _), YesNo(child, "tunnel", false)));
        }

        return result.ToArray();
    }

    private NextRuleExpression CompileNextRule(XslElement element, TemplateScope scope) =>
        new NextRuleExpression(element.LocalName == "apply-imports", CompileWithParams(element, 0, scope));

    // ---- Sorting (XSLT 2.0 §13) ----

    private SortKey[] CompileSorts(XslElement element, TemplateScope scope, out int next)
    {
        var keys = new List<SortKey>();
        next = 0;
        while (next < element.Children.Count && element.Children[next] is XslElement { IsXsl: true, LocalName: "sort" } sort)
        {
            string? select = sort.Attr("select");
            if (select is not null && sort.Children.Count > 0)
            {
                throw XsltErrors.Error("XTSE1015", "xsl:sort has both a select attribute and content.");
            }

            if (sort.Attr("stable") is { } stable)
            {
                if (keys.Count > 0)
                {
                    throw XsltErrors.Error("XTSE1017", "Only the first xsl:sort of a sequence may have a stable attribute.");
                }

                if (!stable.Contains("{") && stable.Trim() is not ("yes" or "no"))
                {
                    throw XsltErrors.Error("XTSE0020", "The stable attribute of xsl:sort must be yes or no.");
                }
            }

            Expression key = select is not null
                ? FirstIfBackwardsCompatible(sort, Xpath(sort, select, scope))
                : sort.Children.Count > 0 ? Temporary(sort.Children, scope) : new ContextItemExpression();
            keys.Add(new SortKey(key, SortAvt(sort, "order", scope), SortAvt(sort, "data-type", scope), SortAvt(sort, "collation", scope)));
            next++;
        }

        return keys.ToArray();
    }

    private AvtExpression? SortAvt(XslElement sort, string attribute, TemplateScope scope) =>
        sort.Attr(attribute) is { } value ? new AvtExpression(CompileAvt(sort, value, scope)) : null;

    // ---- Instructions (XSLT 2.0 §6 to §11) ----

    /// <summary>The XSLT elements that XSLT 2.0 added to the instructions and that XSLT 1.0 does not have (XSLT 2.0 Appendix J).</summary>
    private static readonly HashSet<string> Xslt20Only = new(StringComparer.Ordinal)
    {
        "for-each-group", "perform-sort", "result-document", "analyze-string", "sequence", "namespace", "next-match", "document",
        "matching-substring", "non-matching-substring",
    };

    private Expression? CompileInstruction(XslElement element, TemplateScope scope)
    {
        if (IsXslt10(element) && Xslt20Only.Contains(element.LocalName))
        {
            // Not an XSLT 1.0 instruction: an error, or in forwards-compatible mode instantiated through its xsl:fallback (XSLT 1.0 §2.5, §15).
            return IsForwardsCompatible(element)
                ? CompileUnsupportedInstruction(element, scope)
                : throw XsltErrors.Error("XTSE0010", "xsl:" + element.LocalName + " is not an XSLT 1.0 instruction.");
        }

        switch (element.LocalName)
        {
            case "if":
                return new IfExpression(Xpath(element, RequiredAttribute(element, "test"), scope), CompileSequence(element.Children, scope), ConstantExpression.Empty);
            case "choose":
                return CompileChoose(element, scope);
            case "for-each":
                return CompileForEach(element, scope);
            case "for-each-group":
                return CompileForEachGroup(element, scope);
            case "perform-sort":
                return CompilePerformSort(element, scope);
            case "result-document":
                return CompileResultDocument(element, scope);
            case "analyze-string":
                return CompileAnalyzeString(element, scope);
            case "number":
                return CompileNumber(element, scope);
            case "call-template":
                return CompileCallTemplate(element, scope);
            case "sequence":
                return CompileSequenceInstruction(element, scope);
            case "copy-of":
                return CompileCopyOf(element, scope);
            case "copy":
                return CompileCopy(element, scope);
            case "element":
                return CompileElement(element, scope);
            case "attribute":
                return CompileAttribute(element, scope);
            case "comment":
                return new XslCommentExpression(ContentOrSelect(element, scope, out string commentSeparator), commentSeparator, _settings);
            case "processing-instruction":
                return new XslProcessingInstructionExpression(new AvtExpression(CompileAvt(element, RequiredAttribute(element, "name"), scope)), ContentOrSelect(element, scope, out string piSeparator), piSeparator, _settings);
            case "namespace":
                return new XslNamespaceExpression(new AvtExpression(CompileAvt(element, RequiredAttribute(element, "name"), scope)), ContentOrSelect(element, scope, out string nsSeparator), nsSeparator, _settings);
            case "next-match" or "apply-imports":
                return CompileNextRule(element, scope);
            case "message":
                return CompileMessage(element, scope);
            case "document":
                {
                    ValidationSpec documentSpec = ReadValidation(element, literal: false);
                    return Validated(element, documentSpec, new DocumentConstructorExpression(CompileSequence(element.Children, scope), SettingsFor(documentSpec)));
                }

            case "fallback":
                return null;
            case "param" or "with-param" or "sort" or "when" or "otherwise" or "variable" or "template" or "key" or "function" or "output" or "attribute-set" or "strip-space" or "preserve-space" or "decimal-format" or "include" or "import" or "import-schema" or "character-map" or "namespace-alias" or "matching-substring" or "non-matching-substring":
                throw XsltErrors.Error(element.LocalName switch { "include" => "XTSE0170", "import" => "XTSE0190", _ => "XTSE0010" }, "xsl:" + element.LocalName + " is not allowed here.");
            default:
                // An XSLT element that is not an instruction of this version is an error, except in forwards-compatible mode (§3.9).
                return IsForwardsCompatible(element)
                    ? CompileUnsupportedInstruction(element, scope)
                    : throw XsltErrors.Error("XTSE0010", "xsl:" + element.LocalName + " is not an XSLT instruction.");
        }
    }

    /// <summary>Instructions that build a string from <c>select</c> or content; the separator defaults to a space for <c>select</c> and to nothing for content.</summary>
    /// <summary>Compiles a sequence constructor that builds a temporary tree or value, where <c>xsl:result-document</c> is not allowed (§19.1).</summary>
    private TemporaryStateExpression Temporary(IReadOnlyList<XslNode> children, TemplateScope scope) => new TemporaryStateExpression(CompileSequence(children, scope));

    private static string ResolveAttributeSetName(XslElement at, string token)
    {
        try
        {
            return ResolveQName(at, token, "attribute set name");
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "XTSE0020")
        {
            throw XsltErrors.Error("XTSE0710", "'" + token + "' is not a valid attribute set name.");
        }
    }

    private Expression ContentOrSelect(XslElement element, TemplateScope scope, out string defaultSeparator)
    {
        string? select = element.Attr("select");
        if (select is not null && element.Children.Count > 0)
        {
            throw XsltErrors.Error(element.LocalName switch { "attribute" => "XTSE0840", "processing-instruction" => "XTSE0880", "namespace" => "XTSE0910", "comment" => "XTSE0940", _ => "XTSE0870" }, "xsl:" + element.LocalName + " has both a select attribute and content.");
        }

        defaultSeparator = select is not null ? " " : string.Empty;
        return select is not null ? Xpath(element, select, scope) : Temporary(element.Children, scope);
    }

    private Expression CompileChoose(XslElement element, TemplateScope scope)
    {
        var tests = new List<KeyValuePair<Expression, Expression>>();
        Expression otherwise = ConstantExpression.Empty;
        for (int i = 0; i < element.Children.Count; i++)
        {
            if (element.Children[i] is not XslElement { IsXsl: true } child)
            {
                throw XsltErrors.Error("XTSE0010", "xsl:choose contains text.");
            }

            if (child.LocalName == "when")
            {
                tests.Add(new KeyValuePair<Expression, Expression>(Xpath(child, RequiredAttribute(child, "test"), scope), CompileSequence(child.Children, scope)));
            }
            else if (child.LocalName == "otherwise" && i == element.Children.Count - 1 && tests.Count > 0)
            {
                otherwise = CompileSequence(child.Children, scope);
            }
            else if (child.LocalName == "fallback")
            {
                continue;
            }
            else
            {
                throw XsltErrors.Error("XTSE0010", "xsl:choose contains xsl:" + child.LocalName + " where xsl:when or a final xsl:otherwise is expected.");
            }
        }

        if (tests.Count == 0)
        {
            throw XsltErrors.Error("XTSE0010", "xsl:choose has no xsl:when.");
        }

        Expression result = otherwise;
        for (int i = tests.Count - 1; i >= 0; i--)
        {
            result = new IfExpression(tests[i].Key, tests[i].Value, result);
        }

        return result;
    }

    private ForEachExpression CompileForEach(XslElement element, TemplateScope scope)
    {
        Expression select = Xpath(element, RequiredAttribute(element, "select"), scope);
        SortKey[] sorts = CompileSorts(element, scope, out int first);
        Expression body = CompileSequence(first == 0 ? element.Children : new List<XslNode>(element.Children).GetRange(first, element.Children.Count - first), scope);
        return new ForEachExpression(select, sorts, body);
    }

    private PerformSortExpression CompilePerformSort(XslElement element, TemplateScope scope)
    {
        SortKey[] sorts = CompileSorts(element, scope, out int first);
        if (sorts.Length == 0)
        {
            throw XsltErrors.Error("XTSE0010", "xsl:perform-sort has no xsl:sort.");
        }

        var rest = new List<XslNode>(element.Children).GetRange(first, element.Children.Count - first);
        bool content = rest.Exists(n => n is not XslText t || t.Text.Trim().Length > 0);
        if (element.Attr("select") is { } select)
        {
            if (content)
            {
                throw XsltErrors.Error("XTSE1040", "xsl:perform-sort has both a select attribute and content.");
            }

            return new PerformSortExpression(Xpath(element, select, scope), sorts);
        }

        return new PerformSortExpression(CompileSequence(rest, scope), sorts);
    }

    private CallTemplateExpression CompileCallTemplate(XslElement element, TemplateScope scope)
    {
        string key = ResolveQName(element, RequiredAttribute(element, "name"), "template name");
        WithParam[] parameters = CompileWithParams(element, 0, scope);
        var supplied = new List<string>();
        foreach (WithParam parameter in parameters)
        {
            if (!parameter.Tunnel)
            {
                supplied.Add(parameter.Key);
            }
        }

        _callSites.Add(new CallSite(element, key, supplied));
        return new CallTemplateExpression(key, _program.NamedTemplates, parameters);
    }

    /// <summary>The static checks of <c>xsl:call-template</c> that need every template: it exists (XTSE0650), supplies only declared parameters (XTSE0680) and every required one (XTSE0690).</summary>
    private void CheckCallSites()
    {
        foreach (CallSite site in _callSites)
        {
            if (!_program.NamedTemplates.TryGetValue(site.Key, out NamedTemplate? template))
            {
                throw XsltErrors.Error("XTSE0650", "There is no template named " + site.Key + ".");
            }

            foreach (string name in site.Supplied)
            {
                // With a version below 2.0 a parameter the template does not declare is ignored (XSLT 2.0 §10.1.1).
                if (!(site.At.EffectiveVersion() < 2.0) && !Array.Exists(template.Body.Params, p => p.Key == name && !p.Tunnel))
                {
                    throw XsltErrors.Error("XTSE0680", "The template " + site.Key + " has no parameter " + name + ".");
                }
            }

            foreach (TemplateParam parameter in template.Body.Params)
            {
                if (parameter.Required && !parameter.Tunnel && !site.Supplied.Contains(parameter.Key))
                {
                    throw XsltErrors.Error("XTSE0690", "The required parameter " + parameter.Key + " of the template " + site.Key + " is not supplied.");
                }
            }
        }
    }

    private Expression CompileSequenceInstruction(XslElement element, TemplateScope scope)
    {
        string? select = element.Attr("select");

        // XSLT 2.0 §11.1: xsl:sequence has a select attribute and no content but xsl:fallback; a later version may allow a sequence constructor.
        if (element.EffectiveVersion() is not > 2.0)
        {
            if (select is null)
            {
                throw XsltErrors.Error("XTSE0010", "xsl:sequence has no select attribute.");
            }

            foreach (XslNode child in element.Children)
            {
                if (child is not XslElement { IsXsl: true, LocalName: "fallback" })
                {
                    throw XsltErrors.Error("XTSE0010", "xsl:sequence has content other than xsl:fallback.");
                }
            }
        }

        foreach (XslNode child in element.Children)
        {
            if (child is not XslElement { IsXsl: true, LocalName: "fallback" })
            {
                if (select is not null)
                {
                    throw XsltErrors.Error("XTSE0010", "xsl:sequence has both a select attribute and content.");
                }

                return CompileSequence(element.Children, scope);
            }
        }

        if (select is null)
        {
            return ConstantExpression.Empty;
        }

        Expression selected = Xpath(element, select, scope);

        // A call of a function whose result is converted like the caller's is a tail call (§10.3): the running call loops instead of recursing.
        if (_tail && _currentFunction is { } caller && selected is XsltFunctionCall call && call.Function.ReturnTypeKey == caller.ReturnTypeKey)
        {
            call.MakeTail();
        }

        return selected;
    }

    private Expression CompileCopyOf(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: false);
        Expression select = Xpath(element, RequiredAttribute(element, "select"), scope);
        bool copyNamespaces = YesNo(element, "copy-namespaces", true);
        return Validated(element, spec, new CopyOfExpression(select, new ConstructionSettings { Strip = spec.Strip, PreserveNamespaces = copyNamespaces, InheritNamespaces = true, XsltAttributes = true }, preservesTypes: spec.Mode == "preserve"));
    }

    private Expression CompileCopy(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: false);
        if (!YesNo(element, "inherit-namespaces", true))
        {
            throw new XsltNotImplementedException("inherit-namespaces=\"no\"");
        }

        Expression? sets = UseAttributeSets(element, "use-attribute-sets");
        Expression content = CompileSequence(element.Children, scope);
        return Validated(element, spec, new CopyExpression(sets is null ? content : new SequenceExpression(new[] { new WhenElementExpression(sets), content }), SettingsFor(spec), YesNo(element, "copy-namespaces", true)));
    }

    private Expression CompileElement(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: false);
        if (!YesNo(element, "inherit-namespaces", true))
        {
            throw new XsltNotImplementedException("inherit-namespaces=\"no\"");
        }

        var name = new XslName(
            new AvtExpression(CompileAvt(element, RequiredAttribute(element, "name"), scope)),
            element.Attr("namespace") is { } ns ? new AvtExpression(CompileAvt(element, ns, scope)) : null,
            element.Namespaces,
            isAttribute: false);
        Expression? elementSets = UseAttributeSets(element, "use-attribute-sets");
        Expression elementContent = CompileSequence(element.Children, scope);
        return Validated(element, spec, new XslElementExpression(name, elementSets is null ? elementContent : new SequenceExpression(new[] { elementSets, elementContent }), SettingsFor(spec)));
    }

    private Expression CompileAttribute(XslElement element, TemplateScope scope)
    {
        ValidationSpec spec = ReadValidation(element, literal: false);
        var name = new XslName(
            new AvtExpression(CompileAvt(element, RequiredAttribute(element, "name"), scope)),
            element.Attr("namespace") is { } ns ? new AvtExpression(CompileAvt(element, ns, scope)) : null,
            element.Namespaces,
            isAttribute: true);
        Expression content = ContentOrSelect(element, scope, out string defaultSeparator);
        Expression? separator = element.Attr("separator") is { } sep ? new AvtExpression(CompileAvt(element, sep, scope)) : null;
        return Validated(element, spec, new XslAttributeExpression(name, content, separator, defaultSeparator, SettingsFor(spec)));
    }

    private MessageExpression CompileMessage(XslElement element, TemplateScope scope)
    {
        // The message is a document node built from the items of the select expression, if any, then the content (XSLT 2.0 §17.1).
        string? select = element.Attr("select");
        Expression body = select is null
            ? Temporary(element.Children, scope)
            : element.Children.Count == 0
                ? Xpath(element, select, scope)
                : new SequenceExpression(new[] { Xpath(element, select, scope), Temporary(element.Children, scope) });
        Expression content = new DocumentConstructorExpression(body, _settings);

        if (element.Attr("terminate") is { } constant && constant.IndexOf('{') < 0 && constant.Trim() is not ("yes" or "no" or "true" or "false" or "1" or "0"))
        {
            throw XsltErrors.Error("XTSE0020", "The terminate value '" + constant + "' is not yes or no.");
        }

        Expression? terminate = element.Attr("terminate") is { } t ? new AvtExpression(CompileAvt(element, t, scope)) : null;
        return new MessageExpression(content, terminate);
    }
}

internal sealed partial class XsltCompiler
{
    // ---- Whitespace in source documents (XSLT 2.0 §4.3) ----

    private void CompileWhitespaceDeclaration(XslElement declaration, int order)
    {
        bool strip = declaration.LocalName == "strip-space";
        string elements = RequiredAttribute(declaration, "elements");
        string[] tokens = elements.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
        foreach (string token in tokens)
        {
            string? uri;
            string? local;
            int colon = token.IndexOf(':');
            if (token == "*")
            {
                uri = null;
                local = null;
            }
            else if (colon < 0)
            {
                uri = declaration.Inherited("xpath-default-namespace")?.Trim() ?? string.Empty;
                local = token;
            }
            else
            {
                string prefix = token.Substring(0, colon);
                string rest = token.Substring(colon + 1);
                local = rest == "*" ? null : rest;
                if (prefix == "*")
                {
                    if (local is null)
                    {
                        throw XsltErrors.Error("XTSE0010", "'" + token + "' is not a name test.");
                    }

                    uri = null;
                }
                else if (!declaration.Namespaces.TryGetValue(prefix, out uri) || uri.Length == 0)
                {
                    throw XsltErrors.Error("XTSE0280", "The prefix of '" + token + "' is not bound to a namespace.");
                }
            }

            if (local is not null && (local.Length == 0 || local.IndexOf(':') >= 0 || local.IndexOf('*') >= 0))
            {
                throw XsltErrors.Error("XTSE0010", "'" + token + "' is not a name test.");
            }

            _program.Whitespace.Add(new StripRule(uri, local, strip, declaration.Precedence, order));
        }
    }
}

internal sealed partial class XsltCompiler
{
    // ---- Attribute sets (XSLT 2.0 §10.2) ----

    private readonly List<KeyValuePair<XslElement, string>> _attributeSetReferences = new();

    /// <summary>The names in a <c>use-attribute-sets</c> attribute, as Clark names; null if the attribute is absent.</summary>
    private string[]? AttributeSetNames(XslElement element, string attribute, bool inXslNamespace)
    {
        string? value = inXslNamespace ? element.AttrInXsl(attribute) : element.Attr(attribute);
        if (value is null)
        {
            return null;
        }

        string[] tokens = value.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            tokens[i] = ResolveAttributeSetName(element, tokens[i]);
            _attributeSetReferences.Add(new KeyValuePair<XslElement, string>(element, tokens[i]));
        }

        return tokens;
    }

    /// <summary>Compiles the <c>use-attribute-sets</c> attribute of an instruction (<c>xsl:use-attribute-sets</c> on a literal result element) to the expression that yields the attributes, or null if there is none.</summary>
    private UseAttributeSetsExpression? UseAttributeSets(XslElement element, string attribute, bool inXslNamespace = false)
    {
        string[]? names = AttributeSetNames(element, attribute, inXslNamespace);
        return names is null || names.Length == 0 ? null : new UseAttributeSetsExpression(names, _program.AttributeSets);
    }

    private void CompileAttributeSet(XslElement declaration, int order)
    {
        string key = ResolveQName(declaration, RequiredAttribute(declaration, "name"), "attribute set name");
        string[] uses = AttributeSetNames(declaration, "use-attribute-sets", inXslNamespace: false) ?? Array.Empty<string>();
        foreach (XslNode child in declaration.Children)
        {
            if (child is not XslElement { IsXsl: true, LocalName: "attribute" })
            {
                throw XsltErrors.Error("XTSE0010", "xsl:attribute-set contains something other than xsl:attribute.");
            }
        }

        var scope = new TemplateScope();
        Expression body = CompileSequence(declaration.Children, scope);
        _program.AttributeSets.Add(key, new AttributeSetDeclaration(body, scope.SlotCount, uses, declaration.Precedence, order));
    }

    /// <summary>Every attribute set that is used exists (XTSE0710) and no set uses itself, directly or not (XTSE0720).</summary>
    private void CheckAttributeSets()
    {
        foreach (KeyValuePair<XslElement, string> reference in _attributeSetReferences)
        {
            if (!_program.AttributeSets.Contains(reference.Value))
            {
                throw XsltErrors.Error("XTSE0710", "There is no attribute set named " + reference.Value + ".");
            }
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, List<AttributeSetDeclaration>> set in _program.AttributeSets.All)
        {
            VisitAttributeSet(set.Key, new List<string>(), done);
        }
    }

    private void VisitAttributeSet(string name, List<string> path, HashSet<string> done)
    {
        if (done.Contains(name))
        {
            return;
        }

        if (path.Contains(name))
        {
            throw XsltErrors.Error("XTSE0720", "The attribute set " + name + " uses itself.");
        }

        path.Add(name);
        foreach (KeyValuePair<string, List<AttributeSetDeclaration>> set in _program.AttributeSets.All)
        {
            if (set.Key != name)
            {
                continue;
            }

            foreach (AttributeSetDeclaration declaration in set.Value)
            {
                foreach (string used in declaration.Uses)
                {
                    VisitAttributeSet(used, path, done);
                }
            }
        }

        path.RemoveAt(path.Count - 1);
        done.Add(name);
    }
}
