using System;

namespace XmlZoat.Core.Events;

/// <summary>The is-id and is-idref properties of an element or attribute node (XDM 1.0 §5.2 and §5.9).</summary>
[Flags]
internal enum IdProperties
{
    /// <summary>Neither.</summary>
    None = 0,

    /// <summary>The node is an ID.</summary>
    Id = 1,

    /// <summary>The node is an IDREF or IDREFS.</summary>
    IdRef = 2,
}
