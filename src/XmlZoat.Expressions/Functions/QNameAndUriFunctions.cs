using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static readonly SequenceType ElementOne = new(new NodeItemType(NodeKind.Element, -1, null, null, nillable: false, documentElementTest: null), false, false);
    private static readonly SequenceType NCNameOpt = Sig.Of(BuiltInTypes.NCName, true, false);
    private static readonly SequenceType NCNameStar = Sig.Of(BuiltInTypes.NCName, true, true);

    private static void RegisterQNameAndUriFunctions(Registrar r)
    {
        // F&O 1.0 §11.1: fn:resolve-QName and fn:QName.
        r.Add("resolve-QName", Sig.QNameOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is Item q ? ResolveQName(q.GetStringValue(), (NodeItem)a[1].EvaluateItem(c)!) : null }, Dependencies.None, Sig.StringOpt, ElementOne);
        r.Add("QName", Sig.Of(BuiltInTypes.QName, false, false), new FunctionBody { Scalar = (c, a) => MakeQName(Str(a[0], c), Str(a[1], c)) }, Dependencies.None, Sig.StringOpt, Sig.String);

        // F&O 1.0 §11.2: component accessors.
        r.Add("prefix-from-QName", NCNameOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is QNameValue q && q.Prefix.Length > 0 ? new StringValue(q.Prefix, BuiltInTypes.NCName) : null }, Dependencies.None, Sig.QNameOpt);
        r.Add("local-name-from-QName", NCNameOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is QNameValue q ? new StringValue(q.LocalName, BuiltInTypes.NCName) : null }, Dependencies.None, Sig.QNameOpt);
        r.Add("namespace-uri-from-QName", Sig.Of(BuiltInTypes.AnyURI, true, false), new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is QNameValue q ? new StringValue(q.NamespaceUri, BuiltInTypes.AnyURI) : null }, Dependencies.None, Sig.QNameOpt);

        // F&O 1.0 §11.2.5–§11.2.6: namespace-uri-for-prefix and in-scope-prefixes.
        r.Add("namespace-uri-for-prefix", Sig.Of(BuiltInTypes.AnyURI, true, false), new FunctionBody { Scalar = (c, a) => NamespaceForPrefix(Str(a[0], c), (NodeItem)a[1].EvaluateItem(c)!) }, Dependencies.None, Sig.StringOpt, ElementOne);
        r.Add("in-scope-prefixes", NCNameStar, new FunctionBody { Sequence = (c, a) => InScopePrefixes((NodeItem)a[0].EvaluateItem(c)!) }, Dependencies.None, ElementOne);

        // F&O 1.0 §8.1: fn:resolve-uri.
        r.Add("resolve-uri", Sig.AnyUriOpt, new FunctionBody { Scalar = (c, a) => ResolveUri(a[0].EvaluateItem(c), c.StaticBaseUri, null) }, Dependencies.NonDeterministic, Sig.StringOpt);
        r.Add("resolve-uri", Sig.AnyUriOpt, new FunctionBody { Scalar = (c, a) => ResolveUri(a[0].EvaluateItem(c), null, Str(a[1], c)) }, Dependencies.None, Sig.StringOpt, Sig.String);

        // F&O 1.0 §7.4.10–§7.4.12: percent-encoding.
        r.Add("encode-for-uri", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(UriResolver.EncodeForUri(Str(a[0], c))) }, Dependencies.None, Sig.StringOpt);
        r.Add("iri-to-uri", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(UriResolver.IriToUri(Str(a[0], c))) }, Dependencies.None, Sig.StringOpt);
        r.Add("escape-html-uri", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(UriResolver.EscapeHtmlUri(Str(a[0], c))) }, Dependencies.None, Sig.StringOpt);

        // F&O 1.0 §2.5 (base-uri), §2.6 (document-uri), §15.5.5 (static-base-uri).
        r.AddWithContextItem("base-uri", Sig.AnyUriOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is NodeItem n && NodeBaseUri(n) is string u ? new StringValue(u, BuiltInTypes.AnyURI) : null }, Sig.NodeOpt);
        r.Add("document-uri", Sig.AnyUriOpt, new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is NodeItem { NodeKind: NodeKind.Document } n && n.Tree.DocumentUri is string u && !n.Tree.IsConstructed ? new StringValue(u, BuiltInTypes.AnyURI) : null }, Dependencies.None, Sig.NodeOpt);
        r.Add("static-base-uri", Sig.AnyUriOpt, new FunctionBody { Scalar = (c, _) => c.StaticBaseUri is string u ? new StringValue(u, BuiltInTypes.AnyURI) : null }, Dependencies.NonDeterministic);
    }

    private static QNameValue MakeQName(string uri, string lexical)
    {
        lexical = lexical.Trim();
        if (!XmlChars.IsQName(lexical, out int colon))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOCA0002, "'" + lexical + "' is not a valid lexical QName.");
        }

        string prefix = colon < 0 ? string.Empty : lexical.Substring(0, colon);
        string local = colon < 0 ? lexical : lexical.Substring(colon + 1);
        if (prefix.Length > 0 && uri.Length == 0)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOCA0002, "The QName '" + lexical + "' has a prefix but the namespace URI is empty.");
        }

        return new QNameValue(prefix, NamePool.Shared.Allocate(uri, local), BuiltInTypes.QName);
    }

    private static QNameValue ResolveQName(string lexical, NodeItem element)
    {
        lexical = lexical.Trim();
        if (!XmlChars.IsQName(lexical, out int colon))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOCA0002, "'" + lexical + "' is not a valid lexical QName.");
        }

        string prefix = colon < 0 ? string.Empty : lexical.Substring(0, colon);
        string local = colon < 0 ? lexical : lexical.Substring(colon + 1);
        string? uri = null;
        foreach (KeyValuePair<string, string> kv in InScope(element))
        {
            if (kv.Key == prefix)
            {
                uri = kv.Value;
                break;
            }
        }

        if (uri is null)
        {
            if (prefix.Length > 0)
            {
                throw ErrorCodes.CreateException(ErrorCodes.FONS0004, "The prefix '" + prefix + "' is not bound in the element's in-scope namespaces.");
            }

            uri = string.Empty;
        }

        return new QNameValue(prefix, NamePool.Shared.Allocate(uri, local), BuiltInTypes.QName);
    }

    private static List<KeyValuePair<string, string>> InScope(NodeItem element)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (NodeItem n in NodeAxes.InScopeNamespaces(element.Tree, element.Index))
        {
            result.Add(new KeyValuePair<string, string>(n.NameCode < 0 ? string.Empty : n.LocalName, n.GetStringValue()));
        }

        return result;
    }

    private static StringValue? NamespaceForPrefix(string prefix, NodeItem element)
    {
        foreach (KeyValuePair<string, string> kv in InScope(element))
        {
            if (kv.Key == prefix)
            {
                return new StringValue(kv.Value, BuiltInTypes.AnyURI);
            }
        }

        return null;
    }

    private static SequenceIterator InScopePrefixes(NodeItem element)
    {
        var items = new List<Item>();
        foreach (KeyValuePair<string, string> kv in InScope(element))
        {
            items.Add(new StringValue(kv.Key, BuiltInTypes.NCName));
        }

        return SequenceIterator.Of(items.ToArray());
    }

    private static StringValue? ResolveUri(Item? relative, string? staticBase, string? explicitBase)
    {
        if (relative is null)
        {
            return null;
        }

        string rel = relative.GetStringValue();
        string? baseUri = explicitBase ?? staticBase;
        if (!UriResolver.IsValidReference(rel))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0002, "'" + rel + "' is not a valid URI reference.");
        }

        // An absolute reference resolves to itself; the base is not consulted (F&O 1.0 §8.1, RFC 3986 §5.2.2).
        if (UriResolver.IsAbsolute(rel))
        {
            return new StringValue(rel, BuiltInTypes.AnyURI);
        }

        if (baseUri is not null && (!UriResolver.IsValidReference(baseUri) || baseUri.IndexOf('#') >= 0))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0002, "The base URI '" + baseUri + "' is not a valid base URI.");
        }

        if (baseUri is null)
        {
            if (UriResolver.IsAbsolute(rel))
            {
                return new StringValue(rel, BuiltInTypes.AnyURI);
            }

            throw ErrorCodes.CreateException(ErrorCodes.FONS0005, "No base URI is available to resolve '" + rel + "'.");
        }

        if (!UriResolver.IsAbsolute(baseUri))
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0002, "The base URI '" + baseUri + "' is not an absolute URI.");
        }

        return new StringValue(UriResolver.Resolve(rel, baseUri), BuiltInTypes.AnyURI);
    }

    /// <summary>The base URI of a node (XDM 1.0 §6.1.5 and xml:base): the nearest <c>xml:base</c> resolved against the enclosing base, else the document URI.</summary>
    internal static string? NodeBaseUri(NodeItem node)
    {
        if (node.IsNamespace)
        {
            return null;
        }

        var chain = new List<string>();
        NodeItem? current = node;
        string? root = null;
        while (current is not null)
        {
            if (current.NodeKind == NodeKind.Document)
            {
                root = current.Tree.DocumentUri;
                break;
            }

            if (current.NodeKind == NodeKind.Element && !current.IsAttribute)
            {
                string? declared = XmlBase(current);
                if (declared is not null)
                {
                    chain.Add(declared);
                    if (UriResolver.IsAbsolute(declared))
                    {
                        break;
                    }
                }
            }

            current = current.Parent;
            if (current is null)
            {
                root = node.Tree.DocumentUri;
            }
        }

        string? result = root;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            result = result is not null && UriResolver.IsAbsolute(result) ? UriResolver.Resolve(chain[i], result) : chain[i];
        }

        return result;
    }

    private static string? XmlBase(NodeItem element)
    {
        TinyTree tree = element.Tree;
        IndexRange attributes = tree.Attributes(element.Index);
        for (int i = attributes.First; i < attributes.End; i++)
        {
            int code = tree.AttName[i];
            if (NamePool.Shared.GetNamespaceUri(code) == NamespaceUris.Xml && NamePool.Shared.GetLocalName(code) == "base")
            {
                return tree.AttValue[i];
            }
        }

        return null;
    }
}
