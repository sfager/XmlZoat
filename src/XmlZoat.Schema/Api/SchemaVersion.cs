namespace XmlZoat;

/// <summary>The version of XML Schema whose rules a <see cref="SchemaSet"/> applies.</summary>
public enum SchemaVersion
{
    /// <summary>XML Schema 1.0.</summary>
    Xsd10 = 0,

    /// <summary>XML Schema 1.1.</summary>
    Xsd11 = 1,
}

/// <summary>The verdict of validating a document.</summary>
public enum SchemaValidity
{
    /// <summary>The document is valid.</summary>
    Valid = 0,

    /// <summary>The document is not valid; <see cref="SchemaValidationResult.Message"/> says why.</summary>
    Invalid = 1,

    /// <summary>No violation was found, but the document uses a construct the validator does not model, so validity is not decided.</summary>
    Unknown = 2,
}
