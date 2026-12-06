using System;

namespace XmlZoat;

/// <summary>A position in a stylesheet, query, schema or source document.</summary>
public sealed class SourceLocation
{
    /// <summary>Creates a location.</summary>
    /// <param name="moduleUri">The URI of the module or document, if known.</param>
    /// <param name="lineNumber">The 1-based line number, or 0 if unknown.</param>
    /// <param name="columnNumber">The 1-based column number, or 0 if unknown.</param>
    public SourceLocation(string? moduleUri, int lineNumber, int columnNumber)
    {
        ModuleUri = moduleUri;
        LineNumber = lineNumber;
        ColumnNumber = columnNumber;
    }

    /// <summary>The URI of the module or document, if known.</summary>
    public string? ModuleUri { get; }

    /// <summary>The 1-based line number, or 0 if unknown.</summary>
    public int LineNumber { get; }

    /// <summary>The 1-based column number, or 0 if unknown.</summary>
    public int ColumnNumber { get; }

    /// <inheritdoc />
    public override string ToString() => (ModuleUri ?? "(unknown)") + "(" + LineNumber + "," + ColumnNumber + ")";
}

/// <summary>
/// Base class of every error XmlZoat raises. <see cref="ErrorCode"/> is the error QName defined by
/// the specification (for example <c>err:XPTY0004</c>).
/// </summary>
public abstract class XmlZoatException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    protected XmlZoatException(XdmQName errorCode, string message, SourceLocation? location, Exception? innerException)
        : base(message, innerException)
    {
        ErrorCode = errorCode ?? throw new ArgumentNullException(nameof(errorCode));
        Location = location;
    }

    /// <summary>The error QName defined by the specification.</summary>
    public XdmQName ErrorCode { get; }

    /// <summary>Where the error occurred, if known.</summary>
    public SourceLocation? Location { get; }
}

/// <summary>A static error: the stylesheet, query or expression is not valid.</summary>
public class XmlZoatStaticException : XmlZoatException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public XmlZoatStaticException(XdmQName errorCode, string message, SourceLocation? location = null, Exception? innerException = null)
        : base(errorCode, message, location, innerException)
    {
    }
}

/// <summary>A dynamic error raised during evaluation.</summary>
public class XmlZoatDynamicException : XmlZoatException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public XmlZoatDynamicException(XdmQName errorCode, string message, SourceLocation? location = null, Exception? innerException = null)
        : base(errorCode, message, location, innerException)
    {
    }
}

/// <summary>A type error, raised statically or dynamically.</summary>
public class XmlZoatTypeException : XmlZoatException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public XmlZoatTypeException(XdmQName errorCode, string message, SourceLocation? location = null, Exception? innerException = null)
        : base(errorCode, message, location, innerException)
    {
    }
}

/// <summary>A serialization error (<c>SE*</c> codes).</summary>
public class XmlZoatSerializationException : XmlZoatException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public XmlZoatSerializationException(XdmQName errorCode, string message, SourceLocation? location = null, Exception? innerException = null)
        : base(errorCode, message, location, innerException)
    {
    }
}

/// <summary>A schema validation failure; the message carries the XSD constraint code.</summary>
public class XmlZoatSchemaValidationException : XmlZoatException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The error QName.</param>
    /// <param name="message">A description of the error.</param>
    /// <param name="location">Where the error occurred, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public XmlZoatSchemaValidationException(XdmQName errorCode, string message, SourceLocation? location = null, Exception? innerException = null)
        : base(errorCode, message, location, innerException)
    {
    }
}
