using System;

namespace XmlZoat.Core.Events;

/// <summary>
/// The event interface every pipeline stage implements: parser, XInclude, validator, tree builder and
/// serializer (design.md Section 6). Events arrive in document order. For an element, the calls are
/// <see cref="StartElement"/>, then any <see cref="Namespace"/> and <see cref="Attribute"/> calls, then
/// content, then <see cref="EndElement"/>. A document is bracketed by <see cref="StartDocument"/> and
/// <see cref="EndDocument"/>.
/// </summary>
internal interface IXdmEventSink
{
    /// <summary>Begins a document node.</summary>
    /// <param name="baseUri">The document's base URI, if known.</param>
    void StartDocument(string? baseUri);

    /// <summary>Ends the document.</summary>
    void EndDocument();

    /// <summary>Begins an element.</summary>
    /// <param name="nameCode">The <see cref="Names.NamePool.Shared"/> code of the expanded name.</param>
    /// <param name="prefix">The prefix used in the source, or empty.</param>
    /// <param name="typeCode">The schema type annotation (<see cref="Types.TypeCodes.Untyped"/> when not validated).</param>
    void StartElement(int nameCode, string prefix, int typeCode);

    /// <summary>Declares a namespace binding on the current element. Valid only before content.</summary>
    void Namespace(string prefix, string uri);

    /// <summary>Adds an attribute to the current element. Valid only before content.</summary>
    /// <param name="nameCode">The expanded name code.</param>
    /// <param name="prefix">The prefix used in the source, or empty.</param>
    /// <param name="value">The attribute value.</param>
    /// <param name="typeCode">The type annotation (<see cref="Types.TypeCodes.UntypedAtomic"/> when not validated).</param>
    void Attribute(int nameCode, string prefix, string value, int typeCode);

    /// <summary>Ends the current element.</summary>
    void EndElement();

    /// <summary>Adds character data. Adjacent calls merge into one text node; empty text is dropped.</summary>
    void Text(ReadOnlySpan<char> text);

    /// <summary>Adds a comment.</summary>
    void Comment(string text);

    /// <summary>Adds a processing instruction.</summary>
    void ProcessingInstruction(string target, string data);
}
