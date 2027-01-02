using System.Text.RegularExpressions;
using System;
using System.Collections.Generic;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

internal sealed partial class XsltCompiler
{
    /// <summary>True while a match pattern compiles, where <c>current-group()</c> is a static error (XTSE1060).</summary>
    private bool _inPattern;

    private static void CheckGroupPattern(string text)
    {
        var alternatives = new List<XmlZoat.Expressions.Parsing.AstNode>();
        Flatten(XmlZoat.Expressions.Parsing.XPathParser.Parse(text, new XmlZoat.Expressions.Parsing.ParserOptions { Level = XmlZoat.Expressions.Parsing.LanguageLevel.Xslt20 }), alternatives);
        foreach (XmlZoat.Expressions.Parsing.AstNode alternative in alternatives)
        {
            CheckPattern(alternative, text, strict: false);
        }
    }

    private TextConstructorExpression CompileNumber(XslElement element, TemplateScope scope)
    {
        string? value = element.Attr("value");
        if (value is not null && (element.Attr("select") is not null || element.Attr("level") is not null || element.Attr("count") is not null || element.Attr("from") is not null))
        {
            throw XsltErrors.Error("XTSE0975", "xsl:number has a value attribute with select, level, count or from.");
        }

        NumberLevel level = (element.Attr("level")?.Trim()) switch
        {
            null or "single" => NumberLevel.Single,
            "multiple" => NumberLevel.Multiple,
            "any" => NumberLevel.Any,
            _ => throw XsltErrors.Error("XTSE0020", "The level of xsl:number must be single, multiple or any."),
        };
        ScopedPattern? count = PatternOf(element, "count", scope);
        ScopedPattern? from = PatternOf(element, "from", scope);
        if (element.Attr("lang") is { } staticLang && staticLang.IndexOf('{') < 0 && !NumberExpression.IsLanguage(staticLang))
        {
            throw XsltErrors.Error("XTSE0020", "The lang attribute of xsl:number is not a valid language.");
        }

        Expression? Avt(string name) => element.Attr(name) is { } text ? new AvtExpression(CompileAvt(element, text, scope)) : null;
        var number = new NumberExpression(
            value is null ? null : Xpath(element, value, scope),
            element.Attr("select") is { } select ? Xpath(element, select, scope) : null,
            level,
            count,
            from,
            Avt("format"),
            Avt("ordinal"),
            Avt("grouping-separator"),
            Avt("grouping-size"),
            Avt("lang"),
            Avt("letter-value"),
            element.EffectiveVersion() < 2.0);
        return new TextConstructorExpression(number, _settings);
    }

    // Functions whose value for a node cannot change during a transformation, and the node tests that look like calls. A prefixed name
    // is a stylesheet or extension function, which may return something else next time.
    private static readonly HashSet<string> StableCalls = new(StringComparer.Ordinal)
    {
        "node", "text", "comment", "processing-instruction", "element", "attribute", "document-node", "schema-element", "schema-attribute",
        "and", "or", "id", "key", "current", "not", "true", "false", "boolean", "position", "last", "count", "sum", "exists", "empty",
        "data", "string", "number", "name", "local-name", "namespace-uri", "root", "lang", "concat", "contains", "starts-with",
        "ends-with", "string-length", "normalize-space", "substring", "substring-before", "substring-after", "translate",
        "upper-case", "lower-case", "matches", "floor", "ceiling", "round",
    };

    private static bool IsStablePattern(string text)
    {
        foreach (Match call in Regex.Matches(text, @"([^\s()\[\]/|,=<>!+*$@'""]+)\s*\("))
        {
            if (!StableCalls.Contains(call.Groups[1].Value))
            {
                return false;
            }
        }

        return true;
    }

    private ScopedPattern? PatternOf(XslElement element, string attribute, TemplateScope scope)
    {
        if (element.Attr(attribute) is not { } text)
        {
            return null;
        }

        CheckGroupPattern(text);

        // A pattern with no variable reference is compiled as a pattern, as it matches the root of any tree and has its own current(); one with a reference sees the local variables of the instruction.
        if (text.IndexOf('$') < 0)
        {
            return new ScopedPattern(CompilePattern(element, text, scope), IsStablePattern(text));
        }

        _inPattern = true;
        try
        {
            return new ScopedPattern(Xpath(element, text, scope));
        }
        finally
        {
            _inPattern = false;
        }
    }

