using XmlZoat.Core.Events;
using System;
using System.Threading;

namespace XmlZoat.Core.Trees;

/// <summary>The kinds of node in the data model (XDM 1.0 §6).</summary>
internal enum NodeKind : byte
{
    Document = 0,
    Element = 1,
    Attribute = 2,
    Text = 3,
    Comment = 4,
    ProcessingInstruction = 5,
    Namespace = 6,
}

/// <summary>
/// An immutable compact tree: a struct of arrays indexed by node number, built once by
/// <see cref="TreeBuilder"/> (design.md Section 5, "Node store"). Node numbers are in document order,
/// so ordering, ancestor and descendant tests are integer comparisons.
/// </summary>
/// <remarks>
/// <para>
/// Tree nodes are documents, elements, text, comments and processing instructions. Attributes and
/// namespace bindings live in parallel arrays and are addressed by their own index.
/// </para>
/// <list type="bullet">
/// <item><c>Depth[i]</c>: the document node is 0. A node's descendants are exactly the nodes after it
/// with greater depth, so its subtree is the range <c>[i+1, SubtreeEnd(i))</c>.</item>
/// <item><c>Next[i]</c>: the next sibling if that is greater than <c>i</c>; otherwise the parent
/// (<c>-1</c> for the document node), meaning the node is the last child.</item>
/// <item><c>Alpha</c>/<c>Beta</c>: for text, comment and processing-instruction nodes, the offset and
/// length of the content in the shared character buffer. For elements, the index of the first attribute
/// and of the first namespace binding.</item>
/// </list>
/// </remarks>
internal sealed class TinyTree
{
    private const int MaximumSiblingSteps = 8;

    private static int _nextSequence;
    private int[]? _parents;

    internal readonly byte[] KindArray;
    internal readonly short[] DepthArray;
    internal readonly int[] NextArray;
    internal readonly int[] NameArray;
    internal readonly int[] PrefixArray;
    internal readonly int[] AlphaArray;
    internal readonly int[] BetaArray;
    internal readonly int[] TypeArray;
    internal readonly bool[] WhitespaceArray;
    internal readonly char[] Chars;

    internal readonly int[] AttParent;
    internal readonly int[] AttName;
    internal readonly int[] AttPrefix;
    internal readonly string[] AttValue;
    internal readonly int[] AttType;

    internal readonly int[] NsParent;
    internal readonly string[] NsPrefix;
    internal readonly string[] NsUri;

    internal readonly string[] Prefixes;

    internal TinyTree(
        int count, byte[] kind, short[] depth, int[] next, int[] name, int[] prefix, int[] alpha, int[] beta, int[] type,
        bool[] whitespace, char[] chars, int attCount, int[] attParent, int[] attName, int[] attPrefix, string[] attValue,
        int[] attType, int nsCount, int[] nsParent, string[] nsPrefix, string[] nsUri, string[] prefixes, string? documentUri, bool isConstructed = false, DtdInfo? dtd = null, TreeAnnotations? annotations = null)
    {
        Dtd = dtd;
        Annotations = annotations;
        Count = count;
        KindArray = kind;
        DepthArray = depth;
        NextArray = next;
        NameArray = name;
        PrefixArray = prefix;
        AlphaArray = alpha;
        BetaArray = beta;
        TypeArray = type;
        WhitespaceArray = whitespace;
        Chars = chars;
        AttributeCount = attCount;
        AttParent = attParent;
        AttName = attName;
        AttPrefix = attPrefix;
        AttValue = attValue;
        AttType = attType;
        NamespaceCount = nsCount;
        NsParent = nsParent;
        NsPrefix = nsPrefix;
        NsUri = nsUri;
        Prefixes = prefixes;
        DocumentUri = documentUri;
        IsConstructed = isConstructed;
        Sequence = Interlocked.Increment(ref _nextSequence);
    }

    /// <summary>The number of tree nodes (not counting attributes and namespace bindings).</summary>
    public int Count { get; }

    /// <summary>The number of attributes in the tree.</summary>
    public int AttributeCount { get; }

    /// <summary>The number of namespace bindings in the tree.</summary>
    public int NamespaceCount { get; }

