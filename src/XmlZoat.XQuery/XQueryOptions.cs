using System;
using System.Collections.Generic;

namespace XmlZoat.XQuery;

/// <summary>The text of a library module and where it was found.</summary>
public sealed class XQueryModuleSource
{
    /// <summary>Creates a module source.</summary>
    /// <param name="text">The query text of the library module.</param>
    /// <param name="baseUri">The absolute URI the module was read from, which is its static base URI, or null.</param>
    public XQueryModuleSource(string text, string? baseUri = null)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        BaseUri = baseUri;
    }

    /// <summary>The query text.</summary>
    public string Text { get; }

    /// <summary>The module's base URI, or null.</summary>
    public string? BaseUri { get; }
}

/// <summary>Finds the library modules for an <c>import module</c> declaration (XQuery 1.0 §4.11).</summary>
public interface IXQueryModuleResolver
{
    /// <summary>Returns the modules that serve <paramref name="namespaceUri"/>, in the order of the location hints; an empty list if there are none.</summary>
    /// <param name="namespaceUri">The target namespace of the import.</param>
    /// <param name="locationHints">The <c>at</c> URIs of the import, as written.</param>
    /// <param name="baseUri">The static base URI of the importing module, or null.</param>
    IReadOnlyList<XQueryModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri);
}

/// <summary>What the host tells the compiler about the static context of a query (XQuery 1.0 §2.1.1).</summary>
public sealed class XQueryOptions
{
    /// <summary>The static base URI, or null for none. A <c>declare base-uri</c> in the prolog replaces it.</summary>
    public string? BaseUri { get; set; }

    /// <summary>
    /// The variables the host will supply with <see cref="XQueryEvaluator.WithVariable"/>. A prolog
    /// <c>declare variable $v external</c> takes its value from the one declared here.
    /// </summary>
    public IList<XdmQName> ExternalVariables { get; } = new List<XdmQName>();

    /// <summary>Namespace bindings in scope before the prolog, from prefix to namespace URI.</summary>
    public IDictionary<string, string> Namespaces { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Finds library modules. If null, each location hint is read through <see cref="Resolver"/>.</summary>
    public IXQueryModuleResolver? ModuleResolver { get; set; }

    /// <summary>
    /// Reads documents for <c>fn:doc</c>, modules without a <see cref="ModuleResolver"/>, and, with <see cref="ReadSchemaLocationHints"/>, the schema
    /// documents a query names and those they include and import. If null, nothing can be read.
    /// </summary>
    public IResourceResolver? Resolver { get; set; }

    /// <summary>
    /// If set, a document read by <c>fn:doc</c> has its XInclude 1.0 inclusions expanded first, with these options (the <see cref="Resolver"/> is used when the options name none).
    /// If null, <c>xi:include</c> elements are ordinary elements.
    /// </summary>
    public XIncludeOptions? XInclude { get; set; }

    /// <summary>
    /// The schemas an <c>import schema</c> declaration can import (XQuery 1.0 §4.10): one that names a namespace the set has components in takes it,
    /// and its location hints are not read. A namespace no set serves is read from the hints if <see cref="ReadSchemaLocationHints"/> is set, and is
    /// XQST0059 otherwise. With no sets and hints not read, a schema import is a static error (XQST0009).
    /// The types and declarations of every set are in scope with or without an import, those of imported sets first: <c>validate</c> assesses against
    /// them, and a type name or <c>schema-element()</c> may name them, with a namespace prefix the query declares.
    /// </summary>
    public IList<SchemaSet> Schemas { get; } = new List<SchemaSet>();

    /// <summary>
    /// Whether an <c>import schema</c> of a namespace that no set in <see cref="Schemas"/> serves compiles the documents its location hints name
    /// (XQuery 1.0 §4.10), along with what they include and import. Off by default. The documents are read only through <see cref="Resolver"/>: with
    /// none, nothing is read. A relative hint is resolved against the static base URI, and a hint that cannot be read or compiled is XQST0059.
    /// Turning this on lets a query choose what the resolver is asked for.
    /// </summary>
    public bool ReadSchemaLocationHints { get; set; }

    /// <summary>Supplies the documents of <c>fn:collection</c>. If null, there are no collections.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }
}
