using System;
using System.Collections.Generic;
using XmlZoat.Core.Events;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// An instruction whose nodes are validated (XSLT 2.0 §19.2): <c>validation="strict"</c> or <c>"lax"</c> checks them against the declarations of the
/// imported schemas, and <c>type</c> checks them against one named type. The wrapped instruction builds the nodes without annotations; this
/// validates each one and writes it with the annotations the validation gave it.
/// </summary>
internal sealed class ValidatedConstructExpression : Expression, IConstructionMode
{
    private static readonly ConstructionSettings Preserving = new() { Strip = false, PreserveNamespaces = true, InheritNamespaces = true, XsltAttributes = true };

    private readonly Expression _inner;
    private readonly bool _lax;
    private readonly string? _typeNamespace;
    private readonly string? _typeLocal;
    private readonly IImportedSchema[] _schemas;
    private readonly Func<string, string?> _namespaces;

    /// <param name="inner">The instruction that builds the nodes.</param>
    /// <param name="lax">True for <c>validation="lax"</c>: a node that no declaration covers is kept as it is.</param>
    /// <param name="typeNamespace">The namespace of the <c>type</c> attribute, or null when there is none.</param>
    /// <param name="typeLocal">The local name of the <c>type</c> attribute, or null when there is none.</param>
    /// <param name="schemas">The schemas the stylesheet imports.</param>
    /// <param name="namespaces">The namespace bindings in scope at the instruction, which a QName-valued attribute needs.</param>
    public ValidatedConstructExpression(Expression inner, bool lax, string? typeNamespace, string? typeLocal, IImportedSchema[] schemas, Func<string, string?> namespaces)
    {
        _inner = inner;
        _lax = lax;
        _typeNamespace = typeNamespace;
        _typeLocal = typeLocal;
        _schemas = schemas;
        _namespaces = namespaces;
    }

    /// <summary>
    /// A node that is added to a parent takes the parent's treatment of annotations: under validation="strip" the annotations of the content are
    /// removed too (match-173). Only a node that stands alone keeps what the validation gave it.
    /// </summary>
    public bool StripIn(ConstructionSink sink) => !sink.Standalone && sink.Strip;

    /// <inheritdoc />
    public override Expression[] Children => new[] { _inner };

    /// <inheritdoc />
    public override SequenceType StaticType => _inner.StaticType;

    /// <inheritdoc />
    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    /// <inheritdoc />
    public override SequenceIterator Iterate(DynamicContext context)
    {
        var results = new List<Item>();
        SequenceIterator items = _inner.Iterate(context);
        while (items.MoveNext())
        {
            if (items.Current is NodeItem node && !node.IsNamespace)
            {
                var builder = new TreeBuilder(fragment: true, baseUri: null) { ReplaceDuplicateAttributes = true };
                var sink = new ConstructionSink(builder, Preserving);
                bool document = node.NodeKind == NodeKind.Document && !node.IsAttribute && !node.IsNamespace;
                if (document)
                {
                    sink.StartDocument(node.Tree.DocumentUri);
                }

                Write(sink, node);
                if (document)
                {
                    sink.EndDocument();
                }

                results.Add(sink.Finish(builder)!);
            }
            else
            {
                results.Add(items.Current);
            }
        }

        return SequenceIterator.Of(results.ToArray());
    }

    /// <inheritdoc />
    public override void Process(DynamicContext context, IXdmEventSink output)
    {
        if (output is not ConstructionSink sink)
        {
            base.Process(context, output);
            return;
        }

        bool strip = sink.Strip;
        sink.Strip = StripIn(sink);
        try
        {
            bool previousAtomic = false;
            SequenceIterator items = _inner.Iterate(context);
            while (items.MoveNext())
            {
                if (items.Current is NodeItem node)
                {
                    Write(sink, node);
                    previousAtomic = false;
                }
                else
                {
                    if (previousAtomic)
                    {
                        sink.Text(" ".AsSpan());
                    }

                    sink.Text(items.Current.GetStringValue().AsSpan());
                    previousAtomic = true;
                }
            }
        }
        finally
        {
            sink.Strip = strip;
        }
    }

