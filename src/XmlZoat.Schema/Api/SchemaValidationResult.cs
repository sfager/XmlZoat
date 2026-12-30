namespace XmlZoat;

/// <summary>The outcome of validating one document against a <see cref="SchemaSet"/>.</summary>
public sealed class SchemaValidationResult
{
    internal SchemaValidationResult(SchemaValidity validity, string? message, XdmNode? document)
    {
        Validity = validity;
        Message = message;
        Document = document;
    }

    /// <summary>The verdict.</summary>
    public SchemaValidity Validity { get; }

    /// <summary>True when <see cref="Validity"/> is <see cref="SchemaValidity.Valid"/>.</summary>
    public bool IsValid => Validity == SchemaValidity.Valid;

    /// <summary>The reason the document is invalid, or why its validity is unknown; null for a valid document.</summary>
    public string? Message { get; }

    /// <summary>
    /// For a valid document, the document as a tree whose elements and attributes carry the schema types they were given (the type annotations of
    /// XDM 1.0 §3.3.1.1 and §3.3.1.2) and whose <c>xsi:nil</c> elements are nilled; null for any other verdict.
    /// An absent attribute that has a default or fixed value is added, with a generated prefix (<c>ns0</c>, <c>ns1</c>, ...) if its namespace has none in scope. Default values of empty elements are not supplied.
    /// </summary>
    public XdmNode? Document { get; }
}
