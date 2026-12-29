using System;
using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Schema.Components;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat;

/// <summary>A <see cref="SchemaSet"/> as a query sees an imported schema (XQuery 1.0 §4.13): it serves its namespaces and validates nodes for <c>validate</c>.</summary>
internal sealed class ImportedSchema : IImportedSchema
{
    private readonly SchemaSet _set;

    public ImportedSchema(SchemaSet set) => _set = set;

    /// <summary>The set this wraps.</summary>
    public SchemaSet Set => _set;

    /// <inheritdoc />
    public bool Serves(string namespaceUri) => _set.TargetNamespaces.Contains(namespaceUri);

    /// <inheritdoc />
    public SchemaType? FindType(string namespaceUri, string local) =>
        _set.Compiled.FindSimpleType(namespaceUri, local) is { } simple ? _set.Compiled.TypeCodes.For(simple)
        : _set.Compiled.FindComplexType(namespaceUri, local) is { } complex ? _set.Compiled.TypeCodes.For(complex)
        : null;

    /// <inheritdoc />
    public ISchemaNodeTest? CreateElementTest(string namespaceUri, string local) =>
        _set.Compiled.FindElement(namespaceUri, local) is { } declaration ? new SchemaElementTest(_set.Compiled, declaration) : null;

    /// <inheritdoc />
    public ISchemaNodeTest? CreateAttributeTest(string namespaceUri, string local) =>
        _set.Compiled.FindAttribute(namespaceUri, local) is { } declaration ? new SchemaAttributeTest(_set.Compiled, declaration) : null;

    /// <inheritdoc />
    public NodeItem? Validate(NodeItem node)
    {
        NodeItem element = node.NodeKind == NodeKind.Document ? FirstElementChild(node) : node;
        if (_set.Compiled.FindElement(element.NamespaceUri, element.LocalName) is null)
        {
            return null;
        }

        var builder = new TreeBuilder(fragment: false, baseUri: null);
        var sink = new ValidatingSink(_set.Compiled, _set.Xsd, builder);
        if (node.NodeKind == NodeKind.Document)
        {
            TreeReplay.Replay(node, sink);
        }
        else
        {
            sink.StartDocument(null);
            TreeReplay.Replay(node, sink, inheritNamespaces: true);
            sink.EndDocument();
        }

        ValidationResult result = sink.Result ?? throw new InvalidOperationException("The validation did not finish.");
        if (result.Outcome != ValidationOutcome.Valid)
        {
            throw XmlZoat.Core.Errors.ErrorCodes.CreateException(
                XmlZoat.Core.Errors.ErrorCodes.XQDY0027,
                result.Outcome == ValidationOutcome.Invalid
                    ? "The element " + element.LocalName + " is not valid: " + result.Message
                    : "The validity of the element " + element.LocalName + " cannot be decided: " + (result.Message ?? "it uses a construct the validator does not model."));
        }

        NodeItem validated = NodeItem.Root(builder.Build());
        if (node.NodeKind == NodeKind.Document)
        {
            return validated;
        }

        // An element operand gives a new element with no parent: copy it out of the document the validation built.
        var fragment = new TreeBuilder(fragment: true, baseUri: null);
        TreeReplay.Replay(FirstElementChild(validated), fragment);
        return NodeItem.Root(fragment.Build());
    }

    private static NodeItem FirstElementChild(NodeItem document)
    {
        foreach (NodeItem child in NodeAxes.Select(document, Axis.Child))
        {
            if (child.NodeKind == NodeKind.Element)
            {
                return child;
            }
        }

        throw new InvalidOperationException("The document has no element child.");
    }
}

/// <summary>The type annotation of a node of a validated tree, or null when its code is not one the schema's registry can resolve.</summary>
internal static class NodeTypes
{
    public static SchemaType? Of(NodeItem node, CompiledSchema schema)
    {
        int code = node.TypeCode;
        if (code < 0)
        {
            return null;
        }

        if (code < XmlZoat.Core.Types.TypeCodes.BuiltInCount)
        {
            return BuiltInTypes.Get(code);
        }

        return ReferenceEquals(node.Tree.Types, schema.TypeCodes.Registry) ? node.Tree.Types!.Get(code) : null;
    }
}

/// <summary><c>schema-element(E)</c> (XPath 2.0 §2.5.4.3): an element named E or in the substitution group of E, whose type is the declared type of its own declaration or derived from it, and that is nilled only if its declaration is nillable.</summary>
internal sealed class SchemaElementTest : ISchemaNodeTest
{
    private readonly CompiledSchema _schema;
    private readonly ElementDeclaration _head;

    public SchemaElementTest(CompiledSchema schema, ElementDeclaration head)
    {
        _schema = schema;
        _head = head;
    }

    public bool Matches(NodeItem node)
    {
        if (node.NodeKind != NodeKind.Element || !_head.Matches(node.NamespaceUri, node.LocalName))
        {
            return false;
        }

        ElementDeclaration? own = _schema.FindElement(node.NamespaceUri, node.LocalName);
        SchemaType? declared = own is null ? null
            : own.ComplexType is { } complex ? _schema.TypeCodes.For(complex)
            : own.SimpleType is { } simple ? _schema.TypeCodes.For(simple)
            : null;
        SchemaType? actual = NodeTypes.Of(node, _schema);
        if (own is null || declared is null || actual is null || !actual.IsSameOrDerivedFrom(declared))
        {
            return false;
        }

        return own.Nillable || !node.Tree.IsNilled(node.Index);
    }
}

/// <summary><c>schema-attribute(A)</c> (XPath 2.0 §2.5.4.5): an attribute named A whose type is the declared type of A or derived from it.</summary>
internal sealed class SchemaAttributeTest : ISchemaNodeTest
{
    private readonly CompiledSchema _schema;
    private readonly AttributeDeclaration _declaration;

    public SchemaAttributeTest(CompiledSchema schema, AttributeDeclaration declaration)
    {
        _schema = schema;
        _declaration = declaration;
    }

    public bool Matches(NodeItem node)
    {
        if (node.NodeKind != NodeKind.Attribute || node.NamespaceUri != _declaration.TargetNamespace || node.LocalName != _declaration.Name)
        {
            return false;
        }

        SchemaType? actual = NodeTypes.Of(node, _schema);
        return actual is not null && actual.IsSameOrDerivedFrom(_schema.TypeCodes.For(_declaration.Type));
    }
}

/// <summary>Gives a query the schemas of a list of <see cref="SchemaSet"/>s for <c>import schema</c>; a location hint is not read, so only the sets the host supplied can be imported.</summary>
internal sealed class SchemaSetProvider : ISchemaProvider
{
    private readonly IReadOnlyList<ImportedSchema> _schemas;

    public SchemaSetProvider(IEnumerable<SchemaSet> sets) => _schemas = sets.Select(s => new ImportedSchema(s)).ToArray();

    /// <inheritdoc />
    public IReadOnlyList<IImportedSchema> Import(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
        _schemas.Where(s => s.Serves(namespaceUri)).ToArray();

    /// <summary>The sets that were compiled from the schema document at <paramref name="fullPath"/>.</summary>
    public IReadOnlyList<IImportedSchema> ImportFromLocation(string fullPath)
    {
        string path = System.IO.Path.GetFullPath(fullPath);
        StringComparison comparison = System.IO.Path.DirectorySeparatorChar == (char)47 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return _schemas.Where(s => s.Set.Locations.Any(l => string.Equals(l, path, comparison))).ToArray();
    }
}
