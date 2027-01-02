using System;
using System.Collections.Generic;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Trees;

/// <summary>
/// Builds a <see cref="TinyTree"/> from events (design.md Section 5). One builder serves parsed
/// documents and the temporary trees that XSLT and XQuery constructors create. A builder makes one tree.
/// </summary>
/// <remarks>
/// Adjacent text events merge into one node and empty text is dropped, so the result never has adjacent
/// text nodes (XDM 1.0 §6.7.1). If the first event is not <see cref="StartDocument"/>, a document node is
/// created implicitly.
/// </remarks>
internal sealed class TreeBuilder : IXdmEventSink, IXdmDtdSink, IXdmAnnotationSink
{
    // A parsed document starts with room for some nodes. A fragment is what a constructor builds, often a single node, so it
    // starts small. Attributes, namespaces, prefixes and the stack of open nodes are allocated when first used.
    private const int DocumentCapacity = 64;
    private const int FragmentCapacity = 1;

    private static readonly string[] NoPrefixes = { string.Empty };

    private byte[] _kind;
    private short[] _depth;
    private int[] _next;
    private int[] _name;
    private int[] _prefix;
    private int[] _alpha;
    private int[] _beta;
    private int[] _type;
    private bool[] _whitespace;
    private char[] _chars;
    private int _count;
    private int _charCount;

    private int[] _attParent = Array.Empty<int>();
    private int[] _attName = Array.Empty<int>();
    private int[] _attPrefix = Array.Empty<int>();
    private string[] _attValue = Array.Empty<string>();
    private int[] _attType = Array.Empty<int>();
    private int _attCount;

    private int[] _nsParent = Array.Empty<int>();
    private string[] _nsPrefix = Array.Empty<string>();
    private string[] _nsUri = Array.Empty<string>();
    private int _nsCount;

    private List<string>? _prefixes;
    private Dictionary<string, int>? _prefixIndex;

    // _open[level] is the node whose children are being added; _last[level] its latest child (or -1).
    private int[] _open = Array.Empty<int>();
    private int[] _last = Array.Empty<int>();
    private int _level = -1;

    private TypeRegistry? _types;
    private HashSet<int>? _nilled;
    private Dictionary<int, AtomicValue[]>? _elementValues;
    private Dictionary<int, AtomicValue[]>? _attributeValues;
    private Dictionary<int, IdProperties>? _attributeIds;
    private Dictionary<int, IdProperties>? _elementIds;
    private HashSet<int>? _elementOnly;
    private Dictionary<string, UnparsedEntityInfo>? _entities;
    private Dictionary<string, NotationInfo>? _notations;
    private string? _documentUri;
    private bool _documentStarted;
    private bool _documentEnded;
    private bool _inStartTag;
    private bool _textOpen;
    private int _textStart;
    private bool _textAllWhitespace;
    private readonly bool _fragment;

    /// <summary>Makes a builder for a document tree.</summary>
    /// <summary>Whether an attribute that repeats the name of one already on the element replaces it, as XSLT adds attributes (XSLT 2.0 §5.7.1), instead of raising XQDY0025.</summary>
    public bool ReplaceDuplicateAttributes { get; set; }

    public TreeBuilder()
        : this(DocumentCapacity)
    {
    }

    private TreeBuilder(int capacity)
    {
        _kind = new byte[capacity];
        _depth = new short[capacity];
        _next = new int[capacity];
        _name = new int[capacity];
        _prefix = new int[capacity];
        _alpha = new int[capacity];
        _beta = new int[capacity];
        _type = new int[capacity];
        _whitespace = new bool[capacity];
        _chars = capacity == DocumentCapacity ? new char[256] : Array.Empty<char>();
    }

    /// <summary>
    /// Makes a builder. In fragment mode no document node is created implicitly, so the single root may be an
    /// element, text, comment or processing-instruction node, or one parentless attribute: the nodes that XQuery
    /// constructors create (XQuery 1.0 §3.7). <paramref name="baseUri"/> becomes the base URI of the tree.
    /// </summary>
    public TreeBuilder(bool fragment, string? baseUri)
        : this(fragment ? FragmentCapacity : DocumentCapacity)
    {
        _fragment = fragment;
        _documentUri = baseUri;
    }

