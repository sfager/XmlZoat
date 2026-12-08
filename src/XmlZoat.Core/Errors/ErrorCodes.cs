namespace XmlZoat.Core.Errors;

/// <summary>Error QNames from the specifications, in the <c>err</c> namespace.</summary>
internal static class ErrorCodes
{
    /// <summary>Type error (XPath 2.0 §2.3.1).</summary>
    public static readonly XdmQName XPTY0004 = Err("XPTY0004");

    /// <summary>Cast to a type that is not atomic (XPath 2.0 §3.10.2).</summary>
    public static readonly XdmQName XPST0051 = Err("XPST0051");

    /// <summary>Cast to xs:NOTATION or xs:anyAtomicType (XPath 2.0 §3.10.2).</summary>
    public static readonly XdmQName XPST0080 = Err("XPST0080");

    /// <summary>Overflow or underflow in a numeric operation (F&amp;O 1.0 §6.2).</summary>
    public static readonly XdmQName FOAR0002 = Err("FOAR0002");

    /// <summary>Input value too large for decimal (F&amp;O 1.0 §17.1.3.3).</summary>
    public static readonly XdmQName FOCA0001 = Err("FOCA0001");

    /// <summary>Invalid lexical value (F&amp;O 1.0 §17.1.3.3).</summary>
    public static readonly XdmQName FOCA0002 = Err("FOCA0002");

    /// <summary>Input value too large for integer (F&amp;O 1.0 §17.1.3.4).</summary>
    public static readonly XdmQName FOCA0003 = Err("FOCA0003");

    /// <summary>Overflow or underflow in date/time operation (F&amp;O 1.0 §17.1.1).</summary>
    public static readonly XdmQName FODT0001 = Err("FODT0001");

    /// <summary>Overflow or underflow in duration operation (F&amp;O 1.0 §17.1.1).</summary>
    public static readonly XdmQName FODT0002 = Err("FODT0002");

    /// <summary>No namespace found for prefix (F&amp;O 1.0 §5.3).</summary>
    public static readonly XdmQName FONS0004 = Err("FONS0004");

    /// <summary>Invalid value for cast or constructor (F&amp;O 1.0 §17.1.1).</summary>
    public static readonly XdmQName FORG0001 = Err("FORG0001");

    /// <summary>Error retrieving a resource or parsing a document (F&amp;O 1.0 §15.5.4).</summary>
    public static readonly XdmQName FODC0002 = Err("FODC0002");

    /// <summary>Invalid argument type for the effective boolean value (F&amp;O 1.0 §15.1.1).</summary>
    public static readonly XdmQName FORG0006 = Err("FORG0006");

    /// <summary>Context item, position or size is absent (XPath 2.0 §2.1.2, err:XPDY0002).</summary>
    public static readonly XdmQName XPDY0002 = Err("XPDY0002");

    /// <summary>Atomization of a node or item without a typed value (XPath 2.0 §2.5.2, err:FOTY0012).</summary>
    public static readonly XdmQName FOTY0012 = Err("FOTY0012");

    /// <summary>Unidentified error, also the error raised when evaluation nests too deeply (F&amp;O 1.0 §3.1).</summary>
    public static readonly XdmQName FOER0000 = Err("FOER0000");

    /// <summary>Syntax error in an expression (XPath 2.0 §2.3, err:XPST0003).</summary>
    public static readonly XdmQName XPST0003 = Err("XPST0003");

    /// <summary>Duplicate attribute name in an element constructor (XQuery 1.0 §3.7.1.1).</summary>
    public static readonly XdmQName XQDY0025 = Err("XQDY0025");

    /// <summary>A variable or other name that is not in the static context (XPath 2.0 §2.3).</summary>
    public static readonly XdmQName XPST0008 = Err("XPST0008");

    /// <summary>No function with that name and arity in the static context (XPath 2.0 §3.1.5).</summary>
    public static readonly XdmQName XPST0017 = Err("XPST0017");

    /// <summary>A QName prefix that is not bound in the static context (XPath 2.0 §2.3).</summary>
    public static readonly XdmQName XPST0081 = Err("XPST0081");

    /// <summary>The last step of a path yields both nodes and atomic values (XPath 2.0 §3.2).</summary>
    public static readonly XdmQName XPTY0018 = Err("XPTY0018");

    /// <summary>A step of a path other than the last yields an atomic value (XPath 2.0 §3.2).</summary>
    public static readonly XdmQName XPTY0019 = Err("XPTY0019");

    /// <summary><c>treat as</c> failed, or the root of the context node is not a document node (XPath 2.0 §3.2, §3.10.6).</summary>
    public static readonly XdmQName XPDY0050 = Err("XPDY0050");

    /// <summary>The context item of an axis step is not a node (XPath 2.0 §3.2.1.1).</summary>
    public static readonly XdmQName XPTY0020 = Err("XPTY0020");

