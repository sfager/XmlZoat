using System;
using System.Collections.Generic;
using System.Threading;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.XPath;

/// <summary>
/// One run of an <see cref="XPathExecutable"/>: the context item and the variables, then the result. An evaluator is cheap to create and is not
/// thread-safe; use one per run.
/// </summary>
public sealed class XPathEvaluator
{
    private readonly XPathExecutable _executable;
    private readonly Dictionary<int, XdmValue> _variables = new();
    private XdmItem? _contextItem;

    internal XPathEvaluator(XPathExecutable executable) => _executable = executable;

    /// <summary>Sets the context item (XPath 2.0 §2.1.2): the item that <c>.</c> and a leading <c>/</c> refer to.</summary>
    /// <returns>This evaluator.</returns>
    public XPathEvaluator WithContextItem(XdmItem item)
    {
        _contextItem = item ?? throw new ArgumentNullException(nameof(item));
        return this;
    }

    /// <summary>Supplies the value of a variable that was declared in <see cref="XPathOptions.Variables"/>.</summary>
    /// <returns>This evaluator.</returns>
    /// <exception cref="ArgumentException">The variable was not declared when the expression was compiled.</exception>
    public XPathEvaluator WithVariable(XdmQName name, XdmValue value)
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

        throw new ArgumentException("The variable " + name.ClarkName + " was not declared in XPathOptions.Variables.", nameof(name));
    }

    /// <summary>Evaluates the expression (XPath 2.0 §2.2.3, dynamic evaluation phase).</summary>
    /// <param name="cancellationToken">Cancels the run; it then throws <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="XmlZoatDynamicException">The expression has a dynamic error (for example <c>FOAR0001</c>, or <c>XPDY0002</c> for a missing context item or variable value).</exception>
    public XdmValue Evaluate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (KeyValuePair<XdmQName, int> declared in _executable.Variables)
        {
            if (!_variables.ContainsKey(declared.Value))
            {
                throw new XmlZoatDynamicException(XmlZoat.Core.Errors.ErrorCodes.XPDY0002, "No value was supplied for the variable $" + declared.Key.LocalName + ".");
            }
        }

        DynamicContext dynamic = _executable.Compiled.CreateDynamicContext();
        dynamic.CancellationToken = cancellationToken;
        foreach (KeyValuePair<int, XdmValue> v in _variables)
        {
            dynamic.Variables[v.Key] = new SequenceValue(v.Value.ToItems());
        }

        if (_contextItem is not null)
        {
            dynamic.SetFocus(_contextItem.Item, 1, 1);
        }

        return XdmValue.From(_executable.Compiled.Evaluate(dynamic));
    }
}
