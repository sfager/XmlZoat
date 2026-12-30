using System;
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
/// A schema a query has imported (XQuery 1.0 §4.10): the components of one compiled schema. The compiler sits below the schema processor,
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

    /// <summary>
    /// Validates an element or document node whose outermost element names its type with <c>xsi:type</c>, though no top-level declaration covers it, and returns the
    /// annotated node; null when the element has no <c>xsi:type</c>. XSLT uses it after <see cref="Validate"/> finds no declaration; XQuery does not (inferred from the suite).
    /// </summary>
    /// <exception cref="XmlZoatDynamicException">The node is not valid (XQDY0027).</exception>
    NodeItem? ValidateByXsiType(NodeItem node);

    /// <summary>
    /// Validates an element or document node against the type named <paramref name="typeNamespace"/>:<paramref name="typeLocal"/> instead of an element declaration
    /// (XSLT 2.0 §19.2, the <c>type</c> attribute) and returns a new node with the annotations the validation gave it, or null when the schema has no such type.
    /// </summary>
    /// <exception cref="XmlZoatDynamicException">The node is not valid (XQDY0027).</exception>
    NodeItem? ValidateAs(NodeItem node, string typeNamespace, string typeLocal);

    /// <summary>
    /// Validates <paramref name="value"/> against the simple type named <paramref name="typeNamespace"/>:<paramref name="typeLocal"/> and returns the annotation an
    /// attribute with that value gets, or null when the schema has no such simple type. <see cref="AttributeAnnotation.Error"/> says why a value is not valid.
    /// </summary>
    AttributeAnnotation? AnnotateAttribute(string typeNamespace, string typeLocal, string value, Func<string, string?> namespaces);

    /// <summary>
    /// Validates <paramref name="value"/> against the type of the top-level attribute declaration named <paramref name="attributeNamespace"/>:<paramref name="attributeLocal"/>
    /// (XSLT 2.0 §19.2, <c>validation="strict"</c> on an attribute), or returns null when the schema has no such declaration.
    /// </summary>
    AttributeAnnotation? AnnotateAttributeByDeclaration(string attributeNamespace, string attributeLocal, string value, Func<string, string?> namespaces);
}

/// <summary>What validating the value of an attribute against a simple type gives it: the type code and the typed value (XDM 1.0 §3.3.2.2), or the reason it is not valid.</summary>
internal sealed class AttributeAnnotation
{
    public AttributeAnnotation(int typeCode, AtomicValue[]? values, TypeRegistry? types, string? error, bool involvesQName = false)
    {
        InvolvesQName = involvesQName;
        TypeCode = typeCode;
        Values = values;
        Types = types;
        Error = error;
    }

    /// <summary>The type code of the attribute.</summary>
    public int TypeCode { get; }

    /// <summary>The typed value, or null when the attribute atomizes as its untyped value.</summary>
    public AtomicValue[]? Values { get; }

    /// <summary>The registry that resolves <see cref="TypeCode"/>.</summary>
    public TypeRegistry? Types { get; }

    /// <summary>Why the value is not valid, or null when it is.</summary>
    public string? Error { get; }

    /// <summary>Whether the type is derived from, or built by list or union from, xs:QName or xs:NOTATION.</summary>
    public bool InvolvesQName { get; }
}

/// <summary>Finds the schemas for an <c>import schema</c> declaration (XQuery 1.0 §4.10).</summary>
internal interface ISchemaProvider
{
    /// <summary>
    /// Returns the schemas that serve <paramref name="namespaceUri"/>; empty if there are none. <paramref name="locationHints"/> are the
    /// <c>at</c> URIs as written, and <paramref name="baseUri"/> the static base URI of the importing module.
    /// </summary>
    IReadOnlyList<IImportedSchema> Import(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri);

    /// <summary>All the schemas the host supplied, which <c>validate</c> assesses against whether or not they are imported.</summary>
    IReadOnlyList<IImportedSchema> Supplied { get; }
}

internal enum SchemaNeedKind
{
    Type,
    Element,
    Attribute,
}

/// <summary>A schema component that a declared signature names.</summary>
internal sealed class SchemaNeed
{
    public SchemaNeed(SchemaNeedKind kind, string namespaceUri, string local)
    {
        Kind = kind;
        NamespaceUri = namespaceUri;
        Local = local;
    }

    public SchemaNeedKind Kind { get; }

    public string NamespaceUri { get; }

    public string Local { get; }
}
