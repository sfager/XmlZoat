using System;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;

namespace XmlZoat.Expressions.Runtime;

/// <summary>
/// A compiled expression (design.md Section 9). Every expression can <see cref="Iterate"/>; the others
/// have defaults built on it and are overridden where a node can do better without building a sequence.
/// Compiled expressions are immutable and thread-safe: all state lives in the <see cref="DynamicContext"/>.
/// </summary>
internal abstract class Expression
{
    /// <summary>Evaluates to a lazy sequence.</summary>
    public abstract SequenceIterator Iterate(DynamicContext context);

    /// <summary>
    /// Evaluates an expression known to give at most one item; null for the empty sequence. The default
    /// reads two items to enforce the cardinality, so callers use it only when the static type allows it.
    /// </summary>
    public virtual Item? EvaluateItem(DynamicContext context) =>
        Sequences.ZeroOrOne(Iterate(context), "the result of this expression");

    /// <summary>The effective boolean value of the result (XPath 2.0 §2.4.3), reading as few items as possible.</summary>
    public virtual bool EffectiveBooleanValue(DynamicContext context) => Sequences.EffectiveBooleanValue(Iterate(context));

    /// <summary>Pushes the result to <paramref name="output"/>. Atomic items become text nodes, adjacent ones space-separated (XSLT 2.0 §5.7.1).</summary>
    public virtual void Process(DynamicContext context, IXdmEventSink output)
    {
        SequenceIterator it = Iterate(context);
        bool previousAtomic = false;
        while (it.MoveNext())
        {
            Item item = it.Current;
            if (item is NodeItem node)
            {
                if (node.NodeKind == NodeKind.Document)
                {
                    // A document node in content is replaced by its children (XQuery 1.0 §3.7.1.3).
                    foreach (NodeItem child in NodeAxes.Select(node, Axis.Child))
                    {
                        TreeReplay.Replay(child, output);
                    }
                }
                else
                {
                    TreeReplay.Replay(node, output);
                }

                previousAtomic = false;
            }
            else
            {
                if (previousAtomic)
                {
                    output.Text(" ".AsSpan());
                }

                output.Text(item.GetStringValue().AsSpan());
                previousAtomic = true;
            }
        }
    }
}

/// <summary>An expression that returns a fixed sequence.</summary>
internal sealed class ConstantExpression : Expression
{
    private readonly Item[] _items;

    public ConstantExpression(Item[] items) => _items = items;

    public ConstantExpression(Item item) => _items = new[] { item };

    public static ConstantExpression Empty { get; } = new(System.Array.Empty<Item>());

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(_items);

    public override Item? EvaluateItem(DynamicContext context) => _items.Length == 0 ? null : _items.Length == 1 ? _items[0] : base.EvaluateItem(context);
}
