using System;
using System.Collections.Generic;
using System.IO;

namespace XmlZoat;

/// <summary>A request for one external resource, passed to an <see cref="IResourceResolver"/>.</summary>
public sealed class ResourceRequest
{
    /// <summary>Creates a request.</summary>
    /// <param name="absoluteUri">The absolute URI to fetch, with any fragment removed.</param>
    /// <param name="accept">The media types the caller prefers (an HTTP <c>Accept</c> value), or null.</param>
    /// <param name="acceptLanguage">The languages the caller prefers, or null.</param>
    public ResourceRequest(string absoluteUri, string? accept = null, string? acceptLanguage = null)
    {
        AbsoluteUri = absoluteUri ?? throw new ArgumentNullException(nameof(absoluteUri));
        Accept = accept;
        AcceptLanguage = acceptLanguage;
    }

    /// <summary>The absolute URI to fetch.</summary>
    public string AbsoluteUri { get; }

    /// <summary>The preferred media types, or null.</summary>
    public string? Accept { get; }

    /// <summary>The preferred languages, or null.</summary>
    public string? AcceptLanguage { get; }
}

/// <summary>
/// Fetches every external resource XmlZoat reads (design.md §6, "Resource resolution"). By default nothing can be
/// fetched: a host opts in by supplying a resolver.
/// </summary>
public interface IResourceResolver
{
    /// <summary>Opens the resource, or returns null if it does not exist or the resolver does not allow it. The caller disposes the stream.</summary>
    Stream? Open(ResourceRequest request);
}

/// <summary>
/// Optionally implemented by an <see cref="IResourceResolver"/> that can tell a resource that does not exist from one it will
/// not open. <see cref="IResourceResolver.Open"/> returns null for both; a caller that treats a missing resource differently
/// from a blocked one (for example a schema compiler, for an <c>xs:include</c> of a missing document) asks this after a null.
/// </summary>
public interface IMissingResourceDetector
{
    /// <summary>True only when the resolver would have opened the resource had it existed, and it does not.</summary>
    bool IsMissing(ResourceRequest request);
}

/// <summary>Supplies the URIs of the documents in a collection, for <c>fn:collection</c>.</summary>
public interface ICollectionResolver
{
    /// <summary>
    /// Returns the absolute document URIs of the collection named by <paramref name="collectionUri"/> (null for the
    /// default collection), or null if there is no such collection.
    /// </summary>
    IReadOnlyList<string>? ResolveCollection(string? collectionUri);
}

/// <summary>
/// Resolves <c>file:</c> URIs under a fixed set of allowed directories and nothing else, so a stylesheet or query
/// cannot read outside them. Links inside an allowed directory that point elsewhere are followed by the operating system.
/// </summary>
public sealed class FileSystemResourceResolver : IResourceResolver, IMissingResourceDetector
{
    private readonly string[] _directories;

    /// <summary>Creates a resolver that allows the given directories and everything beneath them.</summary>
    public FileSystemResourceResolver(params string[] allowedDirectories)
    {
        if (allowedDirectories is null)
        {
            throw new ArgumentNullException(nameof(allowedDirectories));
        }

        _directories = new string[allowedDirectories.Length];
        for (int i = 0; i < _directories.Length; i++)
        {
            string full = Path.GetFullPath(allowedDirectories[i]);
            _directories[i] = full.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? full : full + Path.DirectorySeparatorChar;
        }
    }

    /// <inheritdoc />
    public Stream? Open(ResourceRequest request)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (!Uri.TryCreate(request.AbsoluteUri, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
        {
            return null;
        }

        string path = Path.GetFullPath(uri.LocalPath);
        StringComparison comparison = Path.DirectorySeparatorChar != '/' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (string directory in _directories)
        {
            if (path.StartsWith(directory, comparison))
            {
                return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool IsMissing(ResourceRequest request)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (!Uri.TryCreate(request.AbsoluteUri, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
        {
            return false;
        }

        string path = Path.GetFullPath(uri.LocalPath);
        StringComparison comparison = Path.DirectorySeparatorChar != '/' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (string directory in _directories)
        {
            if (path.StartsWith(directory, comparison))
            {
                return !File.Exists(path);
            }
        }

        return false;
    }
}

/// <summary>The resolver used when none is configured: it allows nothing.</summary>
internal sealed class DenyAllResourceResolver : IResourceResolver
{
    public static DenyAllResourceResolver Instance { get; } = new();

    public Stream? Open(ResourceRequest request) => null;
}