    /// <summary>Division by zero (F&amp;O 1.0 §6.2.4, §6.2.5, §6.2.6).</summary>
    public static readonly XdmQName FOAR0001 = Err("FOAR0001");

    /// <summary>A duration was multiplied or divided by NaN (F&amp;O 1.0 §10.6.4).</summary>
    public static readonly XdmQName FOCA0005 = Err("FOCA0005");

    /// <summary><c>fn:zero-or-one</c> called with a sequence of more than one item (F&amp;O 1.0 §15.2.1).</summary>
    public static readonly XdmQName FORG0003 = Err("FORG0003");

    /// <summary><c>fn:one-or-more</c> called with an empty sequence (F&amp;O 1.0 §15.2.2).</summary>
    public static readonly XdmQName FORG0004 = Err("FORG0004");

    /// <summary><c>fn:exactly-one</c> called with a sequence that does not have exactly one item (F&amp;O 1.0 §15.2.3).</summary>
    public static readonly XdmQName FORG0005 = Err("FORG0005");

    /// <summary>Invalid argument to <c>fn:codepoints-to-string</c> (F&amp;O 1.0 §7.2.1).</summary>
    public static readonly XdmQName FOCH0001 = Err("FOCH0001");

    /// <summary>Unsupported collation (F&amp;O 1.0 §7.3.1).</summary>
    public static readonly XdmQName FOCH0002 = Err("FOCH0002");

    /// <summary>Unsupported normalization form (F&amp;O 1.0 §7.4.6).</summary>
    public static readonly XdmQName FOCH0003 = Err("FOCH0003");

    /// <summary>Invalid regular expression flags (F&amp;O 1.0 §7.6.1).</summary>
    public static readonly XdmQName FORX0001 = Err("FORX0001");

    /// <summary>Invalid regular expression (F&amp;O 1.0 §7.6.1).</summary>
    public static readonly XdmQName FORX0002 = Err("FORX0002");

    /// <summary>The pattern matches a zero-length string (<c>fn:replace</c>, <c>fn:tokenize</c>; F&amp;O 1.0 §7.6.3, §7.6.4).</summary>
    public static readonly XdmQName FORX0003 = Err("FORX0003");

    /// <summary>Invalid replacement string (F&amp;O 1.0 §7.6.3).</summary>
    public static readonly XdmQName FORX0004 = Err("FORX0004");

    /// <summary>Invalid timezone value (F&amp;O 1.0 §10.7.1).</summary>
    public static readonly XdmQName FODT0003 = Err("FODT0003");

    /// <summary>Both arguments of <c>fn:dateTime</c> have timezones, and they differ (F&amp;O 1.0 §10.5.1).</summary>
    public static readonly XdmQName FORG0008 = Err("FORG0008");

    /// <summary>Invalid URI argument (F&amp;O 1.0 §8.1).</summary>
    public static readonly XdmQName FORG0002 = Err("FORG0002");

    /// <summary>No base URI is available (F&amp;O 1.0 §8.1).</summary>
    public static readonly XdmQName FONS0005 = Err("FONS0005");

    /// <summary>The root of the tree is not a document node (<c>fn:id</c>, <c>fn:idref</c>; F&amp;O 1.0 §15.5.5).</summary>
    public static readonly XdmQName FODC0001 = Err("FODC0001");

    /// <summary>Invalid argument to <c>fn:collection</c>, or no such collection (F&amp;O 1.0 §15.5.6).</summary>
    public static readonly XdmQName FODC0004 = Err("FODC0004");

    /// <summary>Invalid argument to <c>fn:doc</c> or <c>fn:doc-available</c> (F&amp;O 1.0 §15.5.4).</summary>
    public static readonly XdmQName FODC0005 = Err("FODC0005");

    private static XdmQName Err(string local) => new("err", Names.NamespaceUris.Err, local);

    /// <summary>
    /// Creates the exception subclass that matches the error code's category: static, type,
    /// serialization or dynamic.
    /// </summary>
    public static XmlZoatException CreateException(XdmQName code, string message)
    {
        string local = code.LocalName;
        if (local.Length == 8 && code.NamespaceUri == Names.NamespaceUris.Err)
        {
            if (local[2] == 'S' && local[3] == 'T' && local[0] != 'F')
            {
                return new XmlZoatStaticException(code, message);
            }

            if (local[2] == 'T' && local[3] == 'Y')
            {
                return new XmlZoatTypeException(code, message);
            }

            if (local[0] == 'X' && local[1] == 'T' && local[2] == 'S' && local[3] == 'E')
            {
                return new XmlZoatStaticException(code, message);
            }

            if (local[0] == 'X' && local[1] == 'T' && local[2] == 'T' && local[3] == 'E')
            {
                return new XmlZoatTypeException(code, message);
            }

            if (local[0] == 'S' && local[1] == 'E')
            {
                return new XmlZoatSerializationException(code, message);
            }
        }

        return new XmlZoatDynamicException(code, message);
    }
}
