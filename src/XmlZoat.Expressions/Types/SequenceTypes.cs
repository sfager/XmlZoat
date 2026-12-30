using System;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Expressions.Types;

/// <summary>An item type (XPath 2.0 §2.5.3): what one item of a sequence may be.</summary>
internal abstract class ItemType
{
    /// <summary>The type <c>item()</c>.</summary>
    public static ItemType AnyItem { get; } = new AnyItemType();

    /// <summary>The type <c>node()</c>.</summary>
    public static ItemType AnyNode { get; } = new NodeItemType(null, -1, null, null, nillable: false, documentElementTest: null);

    /// <summary>The type <c>xs:anyAtomicType</c>.</summary>
    public static ItemType AnyAtomic { get; } = new AtomicItemType(BuiltInTypes.AnyAtomicType);

    /// <summary>Whether <paramref name="item"/> matches this item type (XPath 2.0 §2.5.4).</summary>
    public abstract bool Matches(Item item);

    /// <summary>Whether every item matching this type also matches <paramref name="other"/>. Conservative: false when unsure.</summary>
    public abstract bool IsSubtypeOf(ItemType other);

    /// <summary>Whether this type can only match nodes.</summary>
    public virtual bool IsNode => false;

    /// <summary>Whether this type can only match atomic values.</summary>
    public virtual bool IsAtomic => false;
}

internal sealed class AnyItemType : ItemType
{
    public override bool Matches(Item item) => true;

    public override bool IsSubtypeOf(ItemType other) => other is AnyItemType;

    public override string ToString() => "item()";
}

/// <summary>An atomic type reference such as <c>xs:integer</c> (XPath 2.0 §2.5.3): matches values whose type is the type or derives from it.</summary>
internal sealed class AtomicItemType : ItemType
{
    public AtomicItemType(AtomicType type) => Type = type;

    public AtomicType Type { get; }

    public override bool IsAtomic => true;

    public override bool Matches(Item item) => item is AtomicValue v && v.Type.IsSameOrDerivedFrom(Type);

    public override bool IsSubtypeOf(ItemType other) => other switch
    {
        AnyItemType => true,
        AtomicItemType a => Type.IsSameOrDerivedFrom(a.Type),
        _ => false,
    };

    public override string ToString() => Type.DisplayName;
}

/// <summary>A node kind test (XPath 2.0 §2.5.3).</summary>
internal sealed class NodeItemType : ItemType
{
    private readonly NodeKind? _kind;
    private readonly int _nameCode;
    private readonly string? _piTarget;
    private readonly SchemaType? _type;
    private readonly bool _nillable;
    private readonly NodeItemType? _documentElementTest;
    private readonly ISchemaNodeTest? _schemaTest;

    /// <param name="kind">The node kind, or null for <c>node()</c>.</param>
    /// <param name="nameCode">The required name code, or -1 for any name.</param>
    /// <param name="piTarget">The required processing-instruction target, or null.</param>
    /// <param name="type">The required type annotation, or null (schema-aware element and attribute tests).</param>
    /// <param name="nillable">Whether <c>?</c> followed the type name.</param>
    /// <param name="documentElementTest">For <c>document-node(element(...))</c>: the element test the single element child must match.</param>
    /// <param name="schemaTest">For <c>schema-element(E)</c> and <c>schema-attribute(A)</c>: the test that checks the name and type against the schema declaration.</param>
    public NodeItemType(NodeKind? kind, int nameCode, string? piTarget, SchemaType? type, bool nillable, NodeItemType? documentElementTest, ISchemaNodeTest? schemaTest = null)
    {
        _schemaTest = schemaTest;
        _kind = kind;
        _nameCode = nameCode;
        _piTarget = piTarget;
        _type = type;
        _nillable = nillable;
        _documentElementTest = documentElementTest;
    }

    public NodeKind? Kind => _kind;

    public override bool IsNode => true;

    public override bool Matches(Item item)
    {
        if (item is not NodeItem node)
        {
            return false;
        }

        return Matches(node);
    }

