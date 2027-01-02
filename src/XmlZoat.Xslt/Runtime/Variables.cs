using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// <c>xsl:variable</c> in a sequence constructor (XSLT 2.0 §9.3): evaluates the value once, binds it to a frame slot, and
/// evaluates the instructions that follow, which are the scope of the variable.
/// </summary>
internal sealed class LetExpression : Expression, ISequenceWriter
{
    private readonly int _slot;
    private readonly Expression _value;
    private readonly Expression _body;

    public LetExpression(int slot, Expression value, Expression body)
    {
        _slot = slot;
        _value = value;
        _body = body;
    }

    public override Expression[] Children => new[] { _value, _body };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item[] value = _value.Iterate(context).ToArray();
        context.Variables[_slot] = new SequenceValue(value);
        return _body.Iterate(context);
    }

    /// <inheritdoc />
    public void WriteContent(DynamicContext context, ConstructionSink sink)
    {
        context.Variables[_slot] = new SequenceValue(_value.Iterate(context).ToArray());
        ConstructorSupport.WriteSequence(_body, context, sink);
    }
}

/// <summary>
/// Converts the value of an expression to the declared type of a variable, parameter or template result by the
/// function conversion rules (XSLT 2.0 §5.7.3), raising the error <c>code</c> if it does not match.
/// </summary>
internal sealed class TypedExpression : Expression
{
    private readonly Expression _inner;
    private readonly SequenceType _type;
    private readonly string _code;
    private readonly string _what;

    public TypedExpression(Expression inner, SequenceType type, string code, string what)
    {
        _inner = inner;
        _type = type;
        _code = code;
        _what = what;
    }

    public override SequenceType StaticType => _type;

    public override Expression[] Children => new[] { _inner };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    /// <summary>Whether every item matches as it stands and there are as many as allowed (XPath 2.0 §3.1.5: such items are not converted).</summary>
    private static bool IsAlready(Item[] items, SequenceType type)
    {
        if (type.Item is not { } expected || (items.Length == 0 ? !type.AllowsZero : items.Length > 1 && !type.AllowsMany))
        {
            return false;
        }

        // A node is atomized for an atomic type, so only a value can be one already.
        bool atomic = expected is AtomicItemType or NumericItemType;
        foreach (Item item in items)
        {
            if ((atomic && item is not AtomicValue) || !expected.Matches(item))
            {
                return false;
            }
        }

        return true;
    }

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(Convert(_inner.Iterate(context).ToSharedArray(), _type, _code, _what, context));

    /// <summary>Converts <paramref name="items"/> to <paramref name="type"/>, or raises <paramref name="code"/>. Returns <paramref name="items"/> itself if converting would change nothing.</summary>
    public static Item[] Convert(Item[] items, SequenceType type, string code, string what, DynamicContext context)
    {
        if (IsAlready(items, type))
        {
            return items;
        }

        try
        {
            return new ArgumentConversion(new ConstantExpression(items), type).Iterate(context).ToArray();
        }
        catch (XmlZoatException ex)
        {
            throw XsltErrors.Error(code, "The value of " + what + " does not match its declared type: " + ex.Message);
        }
    }
}

/// <summary>A parameter of a template (XSLT 2.0 §9.2): its frame slot, how its default is computed, and its declared type.</summary>
internal sealed class TemplateParam
{
    public TemplateParam(string key, int slot, Expression? defaultValue, SequenceType? type, bool required, bool tunnel)
    {
        Key = key;
        Slot = slot;
        Default = defaultValue;
        Type = type;
        Required = required;
        Tunnel = tunnel;
    }

    /// <summary>The expanded name in Clark notation.</summary>
    public string Key { get; }

    public int Slot { get; }

    /// <summary>The default value, already converted to <see cref="Type"/>; null for a required parameter.</summary>
    public Expression? Default { get; }

    public SequenceType? Type { get; }

    public bool Required { get; }

    public bool Tunnel { get; }
}

/// <summary>The value of one <c>xsl:with-param</c>, evaluated in the caller.</summary>
internal readonly struct ParamArgument
{
    public ParamArgument(string key, Item[] value, bool tunnel = false)
    {
        Tunnel = tunnel;
        Key = key;
        Value = value;
    }

    public string Key { get; }

    public Item[] Value { get; }

    public bool Tunnel { get; }
}

/// <summary>An <c>xsl:with-param</c> of a call (XSLT 2.0 §10.1.1).</summary>
internal sealed class WithParam
{
    public WithParam(string key, Expression value, bool tunnel)
    {
        Key = key;
        Value = value;
        Tunnel = tunnel;
    }

    public string Key { get; }

    public Expression Value { get; }

    public bool Tunnel { get; }

    /// <summary>Evaluates the parameters of a call in the focus of the caller.</summary>
    public static ParamArgument[]? Evaluate(WithParam[] parameters, DynamicContext context)
    {
        if (parameters.Length == 0)
        {
            return null;
        }

        var result = new ParamArgument[parameters.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new ParamArgument(parameters[i].Key, parameters[i].Value.Iterate(context).ToSharedArray(), parameters[i].Tunnel);
        }

        return result;
    }
}

