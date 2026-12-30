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

    /// <summary>A character reference in a string literal names a character that is not a legal XML character (XQuery 1.0 §3.1.1).</summary>
    public static readonly XdmQName XQST0090 = Err("XQST0090");

    /// <summary>The version in the version declaration is not supported (XQuery 1.0 §4.1).</summary>
    public static readonly XdmQName XQST0031 = Err("XQST0031");

    /// <summary>More than one base URI declaration in a prolog (XQuery 1.0 §4.5).</summary>
    public static readonly XdmQName XQST0032 = Err("XQST0032");

    /// <summary>A prefix is bound twice in one prolog (XQuery 1.0 §4.12).</summary>
    public static readonly XdmQName XQST0033 = Err("XQST0033");

    /// <summary>A function name and arity is declared twice (XQuery 1.0 §4.15).</summary>
    public static readonly XdmQName XQST0034 = Err("XQST0034");

    /// <summary>An imported declaration names a schema component the importing module does not have (XQuery 1.0 §4.11).</summary>
    public static readonly XdmQName XQST0036 = Err("XQST0036");

    /// <summary>A default collation is declared twice, or names a collation that is not supported (XQuery 1.0 §4.4).</summary>
    public static readonly XdmQName XQST0038 = Err("XQST0038");

    /// <summary>A function declaration has two parameters with the same name (XQuery 1.0 §4.15).</summary>
    public static readonly XdmQName XQST0039 = Err("XQST0039");
    /// <summary>An order by clause names an unsupported collation (XQuery 1.0 §3.8.3).</summary>
    public static readonly XdmQName XQST0076 = Err("XQST0076");
    /// <summary>A for clause binds the same variable name as its positional variable (XQuery 1.0 §3.8.1).</summary>
    public static readonly XdmQName XQST0089 = Err("XQST0089");

    /// <summary>A function is declared in a reserved namespace (XQuery 1.0 §4.15).</summary>
    public static readonly XdmQName XQST0045 = Err("XQST0045");

    /// <summary>A variable is declared twice in a prolog (XQuery 1.0 §4.14).</summary>
    public static readonly XdmQName XQST0049 = Err("XQST0049");

    /// <summary>More than one copy-namespaces declaration in a prolog (XQuery 1.0 §4.9).</summary>
    public static readonly XdmQName XQST0055 = Err("XQST0055");

    /// <summary>A function is declared without a namespace (XQuery 1.0 §4.15).</summary>
    public static readonly XdmQName XQST0060 = Err("XQST0060");

    /// <summary>More than one ordering mode declaration in a prolog (XQuery 1.0 §4.7).</summary>
    public static readonly XdmQName XQST0065 = Err("XQST0065");

    /// <summary>More than one default element or function namespace declaration in a prolog (XQuery 1.0 §4.13).</summary>
    public static readonly XdmQName XQST0066 = Err("XQST0066");

    /// <summary>More than one construction declaration in a prolog (XQuery 1.0 §4.6).</summary>
    public static readonly XdmQName XQST0067 = Err("XQST0067");

    /// <summary>More than one boundary-space declaration in a prolog (XQuery 1.0 §4.3).</summary>
    public static readonly XdmQName XQST0068 = Err("XQST0068");

    /// <summary>More than one empty order declaration in a prolog (XQuery 1.0 §4.8).</summary>
    public static readonly XdmQName XQST0069 = Err("XQST0069");

    /// <summary>The prefix xml or xmlns is redeclared, or xml is bound to another namespace (XQuery 1.0 §4.12).</summary>
    public static readonly XdmQName XQST0070 = Err("XQST0070");

    /// <summary>A prefix is bound to the empty namespace (XQuery 1.0 §4.12).</summary>
    public static readonly XdmQName XQST0085 = Err("XQST0085");

    /// <summary>The encoding in the version declaration is not a valid EncName (XQuery 1.0 §4.1).</summary>
    public static readonly XdmQName XQST0087 = Err("XQST0087");

    /// <summary>Schema import is not supported by this build (XQuery 1.0 §4.10).</summary>
    public static readonly XdmQName XQST0009 = Err("XQST0009");

    /// <summary>Module import is not supported by this build (XQuery 1.0 §4.11).</summary>
    public static readonly XdmQName XQST0016 = Err("XQST0016");

    /// <summary>A schema import binds a prefix to the empty namespace (XQuery 1.0 §4.10).</summary>
    public static readonly XdmQName XQST0057 = Err("XQST0057");

    /// <summary>More than one schema import in a prolog names the same target namespace (XQuery 1.0 §4.10).</summary>
    public static readonly XdmQName XQST0058 = Err("XQST0058");

    /// <summary>More than one module import in a prolog names the same target namespace (XQuery 1.0 §4.11).</summary>
    public static readonly XdmQName XQST0047 = Err("XQST0047");

    /// <summary>A function or variable declared in a library module is not in the module's target namespace (XQuery 1.0 §4.2).</summary>
    public static readonly XdmQName XQST0048 = Err("XQST0048");

    /// <summary>No module can be found for an import, or the module found has another target namespace (XQuery 1.0 §4.11).</summary>
    public static readonly XdmQName XQST0059 = Err("XQST0059");

    /// <summary>A module import or module declaration has an empty target namespace (XQuery 1.0 §4.2, §4.11).</summary>
    public static readonly XdmQName XQST0088 = Err("XQST0088");

    /// <summary>A variable declaration depends on a module that imports the module it is in (XQuery 1.0 §4.11).</summary>
    public static readonly XdmQName XQST0093 = Err("XQST0093");

    /// <summary>A variable depends on itself, directly or through the functions it calls (XQuery 1.0 §4.14).</summary>
    public static readonly XdmQName XQST0054 = Err("XQST0054");

    /// <summary>Duplicate attribute name in an element constructor (XQuery 1.0 §3.7.1.1).</summary>
    public static readonly XdmQName XQDY0025 = Err("XQDY0025");

    /// <summary>An attribute node follows other content in a constructed element or document (XQuery 1.0 §3.7.1.3).</summary>
    public static readonly XdmQName XQTY0024 = Err("XQTY0024");

    /// <summary>A namespace-sensitive node is copied under construction preserve without its namespace bindings (XQuery 1.0 §3.7.1.3).</summary>
    public static readonly XdmQName XQTY0086 = Err("XQTY0086");

    /// <summary>A constructed element is named with the prefix or namespace xmlns, or with an xml prefix that is not bound to the XML namespace (XQuery 1.0 §3.7.3.1).</summary>
    public static readonly XdmQName XQDY0096 = Err("XQDY0096");

    /// <summary>The value of a constructed xml:space attribute is not default or preserve (XQuery 1.0 §3.7.3.2).</summary>
    public static readonly XdmQName XQDY0092 = Err("XQDY0092");

    /// <summary>The content of a computed processing instruction contains the string ?> (XQuery 1.0 §3.7.3.5).</summary>
    public static readonly XdmQName XQDY0026 = Err("XQDY0026");

    /// <summary>The target of a computed processing instruction is not a valid NCName (XQuery 1.0 §3.7.3.5).</summary>
    public static readonly XdmQName XQDY0041 = Err("XQDY0041");

    /// <summary>A computed attribute is named xmlns or is in the xmlns namespace (XQuery 1.0 §3.7.3.2).</summary>
    public static readonly XdmQName XQDY0044 = Err("XQDY0044");

    /// <summary>The target of a computed processing instruction is xml in any case (XQuery 1.0 §3.7.3.5).</summary>
    public static readonly XdmQName XQDY0064 = Err("XQDY0064");

    /// <summary>The content of a computed comment contains two adjacent hyphens or ends with one (XQuery 1.0 §3.7.3.6).</summary>
    public static readonly XdmQName XQDY0072 = Err("XQDY0072");

    /// <summary>A computed name is not a valid QName, or its prefix is not bound (XQuery 1.0 §3.7.3.1).</summary>
    public static readonly XdmQName XQDY0074 = Err("XQDY0074");

    /// <summary>A direct element constructor has two attributes with the same name (XQuery 1.0 §3.7.1.1).</summary>
    public static readonly XdmQName XQST0040 = Err("XQST0040");

    /// <summary>A namespace declaration attribute has a value that is not a plain string (XQuery 1.0 §3.7.1.2).</summary>
    public static readonly XdmQName XQST0022 = Err("XQST0022");

    /// <summary>A direct element constructor declares the same namespace prefix twice (XQuery 1.0 §3.7.1.2).</summary>
    public static readonly XdmQName XQST0071 = Err("XQST0071");

    /// <summary>The operand of <c>validate</c> is not exactly one element or document node (XQuery 1.0 §3.14).</summary>
    public static readonly XdmQName XQTY0030 = Err("XQTY0030");

    /// <summary>Strict validation found no top-level element declaration, or the node is not valid (XQuery 1.0 §3.14).</summary>
    public static readonly XdmQName XQDY0084 = Err("XQDY0084");

    /// <summary>The operand of <c>validate</c> is a document node that does not have exactly one element child and no text children (XQuery 1.0 §3.13).</summary>
    public static readonly XdmQName XQDY0061 = Err("XQDY0061");

    /// <summary>The validated node is not valid against its schema (XQuery 1.0 §3.14).</summary>
    public static readonly XdmQName XQDY0027 = Err("XQDY0027");

    /// <summary>An extension expression has no recognized pragma and no enclosed expression (XQuery 1.0 §3.13).</summary>
    public static readonly XdmQName XQST0079 = Err("XQST0079");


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
