using System;
using System.IO;
using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;

namespace XmlZoat.Compatibility;

/// <summary>Adapts an <see cref="XmlResolver"/> to <see cref="IResourceResolver"/>, and lets the document function be switched off after the stylesheet has loaded.</summary>
internal sealed class XmlResolverAdapter : IResourceResolver
{
    private readonly XmlResolver _resolver;

    public XmlResolverAdapter(XmlResolver resolver) => _resolver = resolver;

    /// <summary>False once the stylesheet is loaded and <see cref="XsltSettings.EnableDocumentFunction"/> is off: only loading reads through the resolver then.</summary>
    public volatile bool AllowRuntimeReads = true;

    public bool Loading { get; set; } = true;

    public Stream? Open(ResourceRequest request)
    {
        if (!Loading && !AllowRuntimeReads)
        {
            return null;
        }

        try
        {
            return _resolver.GetEntity(new Uri(request.AbsoluteUri), null, typeof(Stream)) as Stream;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or System.Net.WebException or UriFormatException)
        {
            return null;
        }
    }
}

/// <summary>Conversions between the System.Xml types and the XmlZoat data model.</summary>
internal static class Interop
{
    public static XmlReader ReaderOf(IXPathNavigable input)
    {
        if (input is null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        return input.CreateNavigator()!.ReadSubtree();
    }

    public static XdmNode Load(XmlReader reader, string? baseUri) => XdmDocument.Load(reader, baseUri ?? (reader.BaseURI.Length == 0 ? null : reader.BaseURI));

    public static XdmNode LoadUri(string uri, XmlResolver? resolver)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = resolver ?? new XmlUrlResolver() };
        using XmlReader reader = XmlReader.Create(uri, settings);
        return Load(reader, null);
    }

    /// <summary>Reads a parameter value of the kinds <c>XsltArgumentList</c> accepts.</summary>
    public static XdmValue ToValue(object value)
    {
        switch (value)
        {
            case string s:
                return new XdmValue(XdmAtomicValue.FromString(s));
            case bool b:
                return new XdmValue(XdmAtomicValue.FromBoolean(b));
            case double d:
                return new XdmValue(XdmAtomicValue.FromDouble(d));
            case float f:
                return new XdmValue(XdmAtomicValue.FromDouble(f));
            case decimal m:
                return new XdmValue(XdmAtomicValue.FromDouble((double)m));
            case int or long or short or byte or sbyte or ushort or uint:
                return new XdmValue(XdmAtomicValue.FromDouble(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)));
            case XPathNodeIterator iterator:
                {
                    var nodes = new System.Collections.Generic.List<XdmItem>();
                    foreach (XPathNavigator navigator in iterator.Clone())
                    {
                        nodes.Add(Load(navigator.ReadSubtree(), null));
                    }

                    return new XdmValue(nodes);
                }

            case XPathNavigator navigator:
                return new XdmValue(Load(navigator.ReadSubtree(), null));
            case IXPathNavigable navigable:
                return new XdmValue(Load(ReaderOf(navigable), null));
            default:
                throw new ArgumentException("The parameter value of type " + value.GetType().FullName + " is not a string, number, boolean, node or node set.");
        }
    }

    /// <summary>Writes the nodes of <paramref name="node"/> to <paramref name="writer"/>.</summary>
    public static void Write(XdmNode node, XmlWriter writer)
    {
        switch (node.Kind)
        {
            case XdmNodeKind.Document:
                foreach (XdmNode child in node.Children)
                {
                    Write(child, writer);
                }

                break;
            case XdmNodeKind.Element:
                XdmQName name = node.Name!;
                writer.WriteStartElement(name.Prefix, name.LocalName, name.NamespaceUri);
                foreach (XdmNode attribute in node.Attributes)
                {
                    XdmQName attributeName = attribute.Name!;
                    writer.WriteStartAttribute(attributeName.Prefix, attributeName.LocalName, attributeName.NamespaceUri);
                    writer.WriteString(attribute.StringValue);
                    writer.WriteEndAttribute();
                }

                foreach (XdmNode child in node.Children)
                {
                    Write(child, writer);
                }

                writer.WriteEndElement();
                break;
            case XdmNodeKind.Text:
                writer.WriteString(node.StringValue);
                break;
            case XdmNodeKind.Comment:
                writer.WriteComment(node.StringValue);
                break;
            case XdmNodeKind.ProcessingInstruction:
                writer.WriteProcessingInstruction(node.Name!.LocalName, node.StringValue);
                break;
        }
    }

    public static XsltException ToRuntime(XmlZoatException ex) => new Failure(ex);

    public static XsltCompileException ToCompile(XmlZoatException ex, string? uri) =>
        new(ex, ex.Location?.ModuleUri ?? uri ?? string.Empty, ex.Location?.LineNumber ?? 0, ex.Location?.ColumnNumber ?? 0);

    /// <summary>An <see cref="XsltException"/> that has the position of the XmlZoat error.</summary>
    private sealed class Failure : XsltException
    {
        private readonly XmlZoatException _source;

        public Failure(XmlZoatException source)
            : base(source.Message, source) => _source = source;

        public override string? SourceUri => _source.Location?.ModuleUri;

        public override int LineNumber => _source.Location?.LineNumber ?? 0;

        public override int LinePosition => _source.Location?.ColumnNumber ?? 0;
    }
}
