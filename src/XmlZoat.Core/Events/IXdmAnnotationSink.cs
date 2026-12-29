using XmlZoat.Core.Items;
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

    /// <summary>
    /// Gives the typed value (XDM 1.0 §5.15) of the element just started: the atoms of its simple type or simple content, in order, none for a
    /// nilled element or one with empty content. Called after <see cref="IXdmEventSink.StartElement"/> and before any content. An element
    /// that is given no typed value atomizes as its string value, untyped, unless <see cref="ElementOnlyContent"/> was called.
    /// </summary>
    void TypedValue(AtomicValue[] values);

    /// <summary>Marks the element just started as having element-only content, which has no typed value (XDM 1.0 §5.15; error FOTY0012). Called in the same place as <see cref="TypedValue"/>.</summary>
    void ElementOnlyContent();

    /// <summary>Gives the typed value of the attribute just added with <see cref="IXdmEventSink.Attribute"/>.</summary>
    void AttributeTypedValue(AtomicValue[] values);

    /// <summary>
    /// Gives the is-id and is-idref properties of the attribute just added, which it keeps when the type annotation is not: stripping annotations does not
    /// make an ID attribute an ordinary one (import-schema-005 and strip-type-annotations-021; inferred from the suite).
    /// </summary>
    void AttributeIdProperties(IdProperties properties);

    /// <summary>Gives the is-id and is-idref properties of the element just started, in the same place as <see cref="TypedValue"/>.</summary>
    void ElementIdProperties(IdProperties properties);
}
