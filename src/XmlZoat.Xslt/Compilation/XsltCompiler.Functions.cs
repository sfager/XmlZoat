using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Functions;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

internal sealed partial class XsltCompiler
{
    /// <summary>The variable that holds the item <c>current()</c> returns while an expression is evaluated.</summary>
    private static readonly XdmQName CurrentName = new(string.Empty, "urn:xmlzoat:current", "item");

    /// <summary>The functions of a stylesheet expression: the core library, the XSLT functions and the stylesheet's own.</summary>
    private readonly FunctionLibrary _functions = new(StandardFunctions.Library);

    /// <summary>The functions of a <c>use-when</c> expression (XSLT 2.0 §3.12): the core library and the availability functions.</summary>
    private readonly FunctionLibrary _useWhenFunctions = new(StandardFunctions.Library);

    private readonly Dictionary<XslElement, XsltFunction> _functionOf = new();

    /// <summary>The default namespace (<c>xmlns=</c>) of the element whose expression is being compiled, which <c>element-available</c> applies to an unprefixed name.</summary>
    private string _defaultNamespace = string.Empty;

    /// <summary>True while the instruction being compiled is the last thing that a function body does, so that a function call there can be a tail call.</summary>
    private bool _tail;

    private XsltFunction? _currentFunction;

    private void RegisterXsltFunctions()
    {
        foreach (FunctionLibrary library in new[] { _functions, _useWhenFunctions })
        {
            FunctionLibrary functions = library;
            Register(functions, "system-property", 1, 1, (a, c) => new SystemPropertyExpression(a[0], c.Snapshot(), c.Level == LanguageLevel.XPath10));
            Register(functions, "function-available", 1, 2, (a, c) => new AvailabilityExpression(AvailabilityExpression.Kind.Function, a[0], a.Length > 1 ? a[1] : null, c.Snapshot(), string.Empty, functions, c.Level));
            Register(functions, "element-available", 1, 1, (a, c) => new AvailabilityExpression(AvailabilityExpression.Kind.Element, a[0], null, c.Snapshot(), _defaultNamespace, functions, c.Level));
            Register(functions, "type-available", 1, 1, (a, c) => new AvailabilityExpression(AvailabilityExpression.Kind.Type, a[0], null, c.Snapshot(), string.Empty, functions, c.Level, c.FindImportedType));
        }

        MsxslFunctions.RegisterAll(_functions);
        Register(_functions, "key", 2, 3, (a, c) => new KeyExpression(a[0], c.XPath10Compatibility ? new CompatibilityKeyValuesExpression(a[1]) : a[1], a.Length > 2 ? a[2] : null, _program.Keys, c.Snapshot()));
        Register(_functions, "current", 0, 0, (_, c) => new CurrentItemExpression(CurrentSlot(c)));
        Register(_functions, "document", 1, 2, (a, c) => new DocumentExpression(a[0], a.Length > 1 ? a[1] : null, c.BaseUri, _program.Whitespace));
        Register(_functions, "doc", 1, 1, (a, c) => new StylesheetDocExpression(a[0], c.BaseUri, _program.Whitespace));
        Register(_functions, "static-base-uri", 0, 0, (_, c) => c.BaseUri is { } baseUri ? new ConstantExpression(new StringValue(baseUri, BuiltInTypes.AnyURI)) : new ConstantExpression(Array.Empty<Item>()));
        Register(_functions, "format-number", 2, 3, (a, c) => new FormatNumberExpression(c.XPath10Compatibility || c.Level == LanguageLevel.XPath10 ? new CompatibilityArgumentExpression(a[0], CompatibilityArgumentExpression.Target.Double, allowsZero: false) : a[0], a[1], a.Length > 2 ? a[2] : null, _program.DecimalFormats, c.Snapshot()));
        RegisterDateFormat("format-dateTime", DateKind.DateTime);
        RegisterDateFormat("format-date", DateKind.Date);
        RegisterDateFormat("format-time", DateKind.Time);

        Register(_functions, "regex-group", 1, 1, (a, _) => new RegexGroupExpression(a[0]));
        Register(_functions, "current-group", 0, 0, (_, _) => _inPattern ? throw XsltErrors.Error("XTSE1060", "current-group() cannot be used in a pattern.") : new CurrentGroupExpression());
        Register(_functions, "current-grouping-key", 0, 0, (_, _) => _inPattern ? throw XsltErrors.Error("XTSE1070", "current-grouping-key() cannot be used in a pattern.") : new CurrentGroupingKeyExpression());
        Register(_functions, "generate-id", 0, 1, (a, _) => new GenerateIdExpression(a.Length > 0 ? a[0] : null));

        Register(_functions, "unparsed-entity-uri", 1, 1, (a, _) => new UnparsedEntityExpression(a[0], "XTDE1370"));
        Register(_functions, "unparsed-entity-public-id", 1, 1, (a, _) => new UnparsedEntityExpression(a[0], "XTDE1380"));
    }

