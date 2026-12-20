using System;
using System.Collections.Generic;
using System.IO;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Serves a fixed set of remote URIs from local files and passes every other request to an inner resolver, so a test that
/// imports a W3C schema document the suite does not ship (<c>xlink.xsd</c>, <c>xml.xsd</c>) runs without the network.
/// The mapped files live in <c>tests/XmlZoat.Conformance/Fixtures</c>, outside the pinned suite.
/// </summary>
public sealed class MappedResourceResolver : IResourceResolver
{
    private readonly IResourceResolver _inner;
    private readonly Dictionary<string, string> _map;

    /// <summary>Creates a resolver that maps <paramref name="map"/> (absolute URI to local file) and defers the rest to <paramref name="inner"/>.</summary>
    public MappedResourceResolver(IResourceResolver inner, IReadOnlyDictionary<string, string> map)
    {
        _inner = inner;
        _map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in map)
        {
            _map[entry.Key] = entry.Value;
        }
    }

    /// <summary>The W3C schema documents the XSD suite imports but does not contain, mapped to the fixtures that stand in for them.</summary>
    public static IReadOnlyDictionary<string, string> W3cSchemaDocuments { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["http://www.w3.org/XML/2008/06/xlink.xsd"] = Path.Combine(ConformanceRun.RepositoryRoot, "tests", "XmlZoat.Conformance", "Fixtures", "xlink.xsd"),
        ["http://www.w3.org/2001/xml.xsd"] = Path.Combine(ConformanceRun.RepositoryRoot, "tests", "XmlZoat.Conformance", "Fixtures", "xml.xsd"),
    };

    /// <inheritdoc />
    public Stream? Open(ResourceRequest request)
    {
        if (_map.TryGetValue(request.AbsoluteUri, out string? path))
        {
            return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        }

        return _inner.Open(request);
    }
}
