using System;
using System.IO;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Xml.XInclude;
using XmlZoat.XPath;

namespace XmlZoat;

/// <summary>
/// The XInclude 1.0 processor (W3C Recommendation, 2nd edition, 15 November 2006). It replaces each <c>xi:include</c> element of a
/// document by the resource it names, or by its <c>xi:fallback</c> content when the resource cannot be used.
/// </summary>
public static class XIncludeProcessor
{
    /// <summary>Expands the inclusions of <paramref name="document"/> and returns the result as a new document node. The input is not changed.</summary>
    /// <param name="document">A document node.</param>
    /// <param name="options">The options, or null for <see cref="XIncludeOptions.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="document"/> is not a document node.</exception>
    /// <exception cref="XmlZoatDynamicException">A fatal error (XInclude 1.0 §4.1), or a resource error that has no fallback.</exception>
    public static XdmNode Process(XdmNode document, XIncludeOptions? options = null)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (document.Kind != XdmNodeKind.Document)
        {
            throw new ArgumentException("XInclude processing needs a document node.", nameof(document));
        }

        var context = new XIncludeContext(options ?? XIncludeOptions.Default, XPointerXPathEvaluator.Instance);
        var builder = new TreeBuilder();
        var guard = new DocumentGuard(builder, document.DocumentUri);
        string? baseUri = document.Node.Tree.DocumentUri;
        var filter = new XIncludeFilter(context, guard, baseUri, 0, document.Node.Tree);
        if (baseUri is not null)
        {
            context.Active.Add(XIncludeContext.KeyOf(baseUri, null));
        }

        TreeReplay.Replay(document.Node, filter);
        return new XdmNode(NodeItem.Root(builder.Build()));
    }

    /// <summary>Reads the document at <paramref name="uri"/> through the resolver of <paramref name="options"/> and expands its inclusions.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <param name="options">The options, or null for <see cref="XIncludeOptions.Default"/>, which allows no fetch.</param>
    /// <exception cref="XmlZoatDynamicException">The document cannot be read, or a fatal error occurs.</exception>
    public static XdmNode Load(string uri, XIncludeOptions? options = null)
    {
        if (uri is null)
        {
            throw new ArgumentNullException(nameof(uri));
        }

        IResourceResolver resolver = (options ?? XIncludeOptions.Default).Resolver ?? DenyAllResourceResolver.Instance;
        using Stream? stream = resolver.Open(new ResourceRequest(uri));
        if (stream is null)
        {
            throw new XmlZoatDynamicException(XIncludeErrors.Resource, "The document '" + uri + "' cannot be read.", new SourceLocation(uri, 0, 0));
        }

        return Process(XdmDocument.Load(stream, uri), options);
    }
}