    private void RegisterDateFormat(string name, DateKind kind)
    {
        Register(_functions, name, 2, 2, (a, _) => new FormatDateExpression(kind, a));
        Register(_functions, name, 5, 5, (a, _) => new FormatDateExpression(kind, a));
    }

    /// <summary>The XSLT functions XSLT 1.0 has (XSLT 1.0 §12, §15), with the arities it allows.</summary>
    private static readonly Dictionary<string, int[]> Xslt10Functions = new(StringComparer.Ordinal)
    {
        ["system-property"] = new[] { 1, 1 },
        ["function-available"] = new[] { 1, 1 },
        ["element-available"] = new[] { 1, 1 },
        ["key"] = new[] { 2, 2 },
        ["current"] = new[] { 0, 0 },
        ["document"] = new[] { 1, 2 },
        ["format-number"] = new[] { 2, 3 },
        ["generate-id"] = new[] { 0, 1 },
        ["unparsed-entity-uri"] = new[] { 1, 1 },
    };

    private static void Register(FunctionLibrary library, string name, int minArity, int maxArity, FunctionFactory factory)
    {
        library.Register(new FunctionDefinition(new XdmQName(string.Empty, NamespaceUris.Fn, name), minArity, maxArity, LanguageLevel.Xslt20, factory, LanguageLevel.Xslt20));
        if (Xslt10Functions.TryGetValue(name, out int[]? arity10) && arity10[0] <= maxArity && minArity <= arity10[1])
        {
            // XSLT 1.0 mode compiles expressions at the XPath 1.0 level, where these are the only XSLT functions.
            library.Register(new FunctionDefinition(new XdmQName(string.Empty, NamespaceUris.Fn, name), Math.Max(minArity, arity10[0]), Math.Min(maxArity, arity10[1]), LanguageLevel.XPath10, factory, LanguageLevel.XPath10));
        }
    }

    private static int CurrentSlot(StaticContext context)
    {
        int code = NamePool.Shared.Allocate(CurrentName.NamespaceUri, CurrentName.LocalName);
        foreach (StaticContext.ExternalVariable variable in context.ExternalVariables)
        {
            if (variable.NameCode == code)
            {
                return variable.Slot;
            }
        }

        throw XsltErrors.Error("XTDE1360", "current() cannot be used in this expression.");
    }

    // ---- xsl:function (XSLT 2.0 §10.3) ----

