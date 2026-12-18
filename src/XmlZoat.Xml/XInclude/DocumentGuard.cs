using System;
using System.Collections.Generic;
using XmlZoat.Core.Events;
using XmlZoat.Core.Trees;

namespace XmlZoat.Xml.XInclude;

/// <summary>
/// The last stage before the tree builder: it checks that the result is a well-formed document, which XInclude 1.0 §4.1 requires
/// ("the result infoset must be a well-formed document"): exactly one top-level element and no top-level text.
/// </summary>
internal sealed class DocumentGuard : IXdmEventSink, IXdmDtdSink
{
    private readonly TreeBuilder _builder;
    private readonly string? _location;
    private readonly bool _requireDocument;
    private readonly Dictionary<string, UnparsedEntityInfo> _entities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NotationInfo> _notations = new(StringComparer.Ordinal);
    private int _depth;
    private int _topLevelElements;

    public DocumentGuard(TreeBuilder builder, string? location, bool requireDocument = true)
    {
        _requireDocument = requireDocument;
        _builder = builder;
        _location = location;
    }

    public void StartDocument(string? baseUri) => _builder.StartDocument(baseUri);

    /// <summary>XInclude 1.0 §4.5.7: an unparsed entity of an included document is added to the result; one with the same name but another system identifier, public identifier or notation is a fatal error.</summary>
    public void UnparsedEntity(UnparsedEntityInfo entity)
    {
        if (_entities.TryGetValue(entity.Name, out UnparsedEntityInfo? existing))
        {
            if (!existing.Equals(entity))
            {
                throw Fatal("The unparsed entity '" + entity.Name + "' is declared differently in the including and the included document (XInclude 1.0 §4.5.7).");
            }

            return;
        }

        _entities[entity.Name] = entity;
        _builder.UnparsedEntity(entity);
    }

    /// <summary>XInclude 1.0 §4.5.8: a notation of an included document is added to the result; one with the same name but other identifiers is a fatal error.</summary>
    public void Notation(NotationInfo notation)
    {
        if (_notations.TryGetValue(notation.Name, out NotationInfo? existing))
        {
            if (!existing.Equals(notation))
            {
                throw Fatal("The notation '" + notation.Name + "' is declared differently in the including and the included document (XInclude 1.0 §4.5.8).");
            }

            return;
        }

        _notations[notation.Name] = notation;
        _builder.Notation(notation);
    }

    public void EndDocument()
    {
        if (_requireDocument && _topLevelElements != 1)
        {
            throw Fatal("The result of inclusion has " + _topLevelElements + " top-level elements; a document needs exactly one.");
        }

        _builder.EndDocument();
    }

    public void StartElement(int nameCode, string prefix, int typeCode)
    {
        if (_depth++ == 0)
        {
            _topLevelElements++;
        }

        _builder.StartElement(nameCode, prefix, typeCode);
    }

    public void Namespace(string prefix, string uri) => _builder.Namespace(prefix, uri);

    public void Attribute(int nameCode, string prefix, string value, int typeCode)
    {
        if (_depth == 0)
        {
            throw Fatal("An attribute cannot be included at the top level of a document.");
        }

        _builder.Attribute(nameCode, prefix, value, typeCode);
    }

    public void EndElement()
    {
        _depth--;
        _builder.EndElement();
    }

    public void Text(ReadOnlySpan<char> text)
    {
        if (_depth == 0)
        {
            foreach (char c in text)
            {
                if (!char.IsWhiteSpace(c))
                {
                    throw Fatal("Text cannot be included at the top level of a document.");
                }
            }

            return;
        }

        _builder.Text(text);
    }

    public void Comment(string text) => _builder.Comment(text);

    public void ProcessingInstruction(string target, string data) => _builder.ProcessingInstruction(target, data);

    private XmlZoatDynamicException Fatal(string message) =>
        new(XIncludeErrors.Fatal, message, new SourceLocation(_location, 0, 0));
}
