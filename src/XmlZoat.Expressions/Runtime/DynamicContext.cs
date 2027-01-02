using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Threading;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Expressions.Runtime;

/// <summary>
/// The dynamic evaluation context (XPath 2.0 §2.1.2; design.md Section 9): the focus, a slot-indexed
/// variable frame, the stable current date and time, the implicit timezone and the recursion guard.
/// A context belongs to one thread.
/// </summary>
internal sealed class DynamicContext
{
    /// <summary>The default limit on nested evaluation depth, chosen to stay far below the CLR stack limit.</summary>
    public const int DefaultMaxDepth = 1000;

    private Item? _contextItem;
    private int _position;
    private int _size = -1;
    private Func<int>? _sizeProvider;
    private int _depth;

    /// <summary>Creates a context with <paramref name="variableSlots"/> variable slots.</summary>
    public DynamicContext(int variableSlots = 0)
    {
        Variables = new SequenceValue[variableSlots];
    }

    /// <summary>The variable frame, indexed by the slots the compiler assigned.</summary>
    public SequenceValue[] Variables { get; private set; }

    /// <summary>The instant fixed for one execution: fn:current-dateTime and friends return it (F&amp;O 1.0 §16.4).</summary>
    public DateTimeOffset CurrentDateTime { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The implicit timezone offset, in minutes (XPath 2.0 §2.1.2).</summary>
    public int ImplicitTimezoneMinutes { get; set; }

    /// <summary>The static base URI (XPath 2.0 §2.1.1), or null when none is defined.</summary>
    public string? StaticBaseUri { get; set; }

    /// <summary>Fetches the documents <c>fn:doc</c> and <c>fn:collection</c> read. The default allows nothing.</summary>
    public IResourceResolver ResourceResolver { get; set; } = DenyAllResourceResolver.Instance;

    /// <summary>When set, documents read by <c>fn:doc</c> have their XInclude inclusions expanded with these options.</summary>
    public XIncludeOptions? XInclude { get; set; }

    /// <summary>Supplies the contents of collections for <c>fn:collection</c>; null means no collection exists.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }

    /// <summary>The documents loaded during this execution, so <c>fn:doc</c> returns the same node for the same URI (F&amp;O 1.0 §15.5.4).</summary>
    internal Dictionary<string, NodeItem> DocumentPool { get; private set; } = new(StringComparer.Ordinal);

    /// <summary>Receives the label and value of each <c>fn:trace</c> call; null discards them (F&amp;O 1.0 §3.2.2, output is implementation-dependent).</summary>
    public Action<string, Item[]>? TraceHandler { get; set; }

    /// <summary>Raises <see cref="OperationCanceledException"/> at loop back-edges when signalled.</summary>
    public CancellationToken CancellationToken { get; set; }

    /// <summary>The default collation (XPath 2.0 §2.1.2), used by functions called without a collation argument.</summary>
    public ICollation DefaultCollation { get; set; } = CodepointCollation.Instance;

    /// <summary>The collations a collation argument can name. A compiled expression sets this from its static context.</summary>
    public ICollationRegistry Collations { get; set; } = CollationRegistry.Default;

    /// <summary>Resolves the collation named by <paramref name="uri"/>, raising FOCH0002 if it is not known.</summary>
    public ICollation ResolveCollation(string uri)
    {
        ICollation? found = Collations.Find(uri);
        if (found is null && !Functions.UriResolver.IsAbsolute(uri) && StaticBaseUri is string baseUri && Functions.UriResolver.IsAbsolute(baseUri))
        {
            // A relative collation URI is resolved against the static base URI (F&O 1.0 §7.3).
            found = Collations.Find(Functions.UriResolver.Resolve(uri, baseUri));
        }

        return found ?? throw ErrorCodes.CreateException(ErrorCodes.FOCH0002, "The collation '" + uri + "' is not supported.");
    }

    /// <summary>The most levels of nested evaluation allowed before XmlZoat raises a catchable error.</summary>
    public int MaxDepth { get; set; } = DefaultMaxDepth;

    /// <summary>Whether a context item is defined.</summary>
    public bool HasFocus => _contextItem is not null;

    /// <summary>The context item. Raises XPDY0002 when absent.</summary>
    public Item ContextItem =>
        _contextItem ?? throw ErrorCodes.CreateException(ErrorCodes.XPDY0002, "The context item is absent.");

    /// <summary>The context position, 1-based. Raises XPDY0002 when absent.</summary>
    public int Position => _contextItem is null ? throw ErrorCodes.CreateException(ErrorCodes.XPDY0002, "The context position is absent.") : _position;

    /// <summary>
    /// The context size. When the size was not known up front it is computed on first use, so a path that
    /// never calls <c>last()</c> never pays for counting.
    /// </summary>
    public int Size
    {
        get
        {
            if (_contextItem is null)
            {
                throw ErrorCodes.CreateException(ErrorCodes.XPDY0002, "The context size is absent.");
            }

            if (_size < 0)
            {
                _size = _sizeProvider!();
            }

            return _size;
        }
    }

    /// <summary>Sets the focus. <paramref name="sizeProvider"/> is called lazily if <c>last()</c> is evaluated.</summary>
    public void SetFocus(Item? item, int position, int size, Func<int>? sizeProvider = null)
    {
        _contextItem = item;
        _position = position;
        _size = size;
        _sizeProvider = sizeProvider;
    }

    /// <summary>A saved focus, restored with <see cref="RestoreFocus"/>.</summary>
    public readonly struct SavedFocus
    {
        internal SavedFocus(Item? item, int position, int size, Func<int>? provider)
        {
            Item = item;
            Position = position;
            Size = size;
            Provider = provider;
        }

        internal Item? Item { get; }

        internal int Position { get; }

        internal int Size { get; }

        internal Func<int>? Provider { get; }
    }

    /// <summary>Captures the focus so an expression can change it and put it back.</summary>
    public SavedFocus SaveFocus() => new(_contextItem, _position, _size, _sizeProvider);

    /// <summary>Restores a focus captured by <see cref="SaveFocus"/>.</summary>
    public void RestoreFocus(SavedFocus saved) => SetFocus(saved.Item, saved.Position, saved.Size, saved.Provider);

    /// <summary>Ensures the variable frame has at least <paramref name="slots"/> entries.</summary>
    public void EnsureSlots(int slots)
    {
        if (Variables.Length < slots)
        {
            var bigger = new SequenceValue[slots];
            Array.Copy(Variables, bigger, Variables.Length);
            Variables = bigger;
        }
    }

    /// <summary>
    /// Enters one level of nested evaluation. Dispose of the returned scope to leave it. Exceeding
    /// <see cref="MaxDepth"/> raises a catchable error instead of overflowing the stack.
    /// </summary>
    public DepthScope EnterDepth()
    {
        if (++_depth > MaxDepth)
        {
            _depth--;
            throw new XmlZoatDynamicException(
                ErrorCodes.FOER0000,
                "The evaluation is nested more than " + MaxDepth.ToString(System.Globalization.CultureInfo.InvariantCulture) + " levels deep.");
        }

        // A level can be many method calls deep, and a thread can have a small stack, so the count alone does not prevent an overflow.
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }
        catch (InsufficientExecutionStackException)
        {
            _depth--;
            throw new XmlZoatDynamicException(
                ErrorCodes.FOER0000,
                "The evaluation is nested too deeply for the stack of this thread, at " + _depth.ToString(System.Globalization.CultureInfo.InvariantCulture) + " levels.");
        }

        return new DepthScope(this);
    }

