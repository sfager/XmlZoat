using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace XmlZoat;

/// <summary>
/// The standard <see cref="ICollationRegistry"/>. <see cref="Default"/> is read-only and shared; call
/// <see cref="Create"/> for a registry to add your own collations to. Reads and registrations are thread-safe,
/// but register collations before compiling the expressions that use them.
/// </summary>
public sealed class CollationRegistry : ICollationRegistry
{
    private readonly ConcurrentDictionary<string, ICollation> _byUri = new(StringComparer.Ordinal);
    private readonly bool _readOnly;

    private CollationRegistry(bool readOnly)
    {
        _readOnly = readOnly;
        _byUri[StandardCollations.Codepoint.Uri] = StandardCollations.Codepoint;
        _byUri[StandardCollations.HtmlAsciiCaseInsensitive.Uri] = StandardCollations.HtmlAsciiCaseInsensitive;
    }

    /// <summary>The shared read-only registry holding only the codepoint and HTML ASCII case-insensitive collations.</summary>
    public static CollationRegistry Default { get; } = new(readOnly: true);

    /// <summary>Creates a registry that holds the standard collations and accepts more.</summary>
    public static CollationRegistry Create() => new(readOnly: false);

    /// <inheritdoc />
    public IReadOnlyCollection<string> Uris => (IReadOnlyCollection<string>)_byUri.Keys;

    /// <inheritdoc />
    public void Register(ICollation collation)
    {
        if (collation is null)
        {
            throw new ArgumentNullException(nameof(collation));
        }

        if (_readOnly)
        {
            throw new InvalidOperationException("The default collation registry is read-only. Use CollationRegistry.Create() for a registry you can add to.");
        }

        _byUri[collation.Uri] = collation;
    }

    /// <inheritdoc />
    public ICollation? Find(string uri) => uri is not null && _byUri.TryGetValue(uri, out ICollation? c) ? c : null;
}
