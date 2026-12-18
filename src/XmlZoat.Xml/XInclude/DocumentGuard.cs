using System;
using XmlZoat.Core.Events;
using XmlZoat.Core.Trees;

namespace XmlZoat.Xml.XInclude;

/// <summary>
/// The last stage before the tree builder: it checks that the result is a well-formed document, which XInclude 1.0 §4.1 requires
/// ("the result infoset must be a well-formed document"): exactly one top-level element and no top-level text.
/// </summary>
internal sealed class DocumentGuard : IXdmEventSink
{
    private readonly TreeBuilder _builder;
    private readonly string? _location;
    private int _depth;
    private int _topLevelElements;

    public DocumentGuard(TreeBuilder builder, string? location)
    {
        _builder = builder;
        _location = location;
    }

    public void StartDocument(string? baseUri) => _builder.StartDocument(baseUri);

    public void EndDocument()
    {
        if (_topLevelElements != 1)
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