    // ---- Frames and prolog variables (XQuery 1.0 §4.14, §4.15) ----

    private DynamicContext? _root;
    private GlobalVariable[]? _globalDefinitions;
    private SequenceValue[]? _globalValues;
    private byte[]? _globalState;

    private Dictionary<JoinPlan, JoinState>? _joinStates;
    private int _joinLookups;

    /// <summary>The join indexes of the run, kept by the context it started in.</summary>
    internal Dictionary<JoinPlan, JoinState> JoinStates => Root._joinStates ??= new Dictionary<JoinPlan, JoinState>();

    /// <summary>How many times in the run an index answered for a <c>for</c> clause.</summary>
    internal int JoinLookups => Root._joinLookups;

    internal void CountJoinLookup() => Root._joinLookups++;

    /// <summary>The context a query started in; its frame holds the host-supplied variables. Null in the root itself.</summary>
    private DynamicContext Root => _root ?? this;

    /// <summary>Declares the variables of the prolog for this execution.</summary>
    internal void SetGlobals(GlobalVariable[] definitions)
    {
        _globalDefinitions = definitions;
        _globalValues = new SequenceValue[definitions.Length];
        _globalState = new byte[definitions.Length];
    }

    /// <summary>State a host language keeps per invocation (XSLT: the current template rule, mode and tunnel parameters); copied into frames, reset for global variables.</summary>
    internal object? Host { get; set; }

