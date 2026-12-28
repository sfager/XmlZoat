using System.Collections.Generic;
using XmlZoat.Core.Items;

namespace XmlZoat.Expressions.Compilation;

/// <summary>
/// A schema a query has imported (XQuery 1.0 §4.13): the components of one compiled schema. The compiler sits below the schema processor,
/// so it knows a schema only through this interface.
/// </summary>
internal interface IImportedSchema
{
    /// <summary>Whether the schema has components in the namespace <paramref name="namespaceUri"/> (the empty string for no namespace).</summary>
    bool Serves(string namespaceUri);

    /// <summary>
    /// Validates an element or document node (XQuery 1.0 §3.13) and returns a new node with the type annotations the validation gave it, or null
    /// when the schema has no top-level declaration for the element, so it cannot assess it.
    /// </summary>
    /// <exception cref="XmlZoatDynamicException">The node is not valid (XQDY0027).</exception>
    NodeItem? Validate(NodeItem node);
}

/// <summary>Finds the schemas for an <c>import schema</c> declaration (XQuery 1.0 §4.13).</summary>
internal interface ISchemaProvider
{
    /// <summary>
    /// Returns the schemas that serve <paramref name="namespaceUri"/>; empty if there are none. <paramref name="locationHints"/> are the
    /// <c>at</c> URIs as written, and <paramref name="baseUri"/> the static base URI of the importing module.
    /// </summary>
    IReadOnlyList<IImportedSchema> Import(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri);
}
