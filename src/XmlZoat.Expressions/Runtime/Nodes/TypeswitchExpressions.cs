using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// <c>typeswitch</c> (XQuery 1.0 §3.12.1). The operand is evaluated once; the first <c>case</c> whose sequence type
/// the value matches is chosen, binding its variable to the whole value, otherwise the <c>default</c> clause.
/// </summary>
internal sealed class TypeswitchExpression : Expression
{
    private readonly Expression _operand;
    private readonly SequenceType[] _types;
    private readonly int[] _slots;
    private readonly Expression[] _results;

    /// <param name="operand">The switched expression.</param>
    /// <param name="types">The case types; the default clause comes last and has no type (null).</param>
    /// <param name="slots">The variable slot of each clause, or -1.</param>
    /// <param name="results">The result expression of each clause, the default last.</param>
    public TypeswitchExpression(Expression operand, SequenceType?[] types, int[] slots, Expression[] results)
    {
        _operand = operand;
        _types = types!;
        _slots = slots;
        _results = results;
    }

    public override SequenceType StaticType
    {
        get
        {
            SequenceType result = _results[0].StaticType;
            for (int i = 1; i < _results.Length; i++)
            {
                SequenceType next = _results[i].StaticType;
                if (result.Item is null)
                {
                    result = next.WithOccurrence(allowsZero: true, next.AllowsMany);
                }
                else if (next.Item is null)
                {
                    result = result.WithOccurrence(allowsZero: true, result.AllowsMany);
                }
                else
                {
                    result = new SequenceType(SequenceExpression.Union(result.Item, next.Item), result.AllowsZero || next.AllowsZero, result.AllowsMany || next.AllowsMany);
                }
            }

            return result;
        }
    }

    public override Expression[] Children
    {
        get
        {
            var all = new Expression[_results.Length + 1];
            all[0] = _operand;
            _results.CopyTo(all, 1);
            return all;
        }
    }

    protected override Dependencies ComputeDependencies()
    {
        Dependencies d = _operand.Dependencies | Dependencies.Variables;
        foreach (Expression result in _results)
        {
            d |= result.Dependencies;
        }

        return d;
    }

    private Expression Choose(DynamicContext context)
    {
        Item[] value = _operand.Iterate(context).ToArray();
        int chosen = _results.Length - 1;
        for (int i = 0; i < chosen; i++)
        {
            if (_types[i].Matches(value))
            {
                chosen = i;
                break;
            }
        }

        if (_slots[chosen] >= 0)
        {
            context.Variables[_slots[chosen]] = new SequenceValue(value);
        }

        return _results[chosen];
    }

    public override SequenceIterator Iterate(DynamicContext context) => Choose(context).Iterate(context);

    public override Item? EvaluateItem(DynamicContext context) => Choose(context).EvaluateItem(context);
}

/// <summary>
/// <c>validate</c> (XQuery 1.0 §3.14). There is no schema yet, so strict validation always fails for an element
/// (no top-level declaration, XQDY0084) and lax validation returns a copy of the node unchanged.
/// </summary>
internal sealed class ValidateExpression : Expression
{
    private readonly Expression _operand;
    private readonly bool _strict;
    private readonly IReadOnlyList<IImportedSchema> _schemas;

    public ValidateExpression(Expression operand, bool strict, IReadOnlyList<IImportedSchema> schemas)
    {
        _operand = operand;
        _strict = strict;
        _schemas = schemas;
    }

    public override SequenceType StaticType => new(ItemType.AnyNode, allowsZero: false, allowsMany: false);

    public override Expression[] Children => new[] { _operand };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override Item? EvaluateItem(DynamicContext context)
    {
        Item[] value = _operand.Iterate(context).ToArray();
        if (value.Length != 1 || value[0] is not NodeItem node || node.NodeKind is not (NodeKind.Element or NodeKind.Document))
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQTY0030, "The operand of validate must be exactly one element or document node.");
        }

        if (node.NodeKind == NodeKind.Document)
        {
            // A document node must have exactly one element child and no text children (XQuery 1.0 §3.13).
            int elements = 0;
            foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
            {
                if (child.NodeKind == NodeKind.Element)
                {
                    elements++;
                }
                else if (child.NodeKind == NodeKind.Text)
                {
                    elements = -1;
                    break;
                }
            }

            if (elements != 1)
            {
                throw ErrorCodes.CreateException(ErrorCodes.XQDY0061, "The operand of validate is a document node that does not have exactly one element child and no text children.");
            }
        }

        foreach (IImportedSchema schema in _schemas)
        {
            if (schema.Validate(node) is { } validated)
            {
                return validated;
            }
        }

        if (_strict)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XQDY0084, "There is no top-level element declaration to validate against in the imported schemas.");
        }

        var builder = new TreeBuilder(fragment: true, null);
        TreeReplay.Replay(node, builder);
        return NodeItem.Root(builder.Build());
    }

    public override SequenceIterator Iterate(DynamicContext context) =>
        EvaluateItem(context) is { } item ? SequenceIterator.Of(item) : SequenceIterator.Empty;
}