    public bool Matches(NodeItem node)
    {
        if (_kind is null)
        {
            return true;
        }

        if (node.NodeKind != _kind)
        {
            return false;
        }

        switch (_kind)
        {
            case NodeKind.Element:
            case NodeKind.Attribute:
                if (_schemaTest is not null)
                {
                    return _schemaTest.Matches(node);
                }

                if (_nameCode >= 0 && node.NameCode != _nameCode)
                {
                    return false;
                }

                return _type is null || TypeMatches(node);
            case NodeKind.ProcessingInstruction:
                return _piTarget is null || node.LocalName == _piTarget;
            case NodeKind.Document:
                return _documentElementTest is null || DocumentMatches(node);
            default:
                return true;
        }
    }

    private bool TypeMatches(NodeItem node)
    {
        int code = node.TypeCode;
        if (code < 0)
        {
            return false;
        }

        // A validated tree names the types of its own schema in its registry; the others are built-in.
        SchemaType? actual = code < TypeCodes.BuiltInCount ? BuiltInTypes.Get(code) : node.Tree.Types?.Get(code);
        if (actual is null)
        {
            return false;
        }

        // A nilled element matches element(E, T) only when the type name ends with ? (XPath 2.0 §2.5.4.2, XDM 1.0 §5.9 nilled).
        if (!_nillable && node.NodeKind == NodeKind.Element && node.Tree.IsNilled(node.Index))
        {
            return false;
        }

        if (actual.IsSameOrDerivedFrom(_type!))
        {
            return true;
        }

        // The tree and the stylesheet may have compiled the same schema separately (a source validated by the harness, a stylesheet that imports it by
        // location): their types are then different objects with the same names, and a type is matched by its name (validation-0201; inferred from the suite).
        if (_type!.NameCode >= 0)
        {
            for (SchemaType? t = actual; t is not null; t = t.BaseType)
            {
                if (t.NameCode == _type.NameCode)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool DocumentMatches(NodeItem document)
    {
        NodeItem? only = null;
        foreach (NodeItem child in NodeAxes.Select(document, Axis.Child))
        {
            if (child.NodeKind == NodeKind.Element)
            {
                if (only is not null)
                {
                    return false;
                }

                only = child;
            }
            else if (child.NodeKind == NodeKind.Text)
            {
                return false;
            }
        }

        return only is not null && _documentElementTest!.Matches(only);
    }

    public override bool IsSubtypeOf(ItemType other)
    {
        if (other is AnyItemType)
        {
            return true;
        }

        if (other is not NodeItemType o)
        {
            return false;
        }

        if (o._kind is null)
        {
            return true;
        }

        // A schema-element or schema-attribute test carries no name or type here, but only a value of that very test is known to pass it (XQuery 1.0 §2.5.4.4, §2.5.4.6).
        return _kind == o._kind && o._nameCode < 0 && o._type is null && o._piTarget is null && o._documentElementTest is null
            && (o._schemaTest is null || ReferenceEquals(_schemaTest, o._schemaTest));
    }

    public override string ToString() => _kind switch
    {
        null => "node()",
        NodeKind.Element => "element()",
        NodeKind.Attribute => "attribute()",
        NodeKind.Document => "document-node()",
        NodeKind.Text => "text()",
        NodeKind.Comment => "comment()",
        NodeKind.ProcessingInstruction => "processing-instruction()",
        _ => "namespace-node()",
    };
}

/// <summary>A sequence type: an item type and an occurrence indicator, or <c>empty-sequence()</c> (XPath 2.0 §2.5.3).</summary>
internal sealed class SequenceType
{
    /// <summary><c>empty-sequence()</c>.</summary>
    public static SequenceType Empty { get; } = new(null, allowsZero: true, allowsMany: false);

    /// <summary><c>item()*</c>: what is known about an expression about which nothing is known.</summary>
    public static SequenceType AnyItems { get; } = new(ItemType.AnyItem, allowsZero: true, allowsMany: true);

    /// <summary><c>item()</c>.</summary>
    public static SequenceType OneItem { get; } = new(ItemType.AnyItem, allowsZero: false, allowsMany: false);

    /// <summary><c>xs:boolean</c>.</summary>
    public static SequenceType Boolean { get; } = One(BuiltInTypes.Boolean);

    /// <summary><c>xs:integer</c>.</summary>
    public static SequenceType Integer { get; } = One(BuiltInTypes.Integer);

    /// <summary><c>node()*</c>.</summary>
    public static SequenceType Nodes { get; } = new(ItemType.AnyNode, allowsZero: true, allowsMany: true);

    public SequenceType(ItemType? item, bool allowsZero, bool allowsMany)
    {
        Item = item;
        AllowsZero = allowsZero;
        AllowsMany = allowsMany;
    }

    /// <summary>A sequence type with exactly one item of <paramref name="type"/>.</summary>
    public static SequenceType One(AtomicType type) => new(new AtomicItemType(type), allowsZero: false, allowsMany: false);

    /// <summary>The item type, or null for <c>empty-sequence()</c>.</summary>
    public ItemType? Item { get; }

    /// <summary>Whether the empty sequence matches.</summary>
    public bool AllowsZero { get; }

    /// <summary>Whether a sequence of more than one item matches.</summary>
    public bool AllowsMany { get; }

    /// <summary>Whether this is <c>empty-sequence()</c>.</summary>
    public bool IsEmptySequence => Item is null;

    /// <summary>Whether the sequence has at most one item.</summary>
    public bool IsSingletonOrEmpty => !AllowsMany;

    /// <summary>The same item type with a different occurrence.</summary>
    public SequenceType WithOccurrence(bool allowsZero, bool allowsMany) =>
        Item is null ? this : new SequenceType(Item, allowsZero, allowsMany);

    /// <summary>Whether <paramref name="items"/> is an instance of this type (XPath 2.0 §2.5.4).</summary>
    public bool Matches(Item[] items)
    {
        if (items.Length == 0)
        {
            return AllowsZero;
        }

        if (Item is null || (items.Length > 1 && !AllowsMany))
        {
            return false;
        }

        for (int i = 0; i < items.Length; i++)
        {
            if (!Item.Matches(items[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether the sequence <paramref name="items"/> yields is an instance of this type, reading no more items than needed.</summary>
    public bool Matches(SequenceIterator items)
    {
        if (!items.MoveNext())
        {
            return AllowsZero;
        }

        if (Item is null)
        {
            return false;
        }

        do
        {
            if (!Item.Matches(items.Current))
            {
                return false;
            }

            if (!AllowsMany && items.MoveNext())
            {
                return false;
            }
        }
        while (AllowsMany && items.MoveNext());

        return true;
    }

    /// <summary>Whether every sequence matching this type also matches <paramref name="other"/>. Conservative.</summary>
    public bool IsSubtypeOf(SequenceType other)
    {
        if (Item is null)
        {
            return other.AllowsZero;
        }

        if (other.Item is null)
        {
            return false;
        }

        return (AllowsZero ? other.AllowsZero : true) && (AllowsMany ? other.AllowsMany : true) && Item.IsSubtypeOf(other.Item);
    }

    public override string ToString() =>
        Item is null ? "empty-sequence()" : Item + (AllowsZero ? (AllowsMany ? "*" : "?") : (AllowsMany ? "+" : string.Empty));
}

/// <summary>
/// The <c>numeric</c> pseudo-type that F&amp;O 1.0 uses for the arguments of <c>fn:abs</c>, <c>fn:round</c> and
/// similar functions: any value of <c>xs:decimal</c>, <c>xs:float</c> or <c>xs:double</c> (and so <c>xs:integer</c>)
/// without promotion; <c>xs:untypedAtomic</c> arguments are cast to <c>xs:double</c>.
/// </summary>
internal sealed class NumericItemType : ItemType
{
    public static NumericItemType Instance { get; } = new();

    public override bool IsAtomic => true;

    public override bool Matches(Item item) => item is NumericValue;

    public override bool IsSubtypeOf(ItemType other) => other is AnyItemType || other is NumericItemType || other is AtomicItemType { Type.Code: TypeCodes.AnyAtomicType };

    public override string ToString() => "numeric";
}
