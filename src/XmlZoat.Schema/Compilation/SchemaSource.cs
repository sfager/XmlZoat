using System.Xml.Linq;

namespace XmlZoat.Schema.Compilation;

/// <summary>A parsed schema document and the absolute URI that relative <c>schemaLocation</c> values resolve against.</summary>
internal readonly struct SchemaSource
{
    public SchemaSource(XDocument document, string? baseUri)
    {
        Document = document;
        BaseUri = baseUri;
    }

    public XDocument Document { get; }

    public string? BaseUri { get; }
}
