using System;
using System.IO;
using XmlZoat.Core.Items;
using XmlZoat.Xml.XInclude;
using XmlZoat.Expressions.Functions;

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

        return new XdmNode(NodeItem.Root(XIncludeRunner.Process(document.Node.Tree, options ?? XIncludeOptions.Default, XPointerXPathEvaluator.Instance)));
    }

    /// <summary>Parses <paramref name="xml"/> and expands its inclusions.</summary>
    /// <param name="xml">The XML text.</param>
    /// <param name="baseUri">The base URI of the document, against which relative <c>href</c> attributes resolve, or null.</param>
    /// <param name="options">The options, or null for <see cref="XIncludeOptions.Default"/>, which allows no fetch.</param>
    /// <exception cref="XmlZoatDynamicException">The text is not well-formed, or a fatal error occurs.</exception>
    public static XdmNode Parse(string xml, string? baseUri = null, XIncludeOptions? options = null) => Process(XdmDocument.Parse(xml, baseUri), options);

    /// <summary>Reads a document from <paramref name="stream"/>, which is read to the end but not closed, and expands its inclusions.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="baseUri">The base URI of the document, or null.</param>
    /// <param name="options">The options, or null for <see cref="XIncludeOptions.Default"/>, which allows no fetch.</param>
    /// <exception cref="XmlZoatDynamicException">The document is not well-formed, or a fatal error occurs.</exception>
    public static XdmNode Load(Stream stream, string? baseUri, XIncludeOptions? options) => Process(XdmDocument.Load(stream, baseUri), options);

    /// <summary>Reads the document at <paramref name="uri"/> and expands its inclusions. With the default options nothing can be fetched, so this fails; use <see cref="Load(string, XIncludeOptions)"/>.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <exception cref="XmlZoatDynamicException">The document cannot be read, or a fatal error occurs.</exception>
    public static XdmNode Load(string uri) => Load(uri, null);

    /// <summary>Reads the document at <paramref name="uri"/> through the resolver of <paramref name="options"/> and expands its inclusions.</summary>
    /// <param name="uri">The absolute URI of the document.</param>
    /// <param name="options">The options, or null for <see cref="XIncludeOptions.Default"/>, which allows no fetch.</param>
    /// <exception cref="XmlZoatDynamicException">The document cannot be read, or a fatal error occurs.</exception>
    public static XdmNode Load(string uri, XIncludeOptions? options)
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