    /// <summary>
    /// Whether the document has a base URI but no document URI, as a node that was not retrieved by its URI has (fragments always are so).
    /// </summary>
    public bool HasNoDocumentUri { get; set; }

    /// <inheritdoc />
    public void UnparsedEntity(UnparsedEntityInfo entity)
    {
        _entities ??= new Dictionary<string, UnparsedEntityInfo>(StringComparer.Ordinal);
        if (!_entities.ContainsKey(entity.Name))
        {
            _entities[entity.Name] = entity;
        }
    }

    /// <inheritdoc />
    public void Notation(NotationInfo notation)
    {
        _notations ??= new Dictionary<string, NotationInfo>(StringComparer.Ordinal);
        if (!_notations.ContainsKey(notation.Name))
        {
            _notations[notation.Name] = notation;
        }
    }

    /// <inheritdoc />
    public void StartDocument(string? baseUri)
    {
        if (_documentStarted)
        {
            throw new InvalidOperationException("The tree already has a document node.");
        }

        _documentStarted = true;
        _documentUri = baseUri;
        int node = AddNode(NodeKind.Document, -1, 0, 0, 0, TypeCodes.Untyped);
        Push(node);
    }

    /// <inheritdoc />
    public void EndDocument()
    {
        EnsureDocument();
        FlushText();
        if (_level != 0)
        {
            throw new InvalidOperationException("EndDocument was called with an element still open.");
        }

        _inStartTag = false;
        _documentEnded = true;
    }

