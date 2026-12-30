using System;
using System.Linq;
using XmlZoat.Core.Events;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Copies of the element nodes of a result without their type annotations, for <c>assert-xml</c>: the expected XML is untyped, and
/// <c>fn:deep-equal</c> does not find a typed element equal to an untyped one (F&amp;O 1.0 §15.3.1).
/// </summary>
internal static class UntypedCopy
{
    public static Item[] Of(Item[] items) => items.Select(Copy).ToArray();

    private static Item Copy(Item item)
    {
        if (item is not NodeItem { NodeKind: NodeKind.Element } element)
        {
            return item;
        }

        var builder = new TreeBuilder(fragment: true, baseUri: null);
        TreeReplay.Replay(element, new Sink(builder), inheritNamespaces: true);
        return NodeItem.Root(builder.Build());
    }

    // Not an IXdmAnnotationSink, so a replay gives it no typed values.
    private sealed class Sink : IXdmEventSink
    {
        private readonly TreeBuilder _builder;

        public Sink(TreeBuilder builder) => _builder = builder;

        public void StartDocument(string? baseUri) => _builder.StartDocument(baseUri);

        public void EndDocument() => _builder.EndDocument();

        public void StartElement(int nameCode, string prefix, int typeCode) => _builder.StartElement(nameCode, prefix, TypeCodes.Untyped);

        public void EndElement() => _builder.EndElement();

        public void Namespace(string prefix, string uri) => _builder.Namespace(prefix, uri);

        public void Attribute(int nameCode, string prefix, string value, int typeCode) => _builder.Attribute(nameCode, prefix, value, TypeCodes.UntypedAtomic);

        public void Text(ReadOnlySpan<char> text) => _builder.Text(text);

        public void Comment(string text) => _builder.Comment(text);

        public void ProcessingInstruction(string target, string data) => _builder.ProcessingInstruction(target, data);
    }
}
