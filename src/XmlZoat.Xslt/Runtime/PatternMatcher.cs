using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// Matches a path pattern from the node upwards (XSLT 2.0 §5.5.3): the node is tested against the last step, its parent or
/// ancestors against the steps to the left, so that nothing else in the tree is visited unless a predicate asks for it. The
/// first step has the <c>child-or-top</c> or <c>attribute-or-top</c> axis, which also selects a node that has no parent.
/// </summary>
internal abstract class PatternMatcher
{
    /// <summary>Whether evaluating a predicate needs a frame.</summary>
    public abstract bool HasPredicates { get; }

    /// <summary>A test that needs no frame and that every matching node passes.</summary>
    public abstract bool CouldMatch(NodeItem node);

    /// <summary>False only if the node at <paramref name="index"/> of <paramref name="tree"/>, not an attribute or namespace node, cannot match; decided without making a node.</summary>
    public abstract bool CouldMatchTreeNode(TinyTree tree, int index);

    /// <summary>False only if no attribute node can match.</summary>
    public abstract bool CouldMatchAttributes { get; }

    /// <summary>Whether <paramref name="node"/> matches. <paramref name="frame"/> is null if there are no predicates, and its focus is changed otherwise.</summary>
    public abstract bool Matches(DynamicContext? frame, NodeItem node);

    /// <summary>The matcher for a compiled pattern, or null if it has a part that this class does not match upwards (<c>id()</c>, <c>key()</c> and the like).</summary>
    public static PatternMatcher? Create(Expression pattern)
    {
        switch (pattern)
        {
            case RootExpression:
                return new DocumentMatcher();
            case AxisStepExpression step:
                return step.Axis is Axis.Child or Axis.Attribute or Axis.Self ? new StepMatcher(null, step) : null;
            case PathExpression { Right: AxisStepExpression step } path:
                return step.Axis is Axis.Child or Axis.Attribute or Axis.Descendant or Axis.DescendantOrSelf && Create(path.Left) is { } left
                    && (step.Axis != Axis.DescendantOrSelf || (step.Predicates.Length == 0 && step.Test is KindTest { IsAnyKind: true }))
                    ? new StepMatcher(left, step)
                    : null;
            default:
                return null;
        }
    }

    private sealed class DocumentMatcher : PatternMatcher
    {
        public override bool HasPredicates => false;

        public override bool CouldMatch(NodeItem node) => node.NodeKind == NodeKind.Document;

        public override bool Matches(DynamicContext? frame, NodeItem node) => CouldMatch(node);

        public override bool CouldMatchTreeNode(TinyTree tree, int index) => tree.Kind(index) == NodeKind.Document;

        public override bool CouldMatchAttributes => false;
    }

    private sealed class StepMatcher : PatternMatcher
    {
        private readonly PatternMatcher? _left;
        private readonly AxisStepExpression _step;
        private readonly bool _positional;

        public StepMatcher(PatternMatcher? left, AxisStepExpression step)
        {
            _left = left;
            _step = step;
            _positional = XPathCompiler.HasPositionalPredicate(step);
        }

        public override bool HasPredicates => _step.Predicates.Length > 0 || (_left?.HasPredicates ?? false);

        public override bool CouldMatch(NodeItem node)
        {
            bool onAxis = _step.Axis switch
            {
                Axis.Attribute => node.IsAttribute,
                Axis.Child or Axis.Descendant => !node.IsAttribute && !node.IsNamespace && node.NodeKind != NodeKind.Document,
                // A pattern that ends in descendant-or-self::node() selects no attribute.
                Axis.DescendantOrSelf => !node.IsAttribute && !node.IsNamespace,
                _ => true,
            };
            return onAxis && _step.Test.Matches(node);
        }

        public override bool CouldMatchTreeNode(TinyTree tree, int index) =>
            _step.Axis != Axis.Attribute
            && (_step.Axis is not (Axis.Child or Axis.Descendant) || tree.Kind(index) != NodeKind.Document)
            && _step.Test.MatchesTreeNode(tree, index) != false;

        public override bool CouldMatchAttributes => _step.Axis is Axis.Attribute or Axis.Self;

        public override bool Matches(DynamicContext? frame, NodeItem node)
        {
            // descendant-or-self::node(), what remains of '//': the node or one of its ancestors matches what is to the left.
            if (_step.Axis == Axis.DescendantOrSelf)
            {
                return AnyMatches(frame, node);
            }

            if (!CouldMatch(node))
            {
                return false;
            }

            if (_left is not null)
            {
                NodeItem? parent = node.Parent;
                bool found = _step.Axis == Axis.Descendant ? AnyMatches(frame, parent) : parent is not null && _left.Matches(frame, parent);
                if (!found)
                {
                    return false;
                }
            }

            return _step.Predicates.Length == 0 || PredicatesHold(frame!, node);
        }

        private bool AnyMatches(DynamicContext? frame, NodeItem? node)
        {
            for (NodeItem? candidate = node; candidate is not null; candidate = candidate.Parent)
            {
                if (_left!.Matches(frame, candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private bool PredicatesHold(DynamicContext frame, NodeItem node)
        {
            // A predicate that can see positions counts among the siblings, so the step is evaluated from the parent.
            if (_positional && _step.Axis != Axis.Self && node.Parent is { } parent)
            {
                frame.SetFocus(parent, 1, 1);
                SequenceIterator selected = _step.Iterate(frame);
                while (selected.MoveNext())
                {
                    if (selected.Current is NodeItem found && found.Equals(node))
                    {
                        return true;
                    }
                }

                return false;
            }

            // Otherwise the node is the only one there is to look at: either positions do not matter, or it has no parent.
            foreach (Expression predicate in _step.Predicates)
            {
                frame.SetFocus(node, 1, 1);
                if (!PredicateIterator.Test(predicate, frame, 1))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