/// <summary>Enters a template body: makes its frame, binds its parameters and evaluates it.</summary>
internal static class TemplateEntry
{
    /// <summary>
    /// Evaluates <paramref name="body"/> in a new frame. The focus is <paramref name="node"/> at <paramref name="position"/> of
    /// <paramref name="size"/>, or the focus of the caller when <paramref name="node"/> is null (<c>xsl:call-template</c>, which also
    /// leaves the current template rule and mode unchanged, XSLT 2.0 §10.1). Tunnel parameters of the caller are passed on, with
    /// those of <paramref name="arguments"/> added (§10.1.2).
    /// </summary>
    public static void Invoke(DynamicContext context, TemplateBody body, ParamArgument[]? arguments, NodeItem? node, int position, int size, List<Item>? results, TemplateRule? rule = null, RuleSet? rules = null, ConstructionSink? sink = null)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        using (context.EnterDepth())
        {
            var caller = context.Host as TemplateState;
            Dictionary<string, Item[]>? tunnels = TemplateState.Merge(caller?.Tunnels, arguments);
            DynamicContext frame = context.CreateFrame(body.SlotCount);
            if (node is not null)
            {
                frame.SetFocus(node, position, size);
                frame.Host = new TemplateState(rule, rules, tunnels);
            }
            else
            {
                if (context.HasFocus)
                {
                    frame.RestoreFocus(context.SaveFocus());
                }

                frame.Host = ReferenceEquals(tunnels, caller?.Tunnels) ? caller : new TemplateState(caller?.Rule, caller?.Rules, tunnels);
            }

            BindParameters(frame, body, arguments, tunnels);
            if (sink is not null)
            {
                ConstructorSupport.WriteSequence(body.Expression, frame, sink);
                return;
            }

            SequenceIterator content = body.Expression.Iterate(frame);
            while (content.MoveNext())
            {
                results!.Add(content.Current);
            }
        }
    }

    private static void BindParameters(DynamicContext frame, TemplateBody body, ParamArgument[]? arguments, Dictionary<string, Item[]>? tunnels)
    {
        foreach (TemplateParam parameter in body.Params)
        {
            Item[]? value = null;
            if (parameter.Tunnel)
            {
                if (tunnels is not null && tunnels.TryGetValue(parameter.Key, out Item[]? passed))
                {
                    value = parameter.Type is null ? passed : TypedExpression.Convert(passed, parameter.Type, "XTTE0590", "the parameter " + parameter.Key, frame);
                }
            }
            else if (arguments is not null)
            {
                foreach (ParamArgument argument in arguments)
                {
                    if (!argument.Tunnel && argument.Key == parameter.Key)
                    {
                        value = parameter.Type is null ? argument.Value : TypedExpression.Convert(argument.Value, parameter.Type, "XTTE0590", "the parameter " + parameter.Key, frame);
                        break;
                    }
                }
            }

            if (value is null)
            {
                if (parameter.Default is null)
                {
                    throw XsltErrors.Error("XTDE0700", "No value was supplied for the required parameter " + parameter.Key + ".");
                }

                value = parameter.Default.Iterate(frame).ToArray();
            }

            frame.Variables[parameter.Slot] = new SequenceValue(value);
        }
    }
}

/// <summary>
/// What a running template body knows about how it was invoked: the current template rule and its rule set, which
/// <c>xsl:next-match</c>, <c>xsl:apply-imports</c> and <c>mode="#current"</c> use (XSLT 2.0 §6.6, §6.7), and the tunnel
/// parameters in effect (§10.1.2). Immutable; a new one is made for each invocation.
/// </summary>
internal sealed class TemplateState
{
    public TemplateState(TemplateRule? rule, RuleSet? rules, Dictionary<string, Item[]>? tunnels)
    {
        Rule = rule;
        Rules = rules;
        Tunnels = tunnels;
    }

    /// <summary>The current template rule; null when the body was not started by a template rule.</summary>
    public TemplateRule? Rule { get; }

    /// <summary>The rules of the current mode; null for the default mode when no rule has applied.</summary>
    public RuleSet? Rules { get; }

    public Dictionary<string, Item[]>? Tunnels { get; }

    /// <summary>The same state with no current template rule, as inside <c>xsl:for-each</c>.</summary>
    public TemplateState WithoutRule() => new(null, Rules, Tunnels);

    /// <summary>The current mode as a Clark name, empty for the default mode.</summary>
    public string Mode => Rules?.Name ?? string.Empty;

    /// <summary>The tunnel parameters of the caller plus the tunnel arguments of a call; the caller's set itself if there are none.</summary>
    public static Dictionary<string, Item[]>? Merge(Dictionary<string, Item[]>? inherited, ParamArgument[]? arguments)
    {
        if (arguments is null)
        {
            return inherited;
        }

        Dictionary<string, Item[]>? merged = inherited;
        foreach (ParamArgument argument in arguments)
        {
            if (!argument.Tunnel)
            {
                continue;
            }

            if (ReferenceEquals(merged, inherited))
            {
                merged = inherited is null ? new Dictionary<string, Item[]>(StringComparer.Ordinal) : new Dictionary<string, Item[]>(inherited, StringComparer.Ordinal);
            }

            merged![argument.Key] = argument.Value;
        }

        return merged;
    }
}

/// <summary>The default of a required global parameter: nothing, so a run that did not supply it fails (XSLT 2.0 §9.5, XTDE0050).</summary>
internal sealed class MissingParameterExpression : Expression
{
    private readonly string _name;

    public MissingParameterExpression(string name) => _name = name;

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context) =>
        throw XsltErrors.Error("XTDE0050", "No value was supplied for the required stylesheet parameter $" + _name + ".");
}
