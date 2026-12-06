namespace XmlZoat.Core.Types.Casting;

/// <summary>Which version of XML Schema Part 2 governs lexical spaces (design.md Section 12, <c>ProcessorOptions</c>).</summary>
internal enum XsdVersion : byte
{
    /// <summary>XSD 1.1: year 0000 exists and is 1 BCE; <c>+INF</c> is a valid float and double.</summary>
    Xsd11,

    /// <summary>XSD 1.0 Second Edition: no year 0000 (-0001 is 1 BCE); no <c>+INF</c>.</summary>
    Xsd10,
}

/// <summary>Resolves namespace prefixes from the static context.</summary>
internal interface INamespaceResolver
{
    /// <summary>
    /// Returns the namespace URI bound to <paramref name="prefix"/>, or <see langword="null"/> if it is
    /// not declared. For the empty prefix, returns the default element/type namespace (the empty
    /// string when there is none).
    /// </summary>
    string? LookupNamespace(string prefix);
}

/// <summary>The parts of the static and dynamic context that casting depends on.</summary>
internal readonly struct CastContext
{
    public CastContext(XsdVersion xsdVersion, INamespaceResolver? namespaces)
    {
        XsdVersion = xsdVersion;
        Namespaces = namespaces;
    }

    /// <summary>XSD 1.1 rules and no in-scope namespaces.</summary>
    public static CastContext Default => default;

    /// <summary>The XSD version for lexical rules.</summary>
    public XsdVersion XsdVersion { get; }

    /// <summary>In-scope namespaces, for casting strings to <c>xs:QName</c> and <c>xs:NOTATION</c> subtypes.</summary>
    public INamespaceResolver? Namespaces { get; }
}

/// <summary>Why a cast failed: the error code and a message.</summary>
internal readonly struct CastFailure
{
    public CastFailure(XdmQName code, string message)
    {
        Code = code;
        Message = message;
    }

    public XdmQName Code { get; }

    public string Message { get; }

    /// <summary>Creates the matching exception.</summary>
    public XmlZoatException ToException() => Errors.ErrorCodes.CreateException(Code, Message);
}