    private void Write(ConstructionSink sink, NodeItem node)
    {
        if (node.IsAttribute)
        {
            WriteAttribute(sink, node);
            return;
        }

        if (node.IsNamespace || node.NodeKind is not (NodeKind.Element or NodeKind.Document))
        {
            sink.CopyNode(node);
            return;
        }

        sink.CopyNode(ValidateTree(node));
    }

    /// <summary>Validates an element or document node and returns the node with its annotations; a lax node no declaration covers comes back as it is.</summary>
    private NodeItem ValidateTree(NodeItem node)
    {
        if (IsUntypedAtomicType && node.NodeKind == NodeKind.Element)
        {
            return AsUntypedAtomic(node);
        }

        if (node.NodeKind == NodeKind.Document)
        {
            CheckDocumentContent(node);
        }

        try
        {
            foreach (IImportedSchema schema in _schemas)
            {
                NodeItem? validated = _typeLocal is null ? schema.Validate(node) : schema.ValidateAs(node, _typeNamespace ?? string.Empty, _typeLocal);
                if (validated is not null)
                {
                    return validated;
                }
            }

            // An element that names its type with xsi:type is assessed by that type though no declaration covers it.
            if (_typeLocal is null)
            {
                foreach (IImportedSchema schema in _schemas)
                {
                    if (schema.ValidateByXsiType(node) is { } byType)
                    {
                        return byType;
                    }
                }
            }
        }
        catch (XmlZoatException e) when (e.ErrorCode.LocalName == "XQDY0027")
        {
            // A duplicate ID or an IDREF with no ID is XTTE1555, not a failure to match the type (taken from the suite, not read from the specification).
            bool identity = e.Message.Contains("is not unique") || e.Message.Contains("matches no ID");
            throw XsltErrors.Error(identity ? "XTTE1555" : InvalidCode(), e.Message);
        }

        return _lax
            ? node
            : throw XsltErrors.Error("XTTE1512", "No imported schema declares the element " + FirstElementName(node) + ", so it cannot be validated.");
    }

    /// <summary>The element with the type annotation xs:untypedAtomic, which no schema defines (validation-0108); its content is copied as it is.</summary>
    private NodeItem AsUntypedAtomic(NodeItem element)
    {
        foreach (NodeItem child in NodeAxes.Select(element, Axis.Child))
        {
            if (child.NodeKind == NodeKind.Element)
            {
                // xs:untypedAtomic is a simple type, so an element with element children cannot be of it (validation-0109).
                throw XsltErrors.Error(InvalidCode(), "The element " + element.LocalName + " has element content, which the type xs:untypedAtomic does not allow.");
            }
        }

        var builder = new TreeBuilder(fragment: true, baseUri: null);
        var sink = new ConstructionSink(builder, Preserving);
        TreeReplay.Replay(element, new RetypingSink(sink, TypeCodes.UntypedAtomic));
        return sink.Finish(builder)!;
    }

    /// <summary>Passes events on, giving the outermost element the type code it was made with.</summary>
    private sealed class RetypingSink : IXdmEventSink
    {
        private readonly IXdmEventSink _inner;
        private readonly int _typeCode;
        private bool _done;

        public RetypingSink(IXdmEventSink inner, int typeCode)
        {
            _inner = inner;
            _typeCode = typeCode;
        }

        public void StartDocument(string? baseUri) => _inner.StartDocument(baseUri);

        public void EndDocument() => _inner.EndDocument();

        public void StartElement(int nameCode, string prefix, int typeCode)
        {
            _inner.StartElement(nameCode, prefix, _done ? typeCode : _typeCode);
            _done = true;
        }

        public void Namespace(string prefix, string uri) => _inner.Namespace(prefix, uri);

        public void Attribute(int nameCode, string prefix, string value, int typeCode) => _inner.Attribute(nameCode, prefix, value, typeCode);

        public void EndElement() => _inner.EndElement();

        public void Text(ReadOnlySpan<char> text) => _inner.Text(text);

