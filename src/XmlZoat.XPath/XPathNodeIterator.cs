using System;
using System.Collections;
using System.Collections.Generic;
using XmlZoat.Core.Items;

namespace XmlZoat.XPath;

/// <summary>
/// The nodes a query selected, in document order (XPath 1.0 §2: a node-set). It is the counterpart of
/// <c>System.Xml.XPath.XPathNodeIterator</c>. An iterator is single-threaded; <see cref="Clone"/> makes an independent copy.
/// </summary>
public sealed class XPathNodeIterator : IEnumerable<XPathNavigator>
{
    private readonly NodeItem[] _nodes;
    private int _position;

    internal XPathNodeIterator(NodeItem[] nodes, int position = 0)
    {
        _nodes = nodes;
        _position = position;
    }

    /// <summary>The number of nodes selected.</summary>
    public int Count => _nodes.Length;

    /// <summary>The 1-based position of <see cref="Current"/>; 0 before the first <see cref="MoveNext"/>.</summary>
    public int CurrentPosition => _position;

    /// <summary>A navigator on the current node. Each access returns a new navigator, so it can be moved freely.</summary>
    /// <exception cref="InvalidOperationException">The iterator is not on a node.</exception>
    public XPathNavigator Current =>
        _position < 1 || _position > _nodes.Length
            ? throw new InvalidOperationException("The iterator is not positioned on a node; call MoveNext first.")
            : new XPathNavigator(_nodes[_position - 1]);

    /// <summary>Moves to the next node; <see langword="false"/> when there are no more.</summary>
    public bool MoveNext()
    {
        if (_position >= _nodes.Length)
        {
            return false;
        }

        _position++;
        return true;
    }

    /// <summary>Creates an independent iterator at the same position.</summary>
    public XPathNodeIterator Clone() => new(_nodes, _position);

    /// <summary>Enumerates the nodes after the current position, without moving this iterator.</summary>
    public IEnumerator<XPathNavigator> GetEnumerator()
    {
        for (int i = _position; i < _nodes.Length; i++)
        {
            yield return new XPathNavigator(_nodes[i]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
