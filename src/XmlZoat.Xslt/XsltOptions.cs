namespace XmlZoat.Xslt;

/// <summary>Settings for compiling and running a stylesheet.</summary>
public sealed class XsltOptions
{
    /// <summary>The base URI of a stylesheet given as text, against which <c>xsl:include</c> and <c>xsl:import</c> resolve.</summary>
    public string? BaseUri { get; set; }

    /// <summary>
    /// Loads the modules a stylesheet includes or imports, and the documents it reads. Nothing is read from the file
    /// system or the network unless a resolver is given (design.md Section 6).
    /// </summary>
    public IResourceResolver? Resolver { get; set; }

    /// <summary>The collections <c>fn:collection</c> can reach.</summary>
    public ICollectionResolver? CollectionResolver { get; set; }

    /// <summary>Which XSLT language the stylesheet runs as; <see cref="XsltVersionMode.Auto"/> by default.</summary>
    public XsltVersionMode VersionMode { get; set; }
}
