using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Expressions.Runtime;

/// <summary>Sequence-level operations from XPath 2.0 §2.4 and F&amp;O 1.0 §15.1.</summary>
internal static class Sequences
{
    /// <summary>
    /// Atomizes one item (XPath 2.0 §2.4.2, XDM 1.0 §5.15 "typed-value"): atomic values are themselves;
    /// comments and processing instructions give xs:string; other nodes give xs:untypedAtomic, except
    /// attributes annotated with an ID, IDREF or ENTITY type, which give a string of that type.
    /// </summary>
    public static AtomicValue Atomize(Item item)
    {
        if (item is AtomicValue atomic)
        {
            return atomic;
        }

        if (item is NodeItem node)
        {
            if (ValidatedValue(node) is { } validated)
            {
                if (validated.Length == 1)
                {
                    return validated[0];
                }

                throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The typed value of the node is a sequence of " + validated.Length + " atomic values, where one is needed.");
            }

            string value = node.GetStringValue();
            switch (node.NodeKind)
            {
                case NodeKind.Comment:
                case NodeKind.ProcessingInstruction:
                    return StringValue.Of(value);
                case NodeKind.Namespace:
                    return StringValue.Of(value);
                case NodeKind.Element or NodeKind.Attribute when IsAtomicAnnotation(node.TypeCode):
                    // A schema-validated node of simple type: its typed value is the string value cast to the annotated built-in type.
                    if (BuiltInTypes.Get(node.TypeCode) is AtomicType typed)
                    {
                        if (AtomicCaster.TryCastString(value, typed, fromUntyped: node.TypeCode != TypeCodes.QName, ContextFor(node), out AtomicValue? cast, out _) && cast is not null)
                        {
                            return cast;
                        }

                        if (node.NodeKind == NodeKind.Attribute)
                        {
                            return new StringValue(value, typed);
                        }
                    }

                    break;
            }

            return StringValue.Untyped(value);
        }

        throw ErrorCodes.CreateException(ErrorCodes.FOTY0012, "The item has no typed value.");
    }

    /// <summary>
    /// The typed value a validator computed for <paramref name="node"/> (XDM 1.0 §5.15): the atoms of a simple type, a list, or simple content; none for
    /// a nilled element or empty content. Null when the node was not validated or its typed value is its untyped string value. An element with
    /// element-only content has no typed value, which is error FOTY0012.
    /// </summary>
    internal static AtomicValue[]? ValidatedValue(NodeItem node)
    {
        if (node.Tree.Annotations is not { } annotations)
        {
            return null;
        }

        if (node.IsAttribute)
        {
            return annotations.AttributeValue(node.Index);
        }

        if (node.NodeKind != NodeKind.Element)
        {
            return null;
        }

        if (annotations.ElementValue(node.Index) is { } values)
        {
            return values;
        }

        if (annotations.IsElementOnly(node.Index))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOTY0012, "An element with element-only content has no typed value.");
        }

        return null;
    }

    /// <summary>The cast context of a node: a QName value is read against the namespaces in scope at the node (XDM 1.0 §5.15).</summary>
    private static CastContext ContextFor(NodeItem node) =>
        node.TypeCode == TypeCodes.QName ? new CastContext(XsdVersion.Xsd11, new NodeNamespaces(node.Tree, node.AnchorNode)) : CastContext.Default;

    private sealed class NodeNamespaces : INamespaceResolver
    {
        private readonly TinyTree _tree;
        private readonly int _element;

        public NodeNamespaces(TinyTree tree, int element)
        {
            _tree = tree;
            _element = element;
        }

        public string? LookupNamespace(string prefix)
        {
            foreach (NodeItem n in NodeAxes.InScopeNamespaces(_tree, _element))
            {
                if ((n.NameCode < 0 ? string.Empty : n.LocalName) == prefix)
                {
                    return n.GetStringValue();
                }
            }

            return prefix.Length == 0 ? string.Empty : null;
        }
    }

    private static bool IsAtomicAnnotation(int typeCode) =>
        typeCode < TypeCodes.BuiltInCount && typeCode != TypeCodes.Untyped && typeCode != TypeCodes.UntypedAtomic && typeCode != TypeCodes.AnyType
        && typeCode != TypeCodes.AnySimpleType && typeCode != TypeCodes.AnyAtomicType;

    /// <summary>Atomizes a sequence lazily.</summary>
    public static SequenceIterator Atomize(SequenceIterator source) => new AtomizingIterator(source);

    /// <summary>
    /// The effective boolean value of a sequence (XPath 2.0 §2.4.3, F&amp;O 1.0 §15.1.1): empty is false; a
    /// first item that is a node is true; a singleton boolean, string, untypedAtomic or numeric is tested
    /// by value; anything else is FORG0006. Reads at most two items.
    /// </summary>
    public static bool EffectiveBooleanValue(SequenceIterator source)
    {
        if (!source.MoveNext())
        {
            return false;
        }

        Item first = source.Current;
        if (first is NodeItem)
        {
            return true;
        }

        if (source.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0006, "The effective boolean value is not defined for a sequence of two or more items that starts with an atomic value.");
        }

        return EffectiveBooleanValue((AtomicValue)first);
    }

    /// <summary>The effective boolean value of a single atomic value.</summary>
    public static bool EffectiveBooleanValue(AtomicValue value)
    {
        switch (value)
        {
            case BooleanValue b:
                return b.Value;
            case StringValue s when IsStringLike(s.Type):
                return s.Value.Length > 0;
            case NumericValue n:
                return !n.IsZero && !n.IsNaN;
        }

        throw ErrorCodes.CreateException(
            ErrorCodes.FORG0006,
            "The effective boolean value is not defined for a value of type " + value.Type.DisplayName + ".");
    }

    /// <summary>True for xs:string and types derived from it, and xs:untypedAtomic; false for xs:anyURI-annotated strings.</summary>
    private static bool IsStringLike(AtomicType type) =>
        type.IsSameOrDerivedFrom(BuiltInTypes.String) || type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) || type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI);

    /// <summary>Reads a sequence that must hold at most one item; null when empty. Raises XPTY0004 for more.</summary>
    public static Item? ZeroOrOne(SequenceIterator source, string what)
    {
        if (!source.MoveNext())
        {
            return null;
        }

        Item item = source.Current;
        if (source.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "A sequence of more than one item is not allowed as " + what + ".");
        }

        return item;
    }

    /// <summary>Reads all items into a list.</summary>
    public static List<Item> ToList(SequenceIterator source)
    {
        var list = new List<Item>();
        while (source.MoveNext())
        {
            list.Add(source.Current);
        }

        return list;
    }

    private sealed class AtomizingIterator : SequenceIterator
    {
        private readonly SequenceIterator _source;

        private AtomicValue[]? _pending;
        private int _pendingNext;

        public AtomizingIterator(SequenceIterator source) => _source = source;

        public override bool MoveNext()
        {
            while (true)
            {
                if (_pending is not null)
                {
                    if (_pendingNext < _pending.Length)
                    {
                        Current = _pending[_pendingNext++];
                        return true;
                    }

                    _pending = null;
                }

                if (!_source.MoveNext())
                {
                    return false;
                }

                Item item = _source.Current;
                if (item is NodeItem node && ValidatedValue(node) is { } values)
                {
                    // A validated node can have no atom or several (an empty element, a list), so it is not one-for-one.
                    _pending = values;
                    _pendingNext = 0;
                    continue;
                }

                Current = Atomize(item);
                return true;
            }
        }
    }
}
