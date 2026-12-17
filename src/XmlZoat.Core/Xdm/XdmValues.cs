using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat;

/// <summary>The kind of a node of the XPath and XQuery data model (XDM 1.0 §6).</summary>
public enum XdmNodeKind
{
    /// <summary>A document node.</summary>
    Document = 0,

    /// <summary>An element node.</summary>
    Element = 1,

    /// <summary>An attribute node.</summary>
    Attribute = 2,

    /// <summary>A text node.</summary>
    Text = 3,

    /// <summary>A comment node.</summary>
    Comment = 4,

    /// <summary>A processing instruction node.</summary>
    ProcessingInstruction = 5,

    /// <summary>A namespace node.</summary>
    Namespace = 6,
}

/// <summary>An item of the XPath and XQuery data model: a node or an atomic value (XDM 1.0 §2.5). Items are immutable.</summary>
public abstract class XdmItem
{
    internal XdmItem()
    {
    }

    internal abstract Item Item { get; }

    /// <summary>Whether the item is a node.</summary>
    public bool IsNode => this is XdmNode;

    /// <summary>Whether the item is an atomic value.</summary>
    public bool IsAtomic => this is XdmAtomicValue;

    /// <summary>The string value of the item (XDM 1.0 §5.13 for a node, the canonical lexical form for an atomic value).</summary>
    public string StringValue => Item.GetStringValue();

    /// <inheritdoc />
    public override string ToString() => StringValue;

    internal static XdmItem From(Item item) => item is NodeItem node ? new XdmNode(node) : new XdmAtomicValue((AtomicValue)item);
}

/// <summary>An atomic value (XDM 1.0 §2.5.1), such as an <c>xs:integer</c> or an <c>xs:date</c>.</summary>
public sealed class XdmAtomicValue : XdmItem
{
    internal XdmAtomicValue(AtomicValue value) => Value = value;

    internal AtomicValue Value { get; }

    internal override Item Item => Value;

    /// <summary>The name of the value's type, for example <c>xs:integer</c> (in the XML Schema namespace).</summary>
    public XdmQName TypeName
    {
        get
        {
            NamePool pool = NamePool.Shared;
            return new XdmQName(pool.GetNamespaceUri(Value.Type.NameCode), pool.GetLocalName(Value.Type.NameCode));
        }
    }

    /// <summary>An <c>xs:string</c>.</summary>
    public static XdmAtomicValue FromString(string value) =>
        new(new StringValue(value ?? throw new ArgumentNullException(nameof(value)), BuiltInTypes.String));

    /// <summary>An <c>xs:boolean</c>.</summary>
    public static XdmAtomicValue FromBoolean(bool value) => new(BooleanValue.Of(value));

    /// <summary>An <c>xs:integer</c>.</summary>
    public static XdmAtomicValue FromInt64(long value) => new(IntegerValue.Of(value));

    /// <summary>An <c>xs:decimal</c>.</summary>
    public static XdmAtomicValue FromDecimal(decimal value) => new(new DecimalValue(value, BuiltInTypes.Decimal));

    /// <summary>An <c>xs:double</c>.</summary>
    public static XdmAtomicValue FromDouble(double value) => new(DoubleValue.Of(value));

    /// <summary>The value as a string; this is its string value for any type.</summary>
    public string AsString() => StringValue;

    /// <summary>The value as a boolean.</summary>
    /// <exception cref="InvalidCastException">The value is not an <c>xs:boolean</c>.</exception>
    public bool AsBoolean() =>
        Value is BooleanValue b ? b.Value : throw new InvalidCastException("The value of type " + Value.Type + " is not an xs:boolean.");

    /// <summary>The value as a 64-bit integer.</summary>
    /// <exception cref="InvalidCastException">The value is not an integer, or does not fit in 64 bits.</exception>
    public long AsInt64()
    {
        if (Value is Int64Value i)
        {
            return i.Value;
        }

        throw new InvalidCastException("The value of type " + Value.Type + " is not an xs:integer that fits in 64 bits.");
    }

    /// <summary>The value as a decimal.</summary>
    /// <exception cref="InvalidCastException">The value is not an <c>xs:decimal</c> or <c>xs:integer</c> that fits in a CLR decimal.</exception>
    public decimal AsDecimal()
    {
        if (Value is DecimalValue d)
        {
            return d.Value;
        }

        if (Value is Int64Value i)
        {
            return i.Value;
        }

        throw new InvalidCastException("The value of type " + Value.Type + " is not an xs:decimal.");
    }

