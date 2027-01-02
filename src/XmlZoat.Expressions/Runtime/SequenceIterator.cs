using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;

namespace XmlZoat.Expressions.Runtime;

/// <summary>
/// A lazy forward-only sequence of items (design.md Section 9). Consumers pull with
/// <see cref="MoveNext"/>; nothing is materialised unless a consumer asks for it.
/// </summary>
internal abstract class SequenceIterator
{
    /// <summary>The current item. Valid after <see cref="MoveNext"/> returned true.</summary>
    public Item Current { get; protected set; } = null!;

    /// <summary>Advances to the next item.</summary>
    public abstract bool MoveNext();

    /// <summary>The number of items if known without iterating, otherwise -1.</summary>
    public virtual int KnownLength => -1;

    /// <summary>Reads the remaining items into an array.</summary>
    public Item[] ToArray()
    {
        int known = KnownLength;
        var list = new List<Item>(known > 0 ? known : 4);
        while (MoveNext())
        {
            list.Add(Current);
        }

        return list.ToArray();
    }

    /// <summary>
    /// The remaining items, which the caller must not change: the array may be the one behind a variable. Values do not change, so
    /// binding a variable to another's array is the same as copying it, without the copy.
    /// </summary>
    public virtual Item[] ToSharedArray() => ToArray();

    /// <summary>The empty sequence.</summary>
    public static SequenceIterator Empty => EmptyIterator.Instance;

    /// <summary>A sequence of one item.</summary>
    public static SequenceIterator Of(Item item) => new SingletonIterator(item);

    /// <summary>A sequence over an array, which the iterator does not copy.</summary>
    public static SequenceIterator Of(Item[] items) =>
        items.Length == 0 ? EmptyIterator.Instance : items.Length == 1 ? new SingletonIterator(items[0]) : new ArrayIterator(items);
}

internal sealed class EmptyIterator : SequenceIterator
{
    public static readonly EmptyIterator Instance = new();

    private EmptyIterator()
    {
    }

    public override bool MoveNext() => false;

    public override int KnownLength => 0;
}

internal sealed class SingletonIterator : SequenceIterator
{
    private bool _done;

    public SingletonIterator(Item item) => Current = item;

    public override bool MoveNext()
    {
        bool had = !_done;
        _done = true;
        return had;
    }

    public override int KnownLength => _done ? 0 : 1;
}

internal sealed class ArrayIterator : SequenceIterator
{
    private readonly Item[] _items;
    private int _next;

    public ArrayIterator(Item[] items) => _items = items;

    public override bool MoveNext()
    {
        if (_next >= _items.Length)
        {
            return false;
        }

        Current = _items[_next++];
        return true;
    }

    public override int KnownLength => _items.Length - _next;

    public override Item[] ToSharedArray()
    {
        if (_next > 0)
        {
            return ToArray();
        }

        _next = _items.Length;
        return _items;
    }

    /// <summary>The item at <paramref name="index"/> from the next one, without reading up to it; null past the end.</summary>
    public Item? Peek(long index) => index >= 0 && index < _items.Length - _next ? _items[_next + (int)index] : null;
}

/// <summary>Concatenates sequences lazily (the comma operator, XPath 2.0 §3.3.1).</summary>
internal sealed class ConcatIterator : SequenceIterator
{
    private readonly SequenceIterator[] _parts;
    private int _part;

    public ConcatIterator(SequenceIterator[] parts) => _parts = parts;

    public override bool MoveNext()
    {
        while (_part < _parts.Length)
        {
            if (_parts[_part].MoveNext())
            {
                Current = _parts[_part].Current;
                return true;
            }

            _part++;
        }

        return false;
    }
}

/// <summary>Wraps a <see cref="IEnumerator{T}"/> of items, for operators that are easiest to write as iterator methods.</summary>
internal sealed class EnumeratorIterator : SequenceIterator, IDisposable
{
    private readonly IEnumerator<Item> _inner;

    public EnumeratorIterator(IEnumerable<Item> source) => _inner = source.GetEnumerator();

    public override bool MoveNext()
    {
        if (!_inner.MoveNext())
        {
            return false;
        }

        Current = _inner.Current;
        return true;
    }

    public void Dispose() => _inner.Dispose();
}
