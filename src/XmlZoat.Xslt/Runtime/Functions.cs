using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>A stylesheet function (<c>xsl:function</c>, XSLT 2.0 §10.3). The body is filled in after every signature is registered, so functions can call each other.</summary>
internal sealed class XsltFunction
{
    public XsltFunction(XdmQName name, SequenceType[] parameterTypes, SequenceType? returnType, string returnTypeKey)
    {
        Name = name;
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
        ReturnTypeKey = returnTypeKey;
    }

    public XdmQName Name { get; }

    /// <summary>The declared type of each parameter; <c>item()*</c> where there is no <c>as</c> attribute.</summary>
    public SequenceType[] ParameterTypes { get; }

    /// <summary>The declared result type, or null for <c>item()*</c>.</summary>
    public SequenceType? ReturnType { get; }

    /// <summary>The normalized text of the <c>as</c> attribute. Two functions with the same key convert their result alike, which is what lets a call between them be a tail call.</summary>
    public string ReturnTypeKey { get; }

    /// <summary>The body, not yet converted to <see cref="ReturnType"/> (the call does that); null until compiled.</summary>
    public Expression? Body { get; set; }

    /// <summary>The size of the frame one call needs: the parameters, then the variables bound in the body.</summary>
    public int SlotCount { get; set; }
}

/// <summary>
/// A call of a stylesheet function (XSLT 2.0 §10.3.1). Each call runs in a fresh frame with no focus, no current template rule and no
/// tunnel parameters, and counts against the depth guard. A call in tail position (the last instruction of a function whose result
/// type is the same as the caller's) returns a <see cref="TailCall"/> instead, and the call that is running the caller loops, so a
/// tail recursion of any depth runs in constant stack and constant depth.
/// </summary>
internal sealed class XsltFunctionCall : Expression
{
    private readonly XsltFunction _function;
    private readonly Expression[] _arguments;

    public XsltFunctionCall(XsltFunction function, Expression[] arguments)
    {
        _function = function;
        _arguments = arguments;
    }

    public XsltFunction Function => _function;

    /// <summary>True when the call is the last thing a function body does. Set once, by the compiler, before the program is used.</summary>
    public bool IsTail { get; private set; }

    public void MakeTail() => IsTail = true;

    public override SequenceType StaticType => IsTail ? SequenceType.AnyItems : _function.ReturnType ?? SequenceType.AnyItems;

    public override Expression[] Children => _arguments;

    /// <summary>The body is compiled after its callers, so a call is never pre-evaluated.</summary>
    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var values = new Item[_arguments.Length][];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = _arguments[i].Iterate(context).ToSharedArray();
        }

        if (IsTail)
        {
            return SequenceIterator.Of(new Item[] { new TailCall(_function, values) });
        }

        return SequenceIterator.Of(Run(context, _function, values));
    }

    private static Item[] Run(DynamicContext context, XsltFunction function, Item[][] arguments)
    {
        // The current group is empty inside a stylesheet function (XSLT 2.0 §5.4.2).
        RunState runState = RunState.Of(context);
        CurrentGroup? savedGroup = runState.Group;
        runState.Group = null;
        string[]? savedCaptures = runState.Captures;
        runState.Captures = null;
        try
        {
            return RunCore(context, function, arguments);
        }
        finally
        {
            runState.Group = savedGroup;
            runState.Captures = savedCaptures;
        }
    }

    private static Item[] RunCore(DynamicContext context, XsltFunction function, Item[][] arguments)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        using (context.EnterDepth())
        {
            List<Item>? before = null;
            XsltFunction current = function;
            while (true)
            {
                DynamicContext frame = context.CreateFrame(current.SlotCount);
                frame.Host = null;
                for (int i = 0; i < arguments.Length; i++)
                {
                    frame.Variables[i] = new SequenceValue(arguments[i]);
                }

                Item[] result = current.Body!.Iterate(frame).ToArray();
                if (result.Length > 0 && result[result.Length - 1] is TailCall tail)
                {
                    // What the body produced before its last instruction comes first in the result, whatever the tail call returns.
                    before ??= new List<Item>();
                    for (int i = 0; i < result.Length - 1; i++)
                    {
                        before.Add(result[i]);
                    }

                    current = tail.Function;
                    arguments = tail.Arguments;
                    continue;
                }

                if (before is not null)
                {
                    before.AddRange(result);
                    result = before.ToArray();
                }

                return function.ReturnType is null
                    ? result
                    : TypedExpression.Convert(result, function.ReturnType, "XTTE0780", "the result of the function " + function.Name.ClarkName, context);
            }
        }
    }
}

/// <summary>A request for the running function call to call <see cref="Function"/> next. It never leaves <see cref="XsltFunctionCall"/>: only the last instruction of a function body can produce one.</summary>
internal sealed class TailCall : Item
{
    public TailCall(XsltFunction function, Item[][] arguments)
    {
        Function = function;
        Arguments = arguments;
    }

    public XsltFunction Function { get; }

    public Item[][] Arguments { get; }

    public override ItemKind Kind => ItemKind.Function;

    public override string GetStringValue() => string.Empty;
}
