namespace XmlZoat.Core.Events;

/// <summary>
/// Implemented by a pipeline stage that also takes the unparsed entities and notations of a document's DTD, which an
/// <see cref="IXdmEventSink"/> has no events for. They are sent after <see cref="IXdmEventSink.StartDocument"/>. A stage that
/// does not implement it drops them.
/// </summary>
internal interface IXdmDtdSink
{
    /// <summary>Declares an unparsed entity (XML 1.0 §4.2.2). A repeated name keeps the first declaration, as XML 1.0 §4.2 says.</summary>
    void UnparsedEntity(Trees.UnparsedEntityInfo entity);

    /// <summary>Declares a notation (XML 1.0 §4.7).</summary>
    void Notation(Trees.NotationInfo notation);
}
