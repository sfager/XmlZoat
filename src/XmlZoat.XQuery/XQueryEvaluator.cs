using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Serialization;

namespace XmlZoat.XQuery;

/// <summary>
/// One run of an <see cref="XQueryExecutable"/>: the context item and the external variables, then the result as a
/// value or as serialized text. An evaluator is cheap to create and is not thread-safe; use one per run.
/// </summary>
public sealed class XQueryEvaluator
{
    private readonly XQueryExecutable _executable;
    private readonly Dictionary<int, XdmValue> _variables = new();
    private XdmItem? _contextItem;

    internal XQueryEvaluator(XQueryExecutable executable) => _executable = executable;

    /// <summary>Sets the context item (XQuery 1.0 §2.1.2): the item that <c>.</c> and a leading <c>/</c> refer to.</summary>
    /// <returns>This evaluator.</returns>
    public XQueryEvaluator WithContextItem(XdmItem item)
    {
        _contextItem = item ?? throw new ArgumentNullException(nameof(item));
        return this;
    }

    /// <summary>Supplies the value of an external variable that was declared in <see cref="XQueryOptions.ExternalVariables"/>.</summary>
    /// <returns>This evaluator.</returns>
    /// <exception cref="ArgumentException">The variable was not declared when the query was compiled.</exception>
    public XQueryEvaluator WithVariable(XdmQName name, XdmValue value)
    {
        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        foreach (KeyValuePair<XdmQName, int> v in _executable.Variables)
        {
            if (v.Key.Equals(name))
            {
                _variables[v.Value] = value;
                return this;
            }
        }

        throw new ArgumentException("The variable " + name.ClarkName + " was not declared in XQueryOptions.ExternalVariables.", nameof(name));
    }

    /// <summary>Evaluates the query.</summary>
    /// <param name="cancellationToken">Cancels the run; it then throws <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="XmlZoatDynamicException">The query has a dynamic error (for example <c>FOAR0001</c>, or <c>XPDY0002</c> for a missing external value).</exception>
    public XdmValue Evaluate(CancellationToken cancellationToken = default) => XdmValue.From(Run(cancellationToken));

    /// <summary>Evaluates the query and serializes the result with the parameters of its own <c>declare option output:...</c> declarations.</summary>
    public void Serialize(TextWriter writer) => Serialize(writer, null, default);

    /// <summary>
    /// Evaluates the query and serializes the result (Serialization 1.0). The parameters are those of the query's
    /// <c>declare option output:...</c> declarations, replaced by <paramref name="parameters"/>.
    /// </summary>
    /// <param name="writer">Where to write.</param>
    /// <param name="parameters">Serialization parameters by local name, such as <c>indent</c> = <c>yes</c>, or null.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="XmlZoatSerializationException">A parameter is invalid, or the result cannot be serialized (for example <c>SENR0001</c> for a lone attribute).</exception>
    public void Serialize(TextWriter writer, IReadOnlyDictionary<string, string>? parameters, CancellationToken cancellationToken)
    {
        if (writer is null)
        {
            throw new ArgumentNullException(nameof(writer));
        }

        Serializer.Write(Run(parameters, cancellationToken, out SerializationOptions options), writer, options);
    }

    /// <summary>Like <see cref="Serialize(TextWriter, IReadOnlyDictionary{string, string}?, CancellationToken)"/> with the query's own parameters.</summary>
    public void Serialize(Stream stream) => Serialize(stream, null, default);

    /// <summary>Like <see cref="Serialize(TextWriter, IReadOnlyDictionary{string, string}?, CancellationToken)"/>, but encodes the result with the <c>encoding</c> parameter, and a byte order mark if asked for.</summary>
    public void Serialize(Stream stream, IReadOnlyDictionary<string, string>? parameters, CancellationToken cancellationToken)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        Serializer.Write(Run(parameters, cancellationToken, out SerializationOptions options), stream, options);
    }

    /// <summary>Evaluates the query and returns the serialized result as a string.</summary>
    public string SerializeToString(IReadOnlyDictionary<string, string>? parameters = null, CancellationToken cancellationToken = default)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        Serialize(writer, parameters, cancellationToken);
        return writer.ToString();
    }

    private Item[] Run(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CompiledExpression compiled = _executable.Compiled;
        DynamicContext dynamic = compiled.CreateDynamicContext();
        dynamic.CancellationToken = cancellationToken;
        foreach (KeyValuePair<int, XdmValue> v in _variables)
        {
            dynamic.Variables[v.Key] = new SequenceValue(v.Value.ToItems());
        }

        // A variable the prolog declares external needs a value (XQuery 1.0 §4.12); the host may leave an undeclared one out.
        foreach (GlobalVariable g in compiled.Globals)
        {
            if (g.Init is null && g.ExternalSlot >= 0 && !_variables.ContainsKey(g.ExternalSlot))
            {
                throw new XmlZoatDynamicException(XmlZoat.Core.Errors.ErrorCodes.XPDY0002, "No value was supplied for the external variable $" + g.Name.LocalName + ".");
            }
        }

        if (_contextItem is not null)
        {
            dynamic.SetFocus(_contextItem.Item, 1, 1);
        }

        return compiled.Evaluate(dynamic);
    }

    private Item[] Run(IReadOnlyDictionary<string, string>? overrides, CancellationToken cancellationToken, out SerializationOptions options)
    {
        // Resolve the parameters first, so an invalid one fails before the query runs.
        var parameters = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<XdmQName, string> option in _executable.Compiled.Options)
        {
            if (option.Key.NamespaceUri == SerializationOptions.ParameterNamespace)
            {
                parameters.Add(new KeyValuePair<string, string>(option.Key.LocalName, option.Value));
            }
        }

        if (overrides is not null)
        {
            parameters.AddRange(overrides);
        }

        options = SerializationOptions.FromParameters(parameters);
        return Run(cancellationToken);
    }
}
