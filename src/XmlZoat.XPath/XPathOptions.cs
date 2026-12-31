using System;
using System.Collections.Generic;

namespace XmlZoat.XPath;

/// <summary>What the host tells the compiler about the static context of an XPath 2.0 expression (XPath 2.0 §2.1.1).</summary>
public sealed class XPathOptions
{
    /// <summary>The static base URI, or null for none.</summary>
    public string? BaseUri { get; set; }

    /// <summary>
    /// Namespace bindings, from prefix to namespace URI. The prefixes <c>xml</c>, <c>xs</c>, <c>xsi</c>, <c>fn</c>, <c>local</c> and <c>err</c> are bound
    /// already. The default namespace is set with <see cref="DefaultElementNamespace"/>, not with an empty prefix here.
    /// </summary>
    public IDictionary<string, string> Namespaces { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The namespace of unprefixed element and type names (XPath 2.0 §2.1.1, "default element/type namespace"). Empty for no namespace.</summary>
    public string DefaultElementNamespace { get; set; } = string.Empty;

    /// <summary>
    /// The variables the expression may refer to. The host must give each of them a value with <see cref="XPathEvaluator.WithVariable"/> before it
    /// evaluates.
    /// </summary>
    public IList<XdmQName> Variables { get; } = new List<XdmQName>();

    /// <summary>
    /// The schemas whose types, element declarations and attribute declarations are in scope (XPath 2.0 §2.1.1, "in-scope schema definitions"), so
    /// <c>cast</c>, <c>instance of</c>, <c>element()</c>, <c>schema-element()</c> and <c>schema-attribute()</c> can name them, with a namespace prefix
    /// bound in <see cref="Namespaces"/>. They do not validate anything: typed input comes from <see cref="SchemaSet.Validate(string)"/>, whose
    /// <see cref="SchemaValidationResult.Document"/> can be the context item. Validate with the same <see cref="SchemaSet"/> instance that is added here.
    /// With another instance, even one compiled from the same documents, <c>instance of</c> a user-defined atomic type on a typed value and
    /// <c>schema-element()</c> answer <see langword="false"/> (a known limitation).
    /// </summary>
    public IList<SchemaSet> Schemas { get; } = new List<SchemaSet>();

    /// <summary>Reads documents for <c>fn:doc</c>. If null, nothing can be read.</summary>
    public IResourceResolver? Resolver { get; set; }

    /// <summary>
    /// If set, a document read by <c>fn:doc</c> has its XInclude 1.0 inclusions expanded first, with these options (the <see cref="Resolver"/> is used when the options name none).
    /// If null, <c>xi:include</c> elements are ordinary elements.
    /// </summary>
    public XIncludeOptions? XInclude { get; set; }

    /// <summary>Supplies the documents of <c>fn:collection</c>. If null, there are no collections.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }
}
