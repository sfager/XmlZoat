using System;
using System.Xml.Linq;
using XmlZoat.Core.Events;
using XmlZoat.Core.Names;
using XmlZoat.Schema.Components;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Schema.Validation;

/// <summary>
/// A pipeline stage that validates the document it is sent. It takes the events of one document, holds them until the document ends,
/// validates the result against a schema and, when the document is valid, passes the same document on to the next stage with the
/// type annotations the validation produced (<see cref="InstanceValidator.ValidateAnnotated"/>). A document that is not valid is not passed on;
/// <see cref="Result"/> says why.
/// </summary>
/// <remarks>
/// This is not a streaming validator in the sense of holding bounded memory: the validator works on a whole tree, so the stage buffers the
/// document. What it provides is the event interface, so a validation can sit anywhere a tree builder or serializer can, for example behind
/// the result of a transformation. The base URI sent to <see cref="StartDocument"/> is passed on to the next stage.
/// </remarks>
internal sealed class ValidatingSink : IXdmEventSink
{
    private readonly CompiledSchema _schema;
    private readonly XsdVersion _version;
    private readonly IXdmEventSink _next;
    private XDocument? _document;
    private string? _baseUri;
    private XContainer? _current;
    private XElement? _open;
    private bool _contentStarted;

    /// <param name="schema">The compiled schema to validate against.</param>
    /// <param name="version">The XSD version whose rules apply.</param>
    /// <param name="next">The stage that receives the document when it is valid.</param>
    public ValidatingSink(CompiledSchema schema, XsdVersion version, IXdmEventSink next)
    {
        _schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _version = version;
        _next = next ?? throw new ArgumentNullException(nameof(next));
    }

    /// <summary>The verdict, available once <see cref="EndDocument"/> has been called; null before that.</summary>
    public ValidationResult? Result { get; private set; }

    /// <summary>Whether a duplicate ID, or an IDREF that matches no ID, makes the document invalid; true unless set otherwise.</summary>
    public bool CheckIdentity { get; set; } = true;

    /// <summary>Whether an ENTITY value must name an unparsed entity of the document; true unless set otherwise. A tree built from events no longer has the declarations to check against.</summary>
    public bool CheckEntities { get; set; } = true;

    /// <summary>Whether the root element is assessed by the type its <c>xsi:type</c> names and not by its declaration, if it has one (validation by <c>type</c> in XSLT, import-schema-138).</summary>
    public bool ByTypeOnly { get; set; }

    /// <inheritdoc />
    public void StartDocument(string? baseUri)
    {
        if (_document is not null)
        {
            throw new InvalidOperationException("A validating sink takes one document.");
        }

        _document = new XDocument();
        _baseUri = baseUri;
        _current = _document;
    }

    /// <inheritdoc />
    public void EndDocument()
    {
        XDocument document = _document ?? throw new InvalidOperationException("EndDocument without StartDocument.");
        if (!ReferenceEquals(_current, document))
        {
            throw new InvalidOperationException("EndDocument with an element still open.");
        }

        AnnotatedValidation outcome = InstanceValidator.ValidateAnnotated(_schema, document, _version, CheckIdentity, CheckEntities, ByTypeOnly, _baseUri);
        Result = outcome.Result;
        if (outcome.Document is not null)
        {
            TreeReplay.Replay(outcome.Document, _next);
        }
    }

    /// <inheritdoc />
    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        XContainer parent = _current ?? throw new InvalidOperationException("StartElement outside a document.");
        NamePool pool = NamePool.Shared;
        var element = new XElement(XNamespace.Get(pool.GetNamespaceUri(nameCode)) + pool.GetLocalName(nameCode));
        parent.Add(element);
        _current = element;
        _open = element;
        _contentStarted = false;
    }

    /// <inheritdoc />
    public void Namespace(string prefix, string uri)
    {
        XElement element = OpenElement();
        if (uri.Length == 0 && prefix.Length > 0)
        {
            // A binding replayed from an ancestor of the validated element is already here.
            element.Attribute(XNamespace.Xmlns + prefix)?.Remove();
            element.AddAnnotation(new UndeclaredPrefix(prefix));
            return;
        }

        element.SetAttributeValue(prefix.Length == 0 ? XNamespace.None + "xmlns" : XNamespace.Xmlns + prefix, uri);
    }

    /// <inheritdoc />
    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
        XElement element = OpenElement();
        NamePool pool = NamePool.Shared;
        element.Add(new XAttribute(XNamespace.Get(pool.GetNamespaceUri(nameCode)) + pool.GetLocalName(nameCode), value));
    }

    /// <inheritdoc />
    public void EndElement()
    {
        if (_current is not XElement element)
        {
            throw new InvalidOperationException("EndElement without an open element.");
        }

        _current = element.Parent ?? (XContainer?)_document;
        _open = null;
        _contentStarted = true;
    }

    /// <inheritdoc />
    public void Text(ReadOnlySpan<char> text)
    {
        if (text.Length == 0)
        {
            return;
        }

        Content().Add(text.ToString());
    }

    /// <inheritdoc />
    public void Comment(string text) => Content().Add(new XComment(text));

    /// <inheritdoc />
    public void ProcessingInstruction(string target, string data) => Content().Add(new XProcessingInstruction(target, data));

    private XElement OpenElement()
    {
        if (_open is null || _contentStarted || !ReferenceEquals(_current, _open))
        {
            throw new InvalidOperationException("Namespaces and attributes must follow StartElement directly.");
        }

        return _open;
    }

    private XContainer Content()
    {
        _contentStarted = true;
        return _current ?? throw new InvalidOperationException("Content outside a document.");
    }
}