    /// <summary>The value as a double. Any numeric type converts.</summary>
    /// <exception cref="InvalidCastException">The value is not numeric.</exception>
    public double AsDouble() =>
        Value is NumericValue n ? n.ToDouble() : throw new InvalidCastException("The value of type " + Value.Type + " is not numeric.");
}

/// <summary>A node of the XPath and XQuery data model (XDM 1.0 §6). A node knows its parent, so a result node can be navigated.</summary>
public sealed class XdmNode : XdmItem
{
    internal XdmNode(NodeItem node) => Node = node;

    internal NodeItem Node { get; }

    internal override Item Item => Node;

    /// <summary>The kind of the node.</summary>
    public XdmNodeKind Kind => (XdmNodeKind)(int)Node.NodeKind;

    /// <summary>The expanded name of an element, attribute or processing instruction (a namespace node's prefix is its local name), or null for other kinds.</summary>
    public XdmQName? Name =>
        Node.NodeKind is NodeKind.Element or NodeKind.Attribute or NodeKind.ProcessingInstruction or NodeKind.Namespace
            ? new XdmQName(Node.Prefix, Node.NamespaceUri, Node.LocalName)
            : null;

    /// <summary>The URI the document node was loaded from, or null (XDM 1.0 §6.1.1, document-uri).</summary>
    public string? DocumentUri => Node.Tree.DocumentUri;

    /// <summary>The parent, or null for a root.</summary>
    public XdmNode? Parent => Node.Parent is { } p ? new XdmNode(p) : null;

    /// <summary>The children of a document or element node, in document order; empty for other kinds.</summary>
    public IEnumerable<XdmNode> Children
    {
        get
        {
            foreach (NodeItem n in NodeAxes.Select(Node, Axis.Child))
            {
                yield return new XdmNode(n);
            }
        }
    }

    /// <summary>The attributes of an element, in document order; empty for other kinds.</summary>
    public IEnumerable<XdmNode> Attributes
    {
        get
        {
            foreach (NodeItem n in NodeAxes.Select(Node, Axis.Attribute))
            {
                yield return new XdmNode(n);
            }
        }
    }

    /// <summary>The namespace nodes of an element, in scope on it including those inherited and the <c>xml</c> prefix (XDM 1.0 §6.1.3); empty for other kinds. The local name of the <see cref="Name"/> is the prefix, and the string value is the URI.</summary>
    public IEnumerable<XdmNode> NamespaceNodes
    {
        get
        {
            if (Node.NodeKind != NodeKind.Element)
            {
                yield break;
            }

            foreach (NodeItem n in NodeAxes.Select(Node, Axis.Namespace))
            {
                yield return new XdmNode(n);
            }
        }
    }

    /// <summary>Whether this and <paramref name="other"/> are the same node (the <c>is</c> operator).</summary>
    public bool IsSameNode(XdmNode other) => other is not null && Node.Equals(other.Node);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is XdmNode other && IsSameNode(other);

    /// <inheritdoc />
    public override int GetHashCode() => Node.GetHashCode();
}

/// <summary>
/// A sequence of items (XDM 1.0 §2.5): the value of an expression. It is immutable. A single item and the
/// sequence of that one item are the same value.
/// </summary>
public sealed class XdmValue : IReadOnlyList<XdmItem>
{
    private readonly XdmItem[] _items;

    /// <summary>The empty sequence.</summary>
    public static readonly XdmValue Empty = new(Array.Empty<XdmItem>());

    /// <summary>Creates a sequence of <paramref name="items"/>.</summary>
    public XdmValue(IEnumerable<XdmItem> items)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        _items = new List<XdmItem>(items).ToArray();
    }

    /// <summary>The sequence of one item.</summary>
    public XdmValue(XdmItem item)
        : this(new[] { item ?? throw new ArgumentNullException(nameof(item)) })
    {
    }

    internal static XdmValue From(Item[] items)
    {
        var converted = new XdmItem[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            converted[i] = XdmItem.From(items[i]);
        }

        return new XdmValue(converted);
    }

    internal Item[] ToItems()
    {
        var result = new Item[_items.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = _items[i].Item;
        }

        return result;
    }

    /// <inheritdoc />
    public int Count => _items.Length;

    /// <inheritdoc />
    public XdmItem this[int index] => _items[index];

    /// <inheritdoc />
    public IEnumerator<XdmItem> GetEnumerator() => ((IEnumerable<XdmItem>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

    /// <summary>The string values of the items, separated by a space.</summary>
    public override string ToString()
    {
        var parts = new string[_items.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = _items[i].StringValue;
        }

        return string.Join(" ", parts);
    }
}