    /// <summary>
    /// Orders this tree among all trees in the process. Document order between nodes of different trees
    /// is stable but implementation-dependent (XDM 1.0 §2.4); XmlZoat orders by tree creation.
    /// </summary>
    public int Sequence { get; }

    /// <summary>The unparsed entities and notations the document's DTD declared, or null if it declared none.</summary>
    public DtdInfo? Dtd { get; }

    /// <summary>The schema annotations the node arrays do not hold, or null for a tree that was not validated.</summary>
    public TreeAnnotations? Annotations { get; }

    /// <summary>The registry that resolves the type codes of this tree, or null when they are all built-in codes.</summary>
    public Types.TypeRegistry? Types => Annotations?.Types;

    /// <summary>Whether any element or attribute has a type annotation other than the untyped ones: a validated tree, or one whose DTD declared attribute types.</summary>
    public bool HasTypeInformation
    {
        get
        {
            if (Annotations is not null)
            {
                return true;
            }

            foreach (int code in AttType)
            {
                if (code != global::XmlZoat.Core.Types.TypeCodes.UntypedAtomic)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>The is-id and is-idref properties of the attribute <paramref name="attribute"/> (an index into the attribute arrays): those of its type, and those recorded when the annotation was dropped.</summary>
    public IdProperties AttributeIdProperties(int attribute) =>
        (Annotations?.AttributeIds(attribute) ?? IdProperties.None) | IdPropertiesOf(AttType[attribute]);

    /// <summary>The is-id and is-idref properties of the element <paramref name="node"/>.</summary>
    public IdProperties ElementIdProperties(int node) =>
        (Annotations?.ElementIds(node) ?? IdProperties.None) | IdPropertiesOf(TypeCode(node));

    private IdProperties IdPropertiesOf(int code)
    {
        if (code == global::XmlZoat.Core.Types.TypeCodes.ID)
        {
            return IdProperties.Id;
        }

        if (code == global::XmlZoat.Core.Types.TypeCodes.IDREF || code == global::XmlZoat.Core.Types.TypeCodes.IDREFS)
        {
            return IdProperties.IdRef;
        }

        if (code < global::XmlZoat.Core.Types.TypeCodes.BuiltInCount || Annotations?.Types is not { } registry)
        {
            return IdProperties.None;
        }

        // A type derived by restriction from xs:ID, xs:IDREF or xs:IDREFS has the same property.
        global::XmlZoat.Core.Types.SchemaType type = registry.Get(code);
        return type.IsSameOrDerivedFrom(global::XmlZoat.Core.Types.BuiltInTypes.ID) ? IdProperties.Id
            : type.IsSameOrDerivedFrom(global::XmlZoat.Core.Types.BuiltInTypes.IDREF) || type.IsSameOrDerivedFrom(global::XmlZoat.Core.Types.BuiltInTypes.IDREFS) ? IdProperties.IdRef
            : IdProperties.None;
    }
    /// <summary>Whether the element <paramref name="node"/> is nilled (XDM 1.0 §5.9 dm:nilled).</summary>
    public bool IsNilled(int node) => Annotations is not null && Annotations.IsNilled(node);

    /// <summary>The document URI or base URI of the document node, if known.</summary>
    public string? DocumentUri { get; }

    /// <summary>Whether a query constructor made the tree. <see cref="DocumentUri"/> then holds the base URI only; a constructed document has no document URI (XQuery 1.0 §3.7).</summary>
    public bool IsConstructed { get; }

    public NodeKind Kind(int node) => (NodeKind)KindArray[node];

    public int Depth(int node) => DepthArray[node];

    /// <summary>The expanded name code of an element or processing instruction target; -1 for other kinds.</summary>
    public int NameCode(int node) => NameArray[node];

    /// <summary>The schema type annotation of an element.</summary>
    public int TypeCode(int node) => TypeArray[node];

    public string Prefix(int node) => Prefixes[PrefixArray[node]];

    /// <summary>The parent node number, or -1 for the document node.</summary>
    public int Parent(int node)
    {
        if (node == 0)
        {
            return -1;
        }

        if (Volatile.Read(ref _parents) is { } parents)
        {
            return parents[node];
        }

        // Follow next-sibling links to the last child, whose link is the parent.
        int n = NextArray[node];
        for (int steps = 0; n > node; steps++)
        {
            if (steps == MaximumSiblingSteps)
            {
                return BuildParents()[node];
            }

            node = n;
            n = NextArray[node];
        }

        return n;
    }

    // A node with many following siblings is found once this way; after that the array answers for every node. A tree with no long sibling lists, and one never asked, costs nothing.
    private int[] BuildParents()
    {
        var parents = new int[Count];
        parents[0] = -1;
        for (int i = Count - 1; i > 0; i--)
        {
            // A later sibling is already filled in, because the walk is from the end.
            int n = NextArray[i];
            parents[i] = n > i ? parents[n] : n;
        }

        // Trees are shared between threads. Two may build the array at once; both results are the same.
        Volatile.Write(ref _parents, parents);
        return parents;
    }

    /// <summary>The next sibling, or -1.</summary>
    public int NextSibling(int node)
    {
        int n = NextArray[node];
        return n > node ? n : -1;
    }

    public bool HasChildren(int node) => node + 1 < Count && DepthArray[node + 1] > DepthArray[node];

    /// <summary>The first child, or -1.</summary>
    public int FirstChild(int node) => HasChildren(node) ? node + 1 : -1;

    /// <summary>One past the last descendant of <paramref name="node"/>.</summary>
    public int SubtreeEnd(int node)
    {
        int depth = DepthArray[node];
        int i = node + 1;
        while (i < Count && DepthArray[i] > depth)
        {
            i++;
        }

        return i;
    }

    /// <summary>The character content of a text, comment or processing-instruction node.</summary>
    public ReadOnlySpan<char> Content(int node) => new(Chars, AlphaArray[node], BetaArray[node]);

    /// <summary>Whether a text node contains only whitespace.</summary>
    public bool IsWhitespaceText(int node) => WhitespaceArray[node];

    /// <summary>The index of the first attribute of an element and the count; the range is empty for no attributes.</summary>
    public IndexRange Attributes(int element)
    {
        int first = AlphaArray[element];
        int n = 0;
        while (first + n < AttributeCount && AttParent[first + n] == element)
        {
            n++;
        }

        return new IndexRange(first, n);
    }

    /// <summary>The index of the first namespace binding of an element and the count.</summary>
    public IndexRange NamespaceBindings(int element)
    {
        int first = BetaArray[element];
        int n = 0;
        while (first + n < NamespaceCount && NsParent[first + n] == element)
        {
            n++;
        }

        return new IndexRange(first, n);
    }

    /// <summary>The XDM string value of a node (XDM 1.0 §5.13): descendant text for documents and elements.</summary>
    public string StringValue(int node)
    {
        switch (Kind(node))
        {
            case NodeKind.Document:
            case NodeKind.Element:
                int end = SubtreeEnd(node);
                int single = -1;
                int total = 0;
                for (int i = node + 1; i < end; i++)
                {
                    if (KindArray[i] == (byte)NodeKind.Text)
                    {
                        if (total == 0)
                        {
                            single = i;
                        }

                        total += BetaArray[i];
                    }
                }

                if (total == 0)
                {
                    return string.Empty;
                }

                if (single >= 0 && BetaArray[single] == total)
                {
                    return new string(Chars, AlphaArray[single], total);
                }

                var buffer = new char[total];
                int pos = 0;
                for (int i = node + 1; i < end; i++)
                {
                    if (KindArray[i] == (byte)NodeKind.Text)
                    {
                        Array.Copy(Chars, AlphaArray[i], buffer, pos, BetaArray[i]);
                        pos += BetaArray[i];
                    }
                }

                return new string(buffer);

            default:
                return new string(Chars, AlphaArray[node], BetaArray[node]);
        }
    }
}

/// <summary>A run of consecutive entries in an attribute or namespace array.</summary>
internal readonly struct IndexRange
{
    public IndexRange(int first, int count)
    {
        First = first;
        Count = count;
    }

    public int First { get; }

    public int Count { get; }

    public int End => First + Count;
}