        public void Comment(string text) => _inner.Comment(text);

        public void ProcessingInstruction(string target, string data) => _inner.ProcessingInstruction(target, data);
    }

    private bool IsUntypedAtomicType => _typeLocal == "untypedAtomic" && _typeNamespace == NamespaceUris.Xs;

    /// <summary>The error for a node the schema finds invalid: XTTE1540 for a <c>type</c>, XTTE1515 under <c>lax</c>, XTTE1510 under <c>strict</c> (the three are told apart in error-1510 to error-1515 of the suite).</summary>
    private string InvalidCode() => _typeLocal is not null ? "XTTE1540" : _lax ? "XTTE1515" : "XTTE1510";

    private static string FirstElementName(NodeItem node)
    {
        foreach (NodeItem child in node.NodeKind == NodeKind.Document ? NodeAxes.Select(node, Axis.Child) : new[] { node })
        {
            if (child.NodeKind == NodeKind.Element)
            {
                return child.LocalName;
            }
        }

        return string.Empty;
    }

    /// <summary>A document node is validated as its one element child: it has exactly one, and no text child.</summary>
    private static void CheckDocumentContent(NodeItem document)
    {
        int elements = 0;
        foreach (NodeItem child in NodeAxes.Select(document, Axis.Child))
        {
            if (child.NodeKind == NodeKind.Element)
            {
                elements++;
            }
            else if (child.NodeKind == NodeKind.Text)
            {
                throw XsltErrors.Error("XTTE1550", "A document node that is validated has text as a child.");
            }
        }

        if (elements != 1)
        {
            throw XsltErrors.Error("XTTE1550", "A document node that is validated has " + elements + " element children, and needs exactly one.");
        }
    }

    private void WriteAttribute(ConstructionSink sink, NodeItem node)
    {
        string value = node.GetStringValue();
        if (IsUntypedAtomicType)
        {
            // xs:untypedAtomic is not a simple type of a schema, but the annotation of a node that has none (validation-0108).
            sink.Attribute(node.NameCode, node.Prefix, value, TypeCodes.UntypedAtomic);
            return;
        }

        AttributeAnnotation? annotation = null;
        foreach (IImportedSchema schema in _schemas)
        {
            annotation = _typeLocal is null
                ? schema.AnnotateAttributeByDeclaration(node.NamespaceUri, node.LocalName, value, _namespaces)
                : schema.AnnotateAttribute(_typeNamespace ?? string.Empty, _typeLocal, value, _namespaces);
            if (annotation is not null)
            {
                break;
            }
        }

        if (annotation is null)
        {
            if (_typeLocal is not null)
            {
                throw XsltErrors.Error("XTTE1535", "An attribute cannot be validated against the type " + _typeLocal + ", which is not a simple type.");
            }

            // No declaration: validation="lax" keeps the attribute as it is, and "strict" cannot assess it.
            if (!_lax)
            {
                throw XsltErrors.Error("XTTE1512", "No imported schema declares the attribute " + node.LocalName + ", so it cannot be validated.");
            }

            sink.CopyNode(node);
            return;
        }

        if (annotation.InvolvesQName)
        {
            // A constructed attribute may not be validated against a type derived from or built from xs:QName or xs:NOTATION (the condition is quoted in error-1545a of the suite).
            throw XsltErrors.Error("XTTE1545", "The attribute " + node.LocalName + " would be validated against a type that is derived from or built from xs:QName or xs:NOTATION.");
        }

        if (annotation.Error is not null)
        {
            throw XsltErrors.Error(InvalidCode(), "The attribute " + node.LocalName + " is not valid" + (_typeLocal is null ? string.Empty : " for the type " + _typeLocal) + ": " + annotation.Error);
        }

        if (annotation.Types is { } types)
        {
            sink.UseTypes(types);
        }

        sink.Attribute(node.NameCode, node.Prefix, value, annotation.TypeCode);
        if (annotation.Values is { } values)
        {
            sink.AttributeTypedValue(values);
        }
    }
}
