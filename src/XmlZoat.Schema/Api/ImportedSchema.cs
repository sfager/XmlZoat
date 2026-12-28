using System;
using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat;

/// <summary>A <see cref="SchemaSet"/> as a query sees an imported schema (XQuery 1.0 §4.13): it serves its namespaces and validates nodes for <c>validate</c>.</summary>
internal sealed class ImportedSchema : IImportedSchema
{
    private readonly SchemaSet _set;

    public ImportedSchema(SchemaSet set) => _set = set;

    /// <inheritdoc />
    public bool Serves(string namespaceUri) => _set.TargetNamespaces.Contains(namespaceUri);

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

/// <summary>Gives a query the schemas of a list of <see cref="SchemaSet"/>s for <c>import schema</c>; a location hint is not read, so only the sets the host supplied can be imported.</summary>
internal sealed class SchemaSetProvider : ISchemaProvider
{
    private readonly IReadOnlyList<ImportedSchema> _schemas;

    public SchemaSetProvider(IEnumerable<SchemaSet> sets) => _schemas = sets.Select(s => new ImportedSchema(s)).ToArray();

    /// <inheritdoc />
    public IReadOnlyList<IImportedSchema> Import(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri) =>
        _schemas.Where(s => s.Serves(namespaceUri)).ToArray();
}
