namespace XmlZoat.XPath;

/// <summary>The kinds of node in the XPath 1.0 data model (XPath 1.0 §5).</summary>
public enum XPathNodeType
{
    /// <summary>The root node (XPath 1.0 §5.1); the document node.</summary>
    Root,

    /// <summary>An element node (§5.2).</summary>
    Element,

    /// <summary>An attribute node (§5.3).</summary>
    Attribute,

    /// <summary>A namespace node (§5.4).</summary>
    Namespace,

    /// <summary>A text node (§5.7).</summary>
    Text,

    /// <summary>A processing instruction node (§5.5).</summary>
    ProcessingInstruction,

    /// <summary>A comment node (§5.6).</summary>
    Comment,
}

/// <summary>The type an XPath 1.0 expression is known to return (XPath 1.0 §3.1, the four object types).</summary>
public enum XPathResultType
{
    /// <summary>A number (a double).</summary>
    Number,

    /// <summary>A string.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Mirrors System.Xml.XPath.XPathResultType.String.")]
    String,

    /// <summary>A boolean.</summary>
    Boolean,

    /// <summary>A node-set.</summary>
    NodeSet,

    /// <summary>The type is not known until evaluation.</summary>
    Any,
}