    private AnalyzeStringExpression CompileAnalyzeString(XslElement element, TemplateScope scope)
    {
        Expression select = Xpath(element, RequiredAttribute(element, "select"), scope);
        Expression regex = new AvtExpression(CompileAvt(element, RequiredAttribute(element, "regex"), scope));
        Expression? flags = element.Attr("flags") is { } flagText ? new AvtExpression(CompileAvt(element, flagText, scope)) : null;
        Expression? matching = null;
        Expression? nonMatching = null;
        bool matchingSeen = false;
        bool nonMatchingSeen = false;
        bool fallbackSeen = false;
        foreach (XslNode child in element.Children)
        {
            if (child is XslText text)
            {
                if (text.Text.Trim().Length > 0)
                {
                    throw XsltErrors.Error("XTSE0010", "xsl:analyze-string has text content.");
                }

                continue;
            }

            var node = (XslElement)child;
            if (node is { IsXsl: true, LocalName: "matching-substring" } && !matchingSeen && !nonMatchingSeen && !fallbackSeen)
            {
                matchingSeen = true;
                matching = CompileSequence(node.Children, scope);
            }
            else if (node is { IsXsl: true, LocalName: "non-matching-substring" } && !nonMatchingSeen && !fallbackSeen)
            {
                nonMatchingSeen = true;
                nonMatching = CompileSequence(node.Children, scope);
            }
            else if (node is { IsXsl: true, LocalName: "fallback" })
            {
                fallbackSeen = true;
            }
            else
            {
                throw XsltErrors.Error("XTSE0010", "xsl:analyze-string has an unexpected child " + node.LocalName + ".");
            }
        }

        if (!matchingSeen && !nonMatchingSeen)
        {
            throw XsltErrors.Error("XTSE1130", "xsl:analyze-string has neither xsl:matching-substring nor xsl:non-matching-substring.");
        }

        return new AnalyzeStringExpression(select, regex, flags, matching, nonMatching);
    }

    private ForEachGroupExpression CompileForEachGroup(XslElement element, TemplateScope scope)
    {
        Expression select = Xpath(element, RequiredAttribute(element, "select"), scope);
        string? groupBy = element.Attr("group-by");
        string? adjacent = element.Attr("group-adjacent");
        string? starting = element.Attr("group-starting-with");
        string? ending = element.Attr("group-ending-with");
        int given = (groupBy is null ? 0 : 1) + (adjacent is null ? 0 : 1) + (starting is null ? 0 : 1) + (ending is null ? 0 : 1);
        if (given != 1)
        {
            throw XsltErrors.Error("XTSE1080", "xsl:for-each-group must have exactly one of group-by, group-adjacent, group-starting-with and group-ending-with.");
        }

        if (element.Attr("collation") is not null && groupBy is null && adjacent is null)
        {
            throw XsltErrors.Error("XTSE1090", "The collation attribute of xsl:for-each-group needs group-by or group-adjacent.");
        }

        GroupingMethod method = groupBy is not null ? GroupingMethod.By : adjacent is not null ? GroupingMethod.Adjacent : starting is not null ? GroupingMethod.StartingWith : GroupingMethod.EndingWith;
        Expression? key = groupBy is not null ? Xpath(element, groupBy, scope) : adjacent is not null ? Xpath(element, adjacent, scope) : null;
        ScopedPattern? patterns = PatternOf(element, starting is not null ? "group-starting-with" : "group-ending-with", scope);

        Expression? collation = element.Attr("collation") is { } uri ? new AvtExpression(CompileAvt(element, uri, scope)) : null;
        SortKey[] sorts = CompileSorts(element, scope, out int first);
        Expression body = CompileSequence(first == 0 ? element.Children : new List<XslNode>(element.Children).GetRange(first, element.Children.Count - first), scope);
        return new ForEachGroupExpression(select, method, key, patterns, collation, sorts, body);
    }
}
