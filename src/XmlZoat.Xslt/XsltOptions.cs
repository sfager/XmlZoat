using System.Collections.Generic;
namespace XmlZoat.Xslt;

/// <summary>Settings for compiling and running a stylesheet.</summary>
public sealed class XsltOptions
{
    /// <summary>The base URI of a stylesheet given as text, against which <c>xsl:include</c> and <c>xsl:import</c> resolve.</summary>
    public string? BaseUri { get; set; }

    /// <summary>
    /// Loads the modules a stylesheet includes or imports, the documents it reads and the schema documents <c>xsl:import-schema</c> names, with those they
    /// include and import. It is asked for an absolute URI of whatever scheme the location has. Nothing is read from the file system or the network unless
    /// a resolver is given (design.md Section 6).
    /// </summary>
    public IResourceResolver? Resolver { get; set; }

    /// <summary>
    /// If set, a document read by <c>document()</c> or <c>fn:doc</c> has its XInclude 1.0 inclusions expanded first, with these options (the <see cref="Resolver"/> is used when the options name none).
    /// If null, <c>xi:include</c> elements are ordinary elements.
    /// </summary>
    public XIncludeOptions? XInclude { get; set; }

    /// <summary>The collections <c>fn:collection</c> can reach.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }

    /// <summary>Which XSLT language the stylesheet runs as; <see cref="XsltVersionMode.Auto"/> by default.</summary>
    public XsltVersionMode VersionMode { get; set; }

    /// <summary>
    /// In XSLT 1.0 mode, raise the errors that XSLT 1.0 lets a processor recover from (for example an attribute added after element content) instead of applying the recovery action. XSLT 2.0 mode ignores it. Off by default.
    /// </summary>
    public bool RaiseRecoverableErrors { get; set; }

    /// <summary>
    /// Extension objects by namespace URI (XSLT 1.0 §14, XSLT 2.0 §18.1). A function call <c>p:name(args)</c> in a namespace served here calls the public method <c>name</c> of the object whose parameter count and types fit the arguments:
    /// string, number and boolean parameters convert as XPath 1.0 does, <see cref="XdmNode"/> and <see cref="XdmValue"/> take nodes and values, and the result maps back the same way. The objects must be safe to call from every thread that runs a transformer of the executable.
    /// In XSLT 1.0 mode a call in any other namespace is also looked up here at run time, and <see cref="XsltTransformer.WithExtensionObject"/> adds objects for one run. <c>msxsl:script</c> is not supported.
    /// </summary>
    public IDictionary<string, object>? ExtensionObjects { get; set; }

    /// <summary>
    /// Schemas the stylesheet can import with <c>xsl:import-schema</c>. A declaration is served by the sets whose target namespaces include its <c>namespace</c>;
    /// one with no <c>namespace</c> asks for the no-namespace schema. A declaration no set serves reads its <c>xs:schema</c> child or loads its <c>schema-location</c> through the <see cref="Resolver"/>.
    /// </summary>
    public IList<SchemaSet> Schemas { get; } = new List<SchemaSet>();
}
