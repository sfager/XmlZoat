using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// A function declared in a prolog (XQuery 1.0 §4.15). The body is filled in after every signature is
/// registered, so functions can call each other and themselves.
/// </summary>
internal sealed class UserFunction
{
    public UserFunction(XdmQName name, SequenceType[] parameterTypes, SequenceType returnType)
    {
        Name = name;
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
    }

    public XdmQName Name { get; }

    public SequenceType[] ParameterTypes { get; }

    /// <summary>The module that declared the function.</summary>
    public object? Owner { get; set; }

    public SequenceType ReturnType { get; }

    /// <summary>The body, already converted to the return type; null until compiled.</summary>
    public Expression? Body { get; set; }

    /// <summary>The size of the frame one call needs: the parameters, then the variables bound in the body.</summary>
    public int SlotCount { get; set; }
}

/// <summary>
/// A call of a user-declared function (XQuery 1.0 §3.1.5). Each call runs in a fresh frame with no focus,
/// and counts against the evaluation depth guard, so unbounded recursion raises a catchable error.
/// </summary>
internal sealed class UserFunctionCall : Expression
{
    private readonly UserFunction _function;
    private readonly Expression[] _arguments;

    public UserFunctionCall(UserFunction function, Expression[] arguments)
    {
        _function = function;
        _arguments = arguments;
    }

    public UserFunction Function => _function;

    public override SequenceType StaticType => _function.ReturnType;

    public override Expression[] Children => _arguments;

    /// <summary>The body is compiled after its callers, so a call is never pre-evaluated.</summary>
    protected override Dependencies LocalDependencies => Dependencies.Variables;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var values = new Item[_arguments.Length][];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = _arguments[i].Iterate(context).ToSharedArray();
        }

        using (context.EnterDepth())
        {
            DynamicContext frame = context.CreateFrame(_function.SlotCount);
            for (int i = 0; i < values.Length; i++)
            {
                frame.Variables[i] = new SequenceValue(values[i]);
            }

            return SequenceIterator.Of(_function.Body!.Iterate(frame).ToArray());
        }
    }
}

/// <summary>A variable declared in a prolog: its initializer, or the host-supplied slot of an external variable (XQuery 1.0 §4.14).</summary>
internal sealed class GlobalVariable
{
    public GlobalVariable(XdmQName name, SequenceType type)
    {
        Name = name;
        Type = type;
    }

    public XdmQName Name { get; }

    public SequenceType Type { get; set; }

    /// <summary>The initializing expression, already checked against the declared type; null for an external variable.</summary>
    public Expression? Init { get; set; }

    public int SlotCount { get; set; }

    /// <summary>The error raised when the variable depends on itself; null means the XQuery one, XQST0054.</summary>
    public XdmQName? CircularityError { get; set; }

    /// <summary>For an external variable, the slot of the host-supplied value in the root frame, or -1 if the host supplied none.</summary>
    public int ExternalSlot { get; set; } = -1;

    /// <summary>The module that declared the variable, which decides who can see it (XQuery 1.0 §4.14).</summary>
    public object? Owner { get; set; }
}

/// <summary>A reference to a variable declared in the prolog, read through the dynamic context so functions can see it.</summary>
internal sealed class GlobalVariableReference : Expression
{
    private readonly int _index;
    private readonly SequenceType _type;

    public GlobalVariableReference(int index, SequenceType type)
    {
        _index = index;
        _type = type;
    }

    public override SequenceType StaticType => _type;

    protected override Dependencies LocalDependencies => Dependencies.Variables;

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(context.GetGlobal(_index));
}
