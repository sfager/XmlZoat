using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;
using XmlZoat.Xml.Parsing;
using XmlZoat.Xml.XInclude;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterDocumentFunctions(Registrar r)
    {
        // fn:doc (F&O 1.0 §15.5.4), fn:doc-available (§15.5.5) and fn:collection (§15.5.6). They read through the
        // dynamic context's IResourceResolver, so they are non-deterministic and never run at compile time.
        r.Add("doc", Sig.NodeOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is Item u ? LoadDocument(c, u.GetStringValue(), failIfMissing: true) : null }, Dependencies.NonDeterministic, Sig.StringOpt);
        r.Add("doc-available", Sig.Boolean, new FunctionBody { Boolean = (c, a) => a[0].EvaluateItem(c) is Item u && DocumentAvailable(c, u.GetStringValue()) }, Dependencies.NonDeterministic, Sig.StringOpt);
        r.Add("collection", Sig.NodeStar, new FunctionBody { Sequence = (c, _) => Collection(c, null) }, Dependencies.NonDeterministic);
        r.Add("collection", Sig.NodeStar, new FunctionBody { Sequence = (c, a) => Collection(c, a[0].EvaluateItem(c)?.GetStringValue()) }, Dependencies.NonDeterministic, Sig.StringOpt);
    }

    /// <summary>Resolves a possibly relative URI against the static base URI and drops its fragment, or raises FODC0005.</summary>
    internal static string AbsoluteDocumentUri(DynamicContext c, string uri, XdmQName error)
    {
        int hash = uri.IndexOf('#');
        if (hash >= 0)
        {
            uri = uri.Substring(0, hash);
        }

        string absolute;
        if (UriResolver.IsAbsolute(uri))
        {
            absolute = uri;
        }
        else if (IsInvalidReference(uri))
        {
            throw ErrorCodes.CreateException(error, "'" + uri + "' is not a valid URI.");
        }
        else if (c.StaticBaseUri is string baseUri && UriResolver.IsAbsolute(baseUri))
        {
            absolute = UriResolver.Resolve(uri, baseUri);
        }
        else
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODC0002, "The relative URI '" + uri + "' cannot be resolved because the static base URI is not defined.");
        }

        if (!Uri.TryCreate(absolute, UriKind.Absolute, out _))
        {
            throw ErrorCodes.CreateException(error, "'" + uri + "' is not a valid URI.");
        }

        return absolute;
    }

    /// <summary>True for a reference with an empty scheme or a colon in its first path segment, which RFC 3986 forbids.</summary>
    private static bool IsInvalidReference(string uri)
    {
        int colon = uri.IndexOf(':');
        if (colon < 0)
        {
            return false;
        }

        int slash = uri.IndexOf('/');
        return slash < 0 || colon < slash;
    }

    internal static NodeItem? LoadDocument(DynamicContext c, string uri, bool failIfMissing)
    {
        string absolute = AbsoluteDocumentUri(c, uri, ErrorCodes.FODC0005);
        if (c.DocumentPool.TryGetValue(absolute, out NodeItem? cached))
        {
            return cached;
        }

        Stream? stream = c.ResourceResolver.Open(new ResourceRequest(absolute, "application/xml,text/xml"));
        if (stream is null)
        {
            return failIfMissing ? throw ErrorCodes.CreateException(ErrorCodes.FODC0002, "The document '" + absolute + "' could not be retrieved.") : null;
        }

        try
        {
            using (stream)
            {
                TinyTree tree = XmlReaderParser.Load(stream, absolute);
                if (c.XInclude is { } xinclude)
                {
                    // XInclude runs before the document is visible, with the same resolver unless the options name another (design.md Section 6).
                    var effective = new XIncludeOptions
                    {
                        Resolver = xinclude.Resolver ?? c.ResourceResolver,
                        MaxInclusionDepth = xinclude.MaxInclusionDepth,
                        FixupBaseUri = xinclude.FixupBaseUri,
                        FixupLanguage = xinclude.FixupLanguage,
                    };
                    tree = XIncludeRunner.Process(tree, effective, XPointerXPathEvaluator.Instance);
                }

                NodeItem document = NodeItem.Root(tree);
                c.DocumentPool[absolute] = document;
                return document;
            }
        }
        catch (XmlException ex)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODC0002, "The document '" + absolute + "' is not well-formed XML: " + ex.Message);
        }
    }

    private static bool DocumentAvailable(DynamicContext c, string uri)
    {
        try
        {
            return LoadDocument(c, uri, failIfMissing: false) is not null;
        }
        catch (XmlZoatException)
        {
            return false;
        }
    }

    private static SequenceIterator Collection(DynamicContext c, string? uri)
    {
        string? collectionUri = null;
        if (!string.IsNullOrEmpty(uri))
        {
            collectionUri = AbsoluteDocumentUri(c, uri!, ErrorCodes.FODC0004);
        }

        IReadOnlyList<string>? documents = c.CollectionResolver?.ResolveCollection(collectionUri);
        if (documents is null)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FODC0002, collectionUri is null ? "There is no default collection." : "The collection '" + collectionUri + "' does not exist.");
        }

        var nodes = new List<NodeItem>(documents.Count);
        foreach (string document in documents)
        {
            NodeItem? node = LoadDocument(c, document, failIfMissing: true);
            if (node is not null && !nodes.Contains(node))
            {
                nodes.Add(node);
            }
        }

        var result = new Item[nodes.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = nodes[i];
        }

        return SequenceIterator.Of(result);
    }
}