    /// <inheritdoc />
    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        BeginContent();
        int node = AddNode(NodeKind.Element, nameCode, InternPrefix(prefix), _attCount, _nsCount, typeCode);
        Push(node);
        _inStartTag = true;
    }

    /// <inheritdoc />
    public void UseTypes(TypeRegistry types) => _types = types;

    /// <inheritdoc />
    public void Nilled()
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("The nilled property must follow StartElement directly.");
        }

        (_nilled ??= new HashSet<int>()).Add(_open[_level]);
    }

    /// <inheritdoc />
    public void TypedValue(AtomicValue[] values)
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("The typed value must follow StartElement directly.");
        }

        (_elementValues ??= new Dictionary<int, AtomicValue[]>())[_open[_level]] = values;
    }

    /// <inheritdoc />
    public void ElementOnlyContent()
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("Element-only content must be marked directly after StartElement.");
        }

        (_elementOnly ??= new HashSet<int>()).Add(_open[_level]);
    }

    /// <inheritdoc />
    public void AttributeTypedValue(AtomicValue[] values)
    {
        if (_attCount == 0)
        {
            throw new InvalidOperationException("There is no attribute to give a typed value.");
        }

        (_attributeValues ??= new Dictionary<int, AtomicValue[]>())[_attCount - 1] = values;
    }

    /// <inheritdoc />
    public void AttributeIdProperties(IdProperties properties)
    {
        if (_attCount == 0)
        {
            throw new InvalidOperationException("There is no attribute to give ID properties.");
        }

        (_attributeIds ??= new Dictionary<int, IdProperties>())[_attCount - 1] = properties;
    }

    /// <inheritdoc />
    public void ElementIdProperties(IdProperties properties)
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("ID properties must be given directly after StartElement.");
        }

        (_elementIds ??= new Dictionary<int, IdProperties>())[_open[_level]] = properties;
    }

    /// <inheritdoc />
    public void Namespace(string prefix, string uri)
    {
        if (!_inStartTag)
        {
            throw new InvalidOperationException("Namespace bindings must follow StartElement directly.");
        }

        int parent = _open[_level];
        for (int i = _nsCount - 1; i >= 0 && _nsParent[i] == parent; i--)
        {
            if (string.Equals(_nsPrefix[i], prefix, StringComparison.Ordinal))
            {
                _nsUri[i] = uri;
                return;
            }
        }

        Grow(ref _nsParent, _nsCount);
        Grow(ref _nsPrefix, _nsCount);
        Grow(ref _nsUri, _nsCount);
        _nsParent[_nsCount] = parent;
        _nsPrefix[_nsCount] = prefix;
        _nsUri[_nsCount] = uri;
        _nsCount++;
    }

    /// <inheritdoc />
    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
        bool standalone = _fragment && _level < 0 && _count == 0 && _attCount == 0 && !_documentStarted;
        if (!_inStartTag && !standalone)
        {
            throw new InvalidOperationException("Attributes must follow StartElement directly.");
        }

        int parent = standalone ? -1 : _open[_level];
        for (int i = _attCount - 1; i >= 0 && _attParent[i] == parent; i--)
        {
            if (_attName[i] == nameCode)
            {
                if (ReplaceDuplicateAttributes)
                {
                    _attPrefix[i] = InternPrefix(prefix);
                    _attValue[i] = value;
                    _attType[i] = typeCode;
                    return;
                }

                throw ErrorCodes.CreateException(
                    ErrorCodes.XQDY0025,
                    "Duplicate attribute " + NamePool.Shared.GetClarkName(nameCode) + ".");
            }
        }

        Grow(ref _attParent, _attCount);
        Grow(ref _attName, _attCount);
        Grow(ref _attPrefix, _attCount);
        Grow(ref _attValue, _attCount);
        Grow(ref _attType, _attCount);
        _attParent[_attCount] = parent;
        _attName[_attCount] = nameCode;
        _attPrefix[_attCount] = InternPrefix(prefix);
        _attValue[_attCount] = value;
        _attType[_attCount] = typeCode;
        _attCount++;
    }

    /// <inheritdoc />
    public void EndElement()
    {
        FlushText();
        if (_level < (_fragment ? 0 : 1))
        {
            throw new InvalidOperationException("EndElement without a matching StartElement.");
        }

        _inStartTag = false;
        _level--;
    }

    /// <inheritdoc />
    public void Text(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        EnsureDocument();
        _inStartTag = false;
        if (!_textOpen)
        {
            _textOpen = true;
            _textStart = _charCount;
            _textAllWhitespace = true;
        }

        if (_charCount + text.Length > _chars.Length)
        {
            Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _charCount + text.Length));
        }

        text.CopyTo(new Span<char>(_chars, _charCount, text.Length));
        if (_textAllWhitespace)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (!XmlChars.IsWhitespace(text[i]))
                {
                    _textAllWhitespace = false;
                    break;
                }
            }
        }

        _charCount += text.Length;
    }

    /// <inheritdoc />
    public void Comment(string text)
    {
        BeginContent();
        int start = AppendChars(text);
        int node = AddNode(NodeKind.Comment, -1, 0, start, text.Length, TypeCodes.AnyType);
        _ = node;
    }

    /// <inheritdoc />
    public void ProcessingInstruction(string target, string data)
    {
        BeginContent();
        int start = AppendChars(data);
        int nameCode = NamePool.Shared.Allocate(string.Empty, target);
        AddNode(NodeKind.ProcessingInstruction, nameCode, 0, start, data.Length, TypeCodes.AnyType);
    }

    /// <summary>
    /// Finishes the tree. Open elements are an error; an unterminated document is closed implicitly.
    /// </summary>
    public TinyTree Build()
    {
        if (_fragment)
        {
            FlushText();
            if (_level >= 0 && !_documentEnded)
            {
                throw new InvalidOperationException("The tree has open nodes.");
            }
        }
        else
        {
            EnsureDocument();
            if (!_documentEnded)
            {
                EndDocument();
            }
        }


        return new TinyTree(
            _count, Trim(_kind, _count), Trim(_depth, _count), Trim(_next, _count), Trim(_name, _count), Trim(_prefix, _count),
            Trim(_alpha, _count), Trim(_beta, _count), Trim(_type, _count), Trim(_whitespace, _count), Trim(_chars, _charCount),
            _attCount, Trim(_attParent, _attCount), Trim(_attName, _attCount), Trim(_attPrefix, _attCount), Trim(_attValue, _attCount),
            Trim(_attType, _attCount), _nsCount, Trim(_nsParent, _nsCount), Trim(_nsPrefix, _nsCount), Trim(_nsUri, _nsCount),
            _prefixes?.ToArray() ?? NoPrefixes, _documentUri, _fragment || HasNoDocumentUri,
            _entities is null && _notations is null ? null : new DtdInfo(_entities ?? new Dictionary<string, UnparsedEntityInfo>(), _notations ?? new Dictionary<string, NotationInfo>()),
            _types is null && _nilled is null && _elementValues is null && _attributeValues is null && _elementOnly is null && _attributeIds is null && _elementIds is null
                ? null
                : new TreeAnnotations(_types, _nilled, _elementValues, _attributeValues, _elementOnly, _attributeIds, _elementIds));
    }

    private void BeginContent()
    {
        if (_documentEnded)
        {
            throw new InvalidOperationException("The document has ended.");
        }

        EnsureDocument();
        FlushText();
        _inStartTag = false;
    }

    private void EnsureDocument()
    {
        if (!_documentStarted && !_fragment)
        {
            StartDocument(null);
        }
    }

    /// <summary>Adds a text node of no characters, which only a node with no parent may be (XDM 1.0 §6.7.1); <see cref="Text"/> adds none.</summary>
    public void EmptyTextNode()
    {
        _textOpen = true;
        _textStart = _charCount;
        _textAllWhitespace = true;
        FlushText();
    }

    private void FlushText()
    {
        if (!_textOpen)
        {
            return;
        }

        _textOpen = false;
        int length = _charCount - _textStart;
        int node = AddNode(NodeKind.Text, -1, 0, _textStart, length, TypeCodes.UntypedAtomic);
        _whitespace[node] = _textAllWhitespace;
    }

    private int AppendChars(string text)
    {
        int start = _charCount;
        if (_charCount + text.Length > _chars.Length)
        {
            Array.Resize(ref _chars, Math.Max(_chars.Length * 2, _charCount + text.Length));
        }

        text.CopyTo(0, _chars, _charCount, text.Length);
        _charCount += text.Length;
        return start;
    }

    private int InternPrefix(string prefix)
    {
        if (prefix.Length == 0)
        {
            return 0;
        }

        if (_prefixes is null || _prefixIndex is null)
        {
            _prefixes = new List<string> { string.Empty };
            _prefixIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        if (!_prefixIndex.TryGetValue(prefix, out int index))
        {
            index = _prefixes.Count;
            _prefixes.Add(prefix);
            _prefixIndex.Add(prefix, index);
        }

        return index;
    }

    /// <summary>Appends a node as the last child of the open node. Its <c>next</c> link starts as the parent (last child) and the previous sibling is relinked to it.</summary>
    private int AddNode(NodeKind kind, int name, int prefix, int alpha, int beta, int type)
    {
        int node = _count;
        Grow(ref _kind, node);
        Grow(ref _depth, node);
        Grow(ref _next, node);
        Grow(ref _name, node);
        Grow(ref _prefix, node);
        Grow(ref _alpha, node);
        Grow(ref _beta, node);
        Grow(ref _type, node);
        Grow(ref _whitespace, node);

        _kind[node] = (byte)kind;
        _name[node] = name;
        _prefix[node] = prefix;
        _alpha[node] = alpha;
        _beta[node] = beta;
        _type[node] = type;
        _whitespace[node] = false;
        if (_level < 0)
        {
            _depth[node] = 0;
            _next[node] = -1;
        }
        else
        {
            if (_level + 1 > short.MaxValue)
            {
                throw new XmlZoatDynamicException(ErrorCodes.FOAR0002, "The document is nested too deeply.");
            }

            _depth[node] = (short)(_level + 1);
            _next[node] = _open[_level];
            int previous = _last[_level];
            if (previous >= 0)
            {
                _next[previous] = node;
            }

            _last[_level] = node;
        }

        _count++;
        return node;
    }

    private void Push(int node)
    {
        _level++;
        Grow(ref _open, _level);
        Grow(ref _last, _level);
        _open[_level] = node;
        _last[_level] = -1;
    }

    private static void Grow<T>(ref T[] array, int index)
    {
        if (index >= array.Length)
        {
            Array.Resize(ref array, Math.Max(4, array.Length * 2));
        }
    }

    private static T[] Trim<T>(T[] array, int count)
    {
        if (array.Length == count)
        {
            return array;
        }

        if (count == 0)
        {
            return Array.Empty<T>();
        }

        var result = new T[count];
        Array.Copy(array, result, count);
        return result;
    }
}