    /// <summary>The atomic type of an imported schema whose constructor function has the name <paramref name="name"/>, or null.</summary>
    private XmlZoat.Core.Types.SchemaType? ConstructorFunctionOf(XdmQName name)
    {
        foreach (XmlZoat.Expressions.Compilation.IImportedSchema schema in _importedSchemas)
        {
            if (schema.FindType(name.NamespaceUri, name.LocalName) is { Variety: XmlZoat.Core.Types.TypeVariety.Atomic } type)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Registers the signature of every stylesheet function, so that any expression can call any function whatever the order (§10.3).</summary>
    private void DeclareFunctions()
    {
        var winners = new Dictionary<string, XslElement>(StringComparer.Ordinal);
        foreach (XslElement declaration in _declarations)
        {
            if (!declaration.IsXsl || declaration.LocalName != "function")
            {
                continue;
            }

            XdmQName name = FunctionName(declaration);
            int arity = 0;
            foreach (XslNode child in declaration.Children)
            {
                if (child is XslElement { IsXsl: true, LocalName: "param" })
                {
                    arity++;
                }
                else
                {
                    break;
                }
            }

            if (arity == 1 && ConstructorFunctionOf(name) is not null)
            {
                // The constructor function of an atomic type of an imported schema has the name of the type (type-functions-0503; the clash is inferred from the test).
                throw XsltErrors.Error("XTSE0770", "The function " + name.ClarkName + " has the name of the constructor function of a type of an imported schema.");
            }

            string key = name.ClarkName + "#" + arity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (winners.TryGetValue(key, out XslElement? existing))
            {
                if (existing.Precedence == declaration.Precedence)
                {
                    throw XsltErrors.Error("XTSE0770", "The function " + name.ClarkName + " with " + arity.ToString(System.Globalization.CultureInfo.InvariantCulture) + " parameters is declared twice with the same import precedence.");
                }

                if (existing.Precedence > declaration.Precedence)
                {
                    continue;
                }
            }

            winners[key] = declaration;
        }

        foreach (XslElement declaration in winners.Values)
        {
            Declare(declaration);
        }
    }

    private static XdmQName FunctionName(XslElement declaration)
    {
        string lexical = RequiredAttribute(declaration, "name");
        XdmQName name = ResolveName(declaration, lexical, "function name");
        if (name.NamespaceUri.Length == 0)
        {
            throw XsltErrors.Error("XTSE0740", "The function name '" + lexical + "' has no prefix, so it is in no namespace.");
        }

        return name;
    }

    private void Declare(XslElement declaration)
    {
        XdmQName name = FunctionName(declaration);
        _ = YesNo(declaration, "override", true);
        var types = new List<SequenceType>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (XslNode child in declaration.Children)
        {
            if (child is not XslElement { IsXsl: true, LocalName: "param" } parameter)
            {
                break;
            }

            CheckFunctionParam(parameter, seen);
            types.Add(parameter.Attr("as") is { } text ? ParseSequenceType(parameter, text) : SequenceType.AnyItems);
        }

        SequenceType? returnType = declaration.Attr("as") is { } returns ? ParseSequenceType(declaration, returns) : null;
        string returnKey = ReturnKey(declaration);
        var function = new XsltFunction(name, types.ToArray(), returnType, returnKey);
        _functionOf[declaration] = function;
        SequenceType[] parameterTypes = function.ParameterTypes;
        _functions.Register(new FunctionDefinition(
            name,
            parameterTypes.Length,
            parameterTypes.Length,
            LanguageLevel.Xslt20,
            (args, _) =>
            {
                var converted = new Expression[args.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    converted[i] = args[i].StaticType.IsSubtypeOf(parameterTypes[i])
                        ? args[i]
                        : new TypedExpression(args[i], parameterTypes[i], "XTTE0790", "argument " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " of the function " + name.ClarkName);
                }

                return new XsltFunctionCall(function, converted);
            },
            LanguageLevel.Xslt20));

        static string ReturnKey(XslElement e) => (e.Attr("as") ?? string.Empty).Replace(" ", string.Empty);
    }

    private static void CheckFunctionParam(XslElement parameter, HashSet<string> seen)
    {
        XdmQName name = BindingName(parameter);
        if (!seen.Add(name.ClarkName))
        {
            throw XsltErrors.Error("XTSE0580", "The parameter " + name.ClarkName + " is declared twice in one function.");
        }

        if (parameter.Attr("select") is not null || parameter.Children.Count > 0)
        {
            throw XsltErrors.Error("XTSE0760", "A parameter of a stylesheet function has a default value.");
        }

        if (parameter.Attr("tunnel") is not null)
        {
            throw XsltErrors.Error("XTSE0020", "A parameter of a stylesheet function has a tunnel attribute.");
        }

        if (parameter.Attr("required") is not null)
        {
            throw XsltErrors.Error("XTSE0090", "A parameter of a stylesheet function has a required attribute, which XSLT 2.0 does not allow.");
        }
    }

    /// <summary>Compiles the body of a function once every signature is known.</summary>
    private void CompileFunction(XslElement declaration)
    {
        if (!_functionOf.TryGetValue(declaration, out XsltFunction? function))
        {
            return;
        }

        var scope = new TemplateScope();
        int first = 0;
        while (first < declaration.Children.Count && declaration.Children[first] is XslElement { IsXsl: true, LocalName: "param" } parameter)
        {
            scope.Push(BindingName(parameter), function.ParameterTypes[first]);
            first++;
        }

        XsltFunction? savedFunction = _currentFunction;
        _currentFunction = function;
        _tail = true;
        try
        {
            function.Body = CompileSequence(first == 0 ? declaration.Children : new List<XslNode>(declaration.Children).GetRange(first, declaration.Children.Count - first), scope);
        }
        finally
        {
            _tail = false;
            _currentFunction = savedFunction;
        }

        function.SlotCount = scope.SlotCount;
    }

    // ---- xsl:key (XSLT 2.0 §16.3) ----

    private void CompileKey(XslElement declaration)
    {
        string name = ResolveQName(declaration, RequiredAttribute(declaration, "name"), "key name");
        string match = RequiredAttribute(declaration, "match");
        string? use = declaration.Attr("use");
        bool hasContent = false;
        foreach (XslNode child in declaration.Children)
        {
            if (child is not XslElement { IsXsl: true, LocalName: "fallback" })
            {
                hasContent = true;
            }
        }

        ICollation? collation = null;
        if (declaration.Attr("collation") is { } collationUri)
        {
            string trimmed = collationUri.Trim();
            string absolute = UriResolver.IsAbsolute(trimmed) ? trimmed : declaration.BaseUri is { } baseUri && UriResolver.IsAbsolute(baseUri) ? UriResolver.Resolve(trimmed, baseUri) : trimmed;
            collation = CreateStaticContext(declaration).Collations.Find(absolute) ?? throw XsltErrors.Error("XTSE1210", "The collation '" + collationUri + "' of xsl:key is not known.");
            if (collation.Uri == CodepointCollation.CollationUri)
            {
                collation = null;
            }
        }

        var scope = new TemplateScope();
        PatternAlternative[] patterns = CompilePattern(declaration, match, scope);
        Expression? content = hasContent ? Temporary(declaration.Children, scope) : null;
        if ((use is null) == !hasContent || (use is not null && hasContent))
        {
            throw XsltErrors.Error("XTSE1205", "xsl:key has " + (use is null ? "neither a use attribute nor content." : "both a use attribute and content."));
        }

        Expression useExpression = content ?? Xpath(declaration, use!, scope);
        if (declaration.EffectiveVersion() < 2.0)
        {
            // A number or boolean is keyed by its string too, as XPath 1.0 compared them (XSLT 2.0 §16.3).
            useExpression = new CompatibilityKeyValuesExpression(useExpression);
        }

        _program.Keys.Add(name, new KeyDefinition(patterns, useExpression, scope.SlotCount), collation);
    }

    // ---- xsl:decimal-format (XSLT 2.0 §16.4.1) ----

    private static readonly string[] DecimalFormatCharacters = { "decimal-separator", "grouping-separator", "percent", "per-mille", "zero-digit", "digit", "pattern-separator", "minus-sign" };

    private readonly List<XslElement> _decimalFormatDeclarations = new();

    /// <summary>Builds every decimal format before any expression is compiled, because <c>format-number</c> reads them.</summary>
    private void DeclareDecimalFormats()
    {
        foreach (XslElement declaration in _declarations)
        {
            if (declaration.IsXsl && declaration.LocalName == "decimal-format")
            {
                if (declaration.Attr("name") is { } name)
                {
                    ResolveQName(declaration, name, "decimal format name");
                }

                _decimalFormatDeclarations.Add(declaration);
            }
        }

        ResolveDecimalFormats();
    }

    /// <summary>
    /// Builds the decimal formats from their declarations: for each property the value from the declaration of highest import
    /// precedence wins, and two declarations of that precedence that give it different values are an error (XTSE1290).
    /// </summary>
    private void ResolveDecimalFormats()
    {
        var names = new List<string>();
        foreach (XslElement declaration in _decimalFormatDeclarations)
        {
            string name = declaration.Attr("name") is { } text ? ResolveQName(declaration, text, "decimal format name") : string.Empty;
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        foreach (string name in names)
        {
            var format = new DecimalFormat();
            foreach (string property in new[] { "decimal-separator", "grouping-separator", "percent", "per-mille", "zero-digit", "digit", "pattern-separator", "minus-sign", "infinity", "NaN" })
            {
                // Only the declarations of the highest import precedence that set this property count, and they must agree.
                int precedence = -1;
                foreach (XslElement declaration in _decimalFormatDeclarations)
                {
                    if (DecimalFormatName(declaration) == name && declaration.Attr(property) is not null && declaration.Precedence > precedence)
                    {
                        precedence = declaration.Precedence;
                    }
                }

                string? value = null;
                foreach (XslElement declaration in _decimalFormatDeclarations)
                {
                    if (DecimalFormatName(declaration) != name || declaration.Precedence != precedence || declaration.Attr(property) is not { } candidate)
                    {
                        continue;
                    }

                    if (value is not null && value != candidate)
                    {
                        throw XsltErrors.Error("XTSE1290", "Two xsl:decimal-format declarations of " + (name.Length == 0 ? "the default format" : name) + " give " + property + " different values.");
                    }

                    value = candidate;
                }

                if (value is not null)
                {
                    SetDecimalFormatProperty(format, property, value);
                }
            }

            CheckDecimalFormat(format, name);
            _program.DecimalFormats.Set(name, format);
        }
    }

    private static string DecimalFormatName(XslElement declaration) =>
        declaration.Attr("name") is { } text ? ResolveQName(declaration, text, "decimal format name") : string.Empty;

    private static void SetDecimalFormatProperty(DecimalFormat format, string property, string value)
    {
        switch (property)
        {
            case "infinity":
                format.Infinity = value;
                return;
            case "NaN":
                format.NaN = value;
                return;
        }

        if (value.Length != 1)
        {
            throw XsltErrors.Error("XTSE0020", "The value '" + value + "' of the " + property + " attribute of xsl:decimal-format is not a single character.");
        }

        char c = value[0];
        switch (property)
        {
            case "decimal-separator":
                format.DecimalSeparator = c;
                break;
            case "grouping-separator":
                format.GroupingSeparator = c;
                break;
            case "percent":
                format.Percent = c;
                break;
            case "per-mille":
                format.PerMille = c;
                break;
            case "zero-digit":
                if (!char.IsDigit(c) || char.GetNumericValue(c) != 0)
                {
                    throw XsltErrors.Error("XTSE1295", "The zero-digit '" + value + "' is not a Unicode digit with the value zero.");
                }

                format.ZeroDigit = c;
                break;
            case "digit":
                format.Digit = c;
                break;
            case "pattern-separator":
                format.PatternSeparator = c;
                break;
            default:
                format.MinusSign = c;
                break;
        }
    }

    /// <summary>The characters that have a role in a picture string must differ (XSLT 2.0 §16.4.1, XTSE1300).</summary>
    private static void CheckDecimalFormat(DecimalFormat format, string name)
    {
        char[] roles = { format.DecimalSeparator, format.GroupingSeparator, format.Percent, format.PerMille, format.Digit, format.PatternSeparator, format.ZeroDigit };
        for (int i = 0; i < roles.Length; i++)
        {
            for (int j = i + 1; j < roles.Length; j++)
            {
                if (roles[i] == roles[j])
                {
                    throw XsltErrors.Error("XTSE1300", "The decimal format " + (name.Length == 0 ? "(default)" : name) + " uses the character '" + roles[i] + "' for two purposes.");
                }
            }

            if (i < roles.Length - 1 && format.IsZeroDigitFamily(roles[i]))
            {
                throw XsltErrors.Error("XTSE1300", "The decimal format " + (name.Length == 0 ? "(default)" : name) + " uses the digit '" + roles[i] + "' for another purpose.");
            }
        }
    }
}
