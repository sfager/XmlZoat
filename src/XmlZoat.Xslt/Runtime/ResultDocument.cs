using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Serialization;

namespace XmlZoat.Xslt.Runtime;

/// <summary>A final result tree made by <c>xsl:result-document</c>, with the serialization parameters that apply to it.</summary>
internal sealed class ResultTree
{
    public ResultTree(string uri, NodeItem root, SerializationOptions options)
    {
        Uri = uri;
        Root = root;
        Options = options;
    }

    public string Uri { get; }

    public NodeItem Root { get; }

    public SerializationOptions Options { get; }
}

/// <summary><c>xsl:result-document</c> (XSLT 2.0 §19.1): builds a final result tree from its content and records it under its URI; the instruction itself returns the empty sequence.</summary>
internal sealed class ResultDocumentExpression : Expression
{
    private static readonly string[] YesNo = { "omit-xml-declaration", "indent", "escape-uri-attributes", "include-content-type", "undeclare-prefixes", "byte-order-mark" };

    private readonly Expression? _href;
    private readonly Expression? _format;
    private readonly KeyValuePair<string, Expression>[] _attributes;
    private readonly Expression _content;
    private readonly ConstructionSettings _settings;
    private readonly Func<Expression, Expression>? _validate;
    private readonly OutputTable _outputs;
    private readonly Func<string, string> _resolveName;
    private readonly Func<string, string> _cdataNames;
    private readonly Func<string, string[]> _mapNames;

    public ResultDocumentExpression(
        Expression? href,
        Expression? format,
        KeyValuePair<string, Expression>[] attributes,
        Expression content,
        ConstructionSettings settings,
        Func<Expression, Expression>? validate,
        OutputTable outputs,
        Func<string, string> resolveName,
        Func<string, string> cdataNames,
        Func<string, string[]> mapNames)
    {
        _href = href;
        _format = format;
        _attributes = attributes;
        _content = content;
        _settings = settings;
        _validate = validate;
        _outputs = outputs;
        _resolveName = resolveName;
        _cdataNames = cdataNames;
        _mapNames = mapNames;
    }

    public override Expression[] Children => new[] { _content };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        RunState state = RunState.Of(context);
        if (state.TemporaryDepth > 0)
        {
            throw XsltErrors.Error("XTDE1480", "xsl:result-document is evaluated while a temporary tree is being constructed.");
        }

        string uri = _href?.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string format = string.Empty;
        if (_format?.EvaluateItem(context)?.GetStringValue().Trim() is { } lexical)
        {
            try
            {
                format = _resolveName(lexical);
            }
            catch (XmlZoatException)
            {
                throw XsltErrors.Error("XTDE1460", "The format '" + lexical + "' of xsl:result-document is not a QName.");
            }

            if (!_outputs.Contains(format))
            {
                throw XsltErrors.Error("XTDE1460", "The format '" + lexical + "' of xsl:result-document names no xsl:output declaration.");
            }
        }

        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        string[]? maps = null;
        foreach (KeyValuePair<string, Expression> attribute in _attributes)
        {
            string value = attribute.Value.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
            switch (attribute.Key)
            {
                case "cdata-section-elements":
                    overrides[attribute.Key] = _cdataNames(value);
                    break;
                case "use-character-maps":
                    maps = _mapNames(value);
                    break;
                case "output-version":
                    overrides["version"] = value;
                    break;
                case "method":
                    string method = value.Trim();
                    overrides[attribute.Key] = method is "xml" or "html" or "xhtml" or "text" ? method : _resolveName(method);
                    break;
                default:
                    if (Array.IndexOf(YesNo, attribute.Key) >= 0)
                    {
                        string flag = value.Trim();
                        if (flag is not ("yes" or "no"))
                        {
                            throw XsltErrors.Error("XTDE0030", "The " + attribute.Key + " attribute of xsl:result-document must be yes or no.");
                        }

                        value = flag;
                    }

                    overrides[attribute.Key] = value;
                    break;
            }
        }

        string? baseUri = context.StaticBaseUri;
        if (baseUri is not null && Uri.TryCreate(baseUri, UriKind.Absolute, out Uri? absolute) && Uri.TryCreate(absolute, uri, out Uri? resolved))
        {
            baseUri = resolved.AbsoluteUri;
        }

        var settings = new ConstructionSettings { Strip = _settings.Strip, PreserveNamespaces = _settings.PreserveNamespaces, InheritNamespaces = _settings.InheritNamespaces, XsltAttributes = _settings.XsltAttributes, BaseUri = baseUri };
        Expression document = new DocumentConstructorExpression(_content, settings);
        NodeItem root = (NodeItem)(_validate is null ? document : _validate(document)).EvaluateItem(context)!;

        foreach (ResultTree existing in state.Results)
        {
            if (existing.Uri == uri)
            {
                throw XsltErrors.Error("XTDE1490", "Two result trees are written to the URI '" + uri + "'.");
            }
        }

        state.Results.Add(new ResultTree(uri, root, _outputs.Options(format, overrides, maps, root, explicitResult: true)));
        return SequenceIterator.Empty;
    }
}

/// <summary>Evaluates its operand in temporary output state (XSLT 2.0 §19.1), where <c>xsl:result-document</c> is an error (XTDE1480).</summary>
internal sealed class TemporaryStateExpression : Expression, IContentWriter
{
    private readonly Expression _inner;

    public TemporaryStateExpression(Expression inner) => _inner = inner;

    public override Expression[] Children => new[] { _inner };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink)
    {
        RunState state = RunState.Of(context);
        state.TemporaryDepth++;
        try
        {
            ConstructorSupport.WriteContent(_inner, context, sink);
        }
        finally
        {
            state.TemporaryDepth--;
        }
    }

    public override SequenceIterator Iterate(DynamicContext context)
    {
        RunState state = RunState.Of(context);
        state.TemporaryDepth++;
        try
        {
            return SequenceIterator.Of(_inner.Iterate(context).ToArray());
        }
        finally
        {
            state.TemporaryDepth--;
        }
    }
}
