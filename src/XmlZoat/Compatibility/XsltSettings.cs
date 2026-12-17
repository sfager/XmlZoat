namespace XmlZoat.Compatibility;

/// <summary>The features a stylesheet may use, as <c>System.Xml.Xsl.XsltSettings</c>.</summary>
public sealed class XsltSettings
{
    /// <summary>Creates settings with the document function and scripts disabled.</summary>
    public XsltSettings()
    {
    }

    /// <summary>Creates settings.</summary>
    /// <param name="enableDocumentFunction">Whether the XSLT <c>document()</c> function may read other documents.</param>
    /// <param name="enableScript">Whether <c>msxsl:script</c> blocks may run. XmlZoat does not run scripts: a stylesheet that has one fails to load with <see cref="System.NotSupportedException"/>.</param>
    public XsltSettings(bool enableDocumentFunction, bool enableScript)
    {
        EnableDocumentFunction = enableDocumentFunction;
        EnableScript = enableScript;
    }

    /// <summary>Settings with every feature disabled.</summary>
    public static XsltSettings Default => new(false, false);

    /// <summary>Settings with the document function and scripts enabled.</summary>
    public static XsltSettings TrustedXslt => new(true, true);

    /// <summary>Whether the XSLT <c>document()</c> function may read other documents.</summary>
    public bool EnableDocumentFunction { get; set; }

    /// <summary>Whether <c>msxsl:script</c> blocks may run; see the constructor.</summary>
    public bool EnableScript { get; set; }
}
