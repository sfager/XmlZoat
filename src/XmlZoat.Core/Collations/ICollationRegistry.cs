using System.Collections.Generic;

namespace XmlZoat;

/// <summary>The collations known by URI: the statically known and dynamically available collations of XPath 2.0 §2.1.1 and §2.1.2.</summary>
public interface ICollationRegistry
{
    /// <summary>The URIs of the registered collations.</summary>
    IReadOnlyCollection<string> Uris { get; }

    /// <summary>Makes <paramref name="collation"/> available under its <see cref="ICollation.Uri"/>, replacing any collation already there.</summary>
    /// <exception cref="System.InvalidOperationException">The registry is read-only.</exception>
    void Register(ICollation collation);

    /// <summary>Finds the collation with this URI, or returns null if it is not known.</summary>
    ICollation? Find(string uri);
}
