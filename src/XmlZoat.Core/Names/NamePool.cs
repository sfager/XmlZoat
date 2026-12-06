using System;
using System.Collections.Concurrent;
using System.Threading;

namespace XmlZoat.Core.Names;

/// <summary>
/// Interns expanded names (<c>{uri}local</c>) and namespace URIs to dense <see cref="int"/> codes
/// (design.md Section 5, "Node store").
/// </summary>
/// <remarks>
/// <para>
/// A name code identifies a (namespace URI, local name) pair; prefixes are not part of it. Codes are
/// allocated sequentially from 0 and never reused, so two names are equal exactly when their codes
/// are equal. Each name code also records the code of its namespace URI, which makes namespace tests
/// (<c>ns:*</c>) an integer comparison.
/// </para>
/// <para>
/// Reads are lock-free: lookups go through <see cref="ConcurrentDictionary{TKey, TValue}"/> and the
/// reverse tables are append-only chunked arrays. Allocation takes a lock. <see cref="Shared"/> is the
/// process-wide pool; independent pools exist for tests and isolation.
/// </para>
/// </remarks>
internal sealed class NamePool
{
    private const int ChunkShift = 10;
    private const int ChunkSize = 1 << ChunkShift;
    private const int ChunkMask = ChunkSize - 1;

    private readonly object _allocationLock = new();
    private readonly ConcurrentDictionary<string, int> _uriCodes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<NameKey, int> _nameCodes = new();
    private readonly ChunkedArray<string> _uris = new();
    private readonly ChunkedArray<string> _localNames = new();
    private readonly ChunkedArray<int> _nameUriCodes = new();
    private int _uriCount;
    private int _nameCount;

    /// <summary>Creates a pool with the well-known namespace URIs pre-allocated (see <see cref="UriCodes"/>).</summary>
    public NamePool()
    {
        foreach (string uri in UriCodes.Predefined)
        {
            AllocateUriCode(uri);
        }
    }

    /// <summary>The process-wide pool.</summary>
    public static NamePool Shared { get; } = new();

    /// <summary>The number of names allocated so far.</summary>
    public int NameCount => Volatile.Read(ref _nameCount);

    /// <summary>The number of namespace URIs allocated so far.</summary>
    public int UriCount => Volatile.Read(ref _uriCount);

    /// <summary>Returns the code for <paramref name="uri"/>, allocating one if needed.</summary>
    public int AllocateUriCode(string uri)
    {
        if (uri is null)
        {
            throw new ArgumentNullException(nameof(uri));
        }

        if (_uriCodes.TryGetValue(uri, out int code))
        {
            return code;
        }

        lock (_allocationLock)
        {
            if (_uriCodes.TryGetValue(uri, out code))
            {
                return code;
            }

            code = _uriCount;
            _uris.Set(code, uri);
            Volatile.Write(ref _uriCount, code + 1);
            _uriCodes[uri] = code;
            return code;
        }
    }

    /// <summary>Returns the code for <paramref name="uri"/> if it has been allocated.</summary>
    public bool TryGetUriCode(string uri, out int uriCode) => _uriCodes.TryGetValue(uri, out uriCode);

    /// <summary>Returns the URI for a URI code.</summary>
    public string GetUri(int uriCode)
    {
        if ((uint)uriCode >= (uint)UriCount)
        {
            throw new ArgumentOutOfRangeException(nameof(uriCode));
        }

        return _uris.Get(uriCode);
    }

    /// <summary>Returns the name code for <c>{uri}localName</c>, allocating one if needed.</summary>
    public int Allocate(string uri, string localName)
    {
        if (uri is null)
        {
            throw new ArgumentNullException(nameof(uri));
        }

        if (string.IsNullOrEmpty(localName))
        {
            throw new ArgumentException("A name must have a local part.", nameof(localName));
        }

        var key = new NameKey(uri, localName);
        if (_nameCodes.TryGetValue(key, out int code))
        {
            return code;
        }

        int uriCode = AllocateUriCode(uri);
        lock (_allocationLock)
        {
            if (_nameCodes.TryGetValue(key, out code))
            {
                return code;
            }

            code = _nameCount;
            _localNames.Set(code, localName);
            _nameUriCodes.Set(code, uriCode);
            Volatile.Write(ref _nameCount, code + 1);

            // Publishing through the dictionary happens after the reverse tables are written, so any
            // thread that obtains this code can read them.
            _nameCodes[key] = code;
            return code;
        }
    }

    /// <summary>Looks up the name code for <c>{uri}localName</c> without allocating.</summary>
    public bool TryGetNameCode(string uri, string localName, out int nameCode) =>
        _nameCodes.TryGetValue(new NameKey(uri, localName), out nameCode);

    /// <summary>Returns the local name of a name code.</summary>
    public string GetLocalName(int nameCode)
    {
        CheckNameCode(nameCode);
        return _localNames.Get(nameCode);
    }

    /// <summary>Returns the URI code of a name code.</summary>
    public int GetUriCode(int nameCode)
    {
        CheckNameCode(nameCode);
        return _nameUriCodes.Get(nameCode);
    }

    /// <summary>Returns the namespace URI of a name code.</summary>
    public string GetNamespaceUri(int nameCode) => _uris.Get(GetUriCode(nameCode));

    /// <summary>Returns the name in Clark notation, <c>{uri}local</c>, or the bare local name when there is no namespace.</summary>
    public string GetClarkName(int nameCode)
    {
        string uri = GetNamespaceUri(nameCode);
        string local = GetLocalName(nameCode);
        return uri.Length == 0 ? local : "{" + uri + "}" + local;
    }

    private void CheckNameCode(int nameCode)
    {
        if ((uint)nameCode >= (uint)NameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(nameCode));
        }
    }

    private readonly struct NameKey : IEquatable<NameKey>
    {
        private readonly string _uri;
        private readonly string _local;

        public NameKey(string uri, string local)
        {
            _uri = uri;
            _local = local;
        }

        public bool Equals(NameKey other) =>
            string.Equals(_local, other._local, StringComparison.Ordinal) &&
            string.Equals(_uri, other._uri, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is NameKey other && Equals(other);

        public override int GetHashCode() =>
            unchecked((StringComparer.Ordinal.GetHashCode(_local) * 31) + StringComparer.Ordinal.GetHashCode(_uri));
    }

    /// <summary>
    /// An append-only array that grows by adding fixed-size chunks, so existing entries never move
    /// and readers need no lock. Writers must be serialised by the caller.
    /// </summary>
    private sealed class ChunkedArray<T>
    {
        private T[][] _chunks = { new T[ChunkSize] };

        public T Get(int index) => Volatile.Read(ref _chunks)[index >> ChunkShift][index & ChunkMask];

        public void Set(int index, T value)
        {
            int chunk = index >> ChunkShift;
            T[][] chunks = _chunks;
            if (chunk >= chunks.Length)
            {
                var grown = new T[chunks.Length * 2][];
                Array.Copy(chunks, grown, chunks.Length);
                for (int i = chunks.Length; i < grown.Length; i++)
                {
                    grown[i] = new T[ChunkSize];
                }

                chunks = grown;
                Volatile.Write(ref _chunks, grown);
            }

            chunks[chunk][index & ChunkMask] = value;
        }
    }
}