    /// <summary>State a host language keeps for the whole run (XSLT: key indexes, generated identifiers); shared by every frame, never reset.</summary>
    internal object? Shared { get; set; }

    /// <summary>
    /// Creates the context for one call of a user function: a fresh frame of <paramref name="slots"/> variables and no
    /// focus, sharing everything else (the clock, resolvers, document pool and prolog variables) with this one.
    /// </summary>
    internal DynamicContext CreateFrame(int slots)
    {
        var frame = new DynamicContext(slots)
        {
            CurrentDateTime = CurrentDateTime,
            ImplicitTimezoneMinutes = ImplicitTimezoneMinutes,
            StaticBaseUri = StaticBaseUri,
            ResourceResolver = ResourceResolver,
            XInclude = XInclude,
            CollectionResolver = CollectionResolver,
            DocumentPool = DocumentPool,
            TraceHandler = TraceHandler,
            CancellationToken = CancellationToken,
            DefaultCollation = DefaultCollation,
            Collations = Collations,
            MaxDepth = MaxDepth,
        };
        frame._depth = _depth;
        frame._root = Root;
        frame._globalDefinitions = _globalDefinitions;
        frame._globalValues = _globalValues;
        frame.Host = Host;
        frame.Shared = Shared;
        frame._globalState = _globalState;
        return frame;
    }

    /// <summary>Evaluates every initialized prolog variable in declaration order, so an error in one is raised even if nothing reads it.</summary>
    internal void InitializeGlobals()
    {
        if (_globalDefinitions is null)
        {
            return;
        }

        for (int i = 0; i < _globalDefinitions.Length; i++)
        {
            if (_globalDefinitions[i].Init is not null)
            {
                GetGlobal(i);
            }
        }
    }

    /// <summary>Supplies the value of the variable at <paramref name="index"/> before anything reads it, such as a stylesheet parameter the caller set.</summary>
    internal void PresetGlobal(int index, Item[] items)
    {
        _globalValues![index] = new SequenceValue(items);
        _globalState![index] = 2;
    }

    /// <summary>The value of a prolog variable, evaluated on first use. A variable that depends on itself is XQST0054.</summary>
    internal Item[] GetGlobal(int index)
    {
        GlobalVariable definition = _globalDefinitions![index];
        if (_globalState![index] == 2)
        {
            return _globalValues![index].Items;
        }

        if (_globalState[index] == 1)
        {
            throw ErrorCodes.CreateException(definition.CircularityError ?? ErrorCodes.XQST0054, "The variable $" + definition.Name.LocalName + " depends on itself.");
        }

        Item[] items;
        _globalState[index] = 1;
        try
        {
            if (definition.Init is null)
            {
                if (definition.ExternalSlot < 0)
                {
                    throw ErrorCodes.CreateException(ErrorCodes.XPDY0002, "No value was supplied for the external variable $" + definition.Name.LocalName + ".");
                }

                Item[] supplied = Root.Variables[definition.ExternalSlot].Items;
                items = new ArgumentConversion(new ConstantExpression(supplied), definition.Type).Iterate(this).ToArray();
            }
            else
            {
                DynamicContext frame = CreateFrame(definition.SlotCount);
                frame.Host = null;
                DynamicContext start = Root;
                if (start.HasFocus)
                {
                    frame.SetFocus(start.ContextItem, start.Position, start._size, start._sizeProvider);
                }

                items = definition.Init.Iterate(frame).ToArray();
            }
        }
        catch
        {
            _globalState[index] = 0;
            throw;
        }

        _globalValues![index] = new SequenceValue(items);
        _globalState[index] = 2;
        return items;
    }

    /// <summary>Throws if cancellation was requested.</summary>
    public void ThrowIfCancelled() => CancellationToken.ThrowIfCancellationRequested();

    /// <summary>Leaves a depth level on disposal.</summary>
    public readonly struct DepthScope : IDisposable
    {
        private readonly DynamicContext _context;

        internal DepthScope(DynamicContext context) => _context = context;

        /// <inheritdoc />
        public void Dispose() => _context._depth--;
    }
}

/// <summary>A variable's value: a sequence that can be read repeatedly.</summary>
internal readonly struct SequenceValue
{
    private readonly Item[]? _items;

    public SequenceValue(Item[] items) => _items = items;

    /// <summary>The items. A default (unset) value is the empty sequence.</summary>
    public Item[] Items => _items ?? Array.Empty<Item>();

    /// <summary>A new iterator over the items.</summary>
    public SequenceIterator Iterate() => SequenceIterator.Of(Items);
}
