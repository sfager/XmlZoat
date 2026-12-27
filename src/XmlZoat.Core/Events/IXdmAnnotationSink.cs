using XmlZoat.Core.Types;

namespace XmlZoat.Core.Events;

/// <summary>
/// Implemented by a pipeline stage that also takes the schema annotations an <see cref="IXdmEventSink"/> has no events for: the registry
/// that resolves the type codes of the events, and the nilled property of an element (XDM 1.0 §5.9 dm:nilled; the property is false for an
/// element the validator did not assess). A stage that does not implement it drops them, and the codes it was given then only
/// make sense for the built-in types.
/// </summary>
internal interface IXdmAnnotationSink
{
    /// <summary>
    /// Names the registry the type codes of the following events come from. Called once, before the first element.
    /// </summary>
    void UseTypes(TypeRegistry types);

    /// <summary>Marks the element just started as nilled. Called after <see cref="IXdmEventSink.StartElement"/> and before any content.</summary>
    void Nilled();
}
