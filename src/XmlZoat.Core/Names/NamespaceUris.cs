namespace XmlZoat.Core.Names;

/// <summary>Well-known namespace URIs.</summary>
internal static class NamespaceUris
{
    /// <summary>No namespace.</summary>
    public const string None = "";

    /// <summary>The <c>xml</c> prefix namespace (Namespaces in XML 1.0 §3).</summary>
    public const string Xml = "http://www.w3.org/XML/1998/namespace";

    /// <summary>The <c>xmlns</c> namespace (Namespaces in XML 1.0 §3).</summary>
    public const string Xmlns = "http://www.w3.org/2000/xmlns/";

    /// <summary>XML Schema.</summary>
    public const string Xs = "http://www.w3.org/2001/XMLSchema";

    /// <summary>XML Schema instance.</summary>
    public const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>XPath/XQuery functions (F&amp;O 1.0 §1.5).</summary>
    public const string Fn = "http://www.w3.org/2005/xpath-functions";

    /// <summary>XQuery local functions (XQuery 1.0 §4.15).</summary>
    public const string Local = "http://www.w3.org/2005/xquery-local-functions";

    /// <summary>Error codes (F&amp;O 1.0 §1.5).</summary>
    public const string Err = "http://www.w3.org/2005/xqt-errors";

    /// <summary>XSLT.</summary>
    public const string Xsl = "http://www.w3.org/1999/XSL/Transform";
}

/// <summary>
/// URI codes that <see cref="NamePool"/> assigns in a fixed order at construction, so they are
/// compile-time constants in every pool.
/// </summary>
internal static class UriCodes
{
    public const int None = 0;
    public const int Xml = 1;
    public const int Xmlns = 2;
    public const int Xs = 3;
    public const int Xsi = 4;
    public const int Fn = 5;
    public const int Local = 6;
    public const int Err = 7;
    public const int Xsl = 8;

    /// <summary>The URIs in code order.</summary>
    internal static readonly string[] Predefined =
    {
        NamespaceUris.None, NamespaceUris.Xml, NamespaceUris.Xmlns, NamespaceUris.Xs, NamespaceUris.Xsi,
        NamespaceUris.Fn, NamespaceUris.Local, NamespaceUris.Err, NamespaceUris.Xsl,
    };
}
