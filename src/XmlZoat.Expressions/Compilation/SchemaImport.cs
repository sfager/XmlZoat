using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;

namespace XmlZoat.Expressions.Compilation;

/// <summary>A test on an element or attribute node that depends on a schema declaration: <c>schema-element(E)</c> or <c>schema-attribute(A)</c> (XPath 2.0 §2.5.4.3, §2.5.4.5).</summary>
internal interface ISchemaNodeTest
{
    /// <summary>Whether <paramref name="node"/> matches the test.</summary>
    bool Matches(NodeItem node);
}

/// <summary>
/// A schema a query has imported (XQuery 1.0 §4.13): the components of one compiled schema. The compiler sits below the schema processor,
/// so it knows a schema only through this interface.
/// </summary>
internal interface IImportedSchema
{
    /// <summary>Whether the schema has components in the namespace <paramref name="namespaceUri"/> (the empty string for no namespace).</summary>
    bool Serves(string namespaceUri);

    /// <summary>The user-defined type named <paramref name="local"/> in <paramref name="namespaceUri"/>, or null when the schema has none.</summary>
    SchemaType? FindType(string namespaceUri, string local);

    /// <summary>The test for <c>schema-element(E)</c> where E is a top-level element declaration of the schema, or null when there is none.</summary>
    ISchemaNodeTest? CreateElementTest(string namespaceUri, string local);

    /// <summary>The test for <c>schema-attribute(A)</c> where A is a top-level attribute declaration of the schema, or null when there is none.</summary>
    ISchemaNodeTest? CreateAttributeTest(string namespaceUri, string local);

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
