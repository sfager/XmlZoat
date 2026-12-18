using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;

namespace XmlZoat.Xml.XInclude;

/// <summary>Expands the inclusions of a whole document tree: the engine behind <c>XIncludeProcessor</c> and the XInclude option of <c>fn:doc</c>.</summary>
internal static class XIncludeRunner
{
    /// <summary>Returns a new tree for <paramref name="source"/> with its inclusions expanded. <paramref name="source"/> is not changed.</summary>
    /// <param name="source">A tree rooted at a document node.</param>
    /// <param name="options">The options.</param>
    /// <param name="xpath">Evaluates <c>xpointer()</c> parts; null leaves that scheme not understood.</param>
    public static TinyTree Process(TinyTree source, XIncludeOptions options, IXPointerXPath? xpath)
    {
        var context = new XIncludeContext(options, xpath);
        var builder = new TreeBuilder();
        var guard = new DocumentGuard(builder, source.DocumentUri);
        string? baseUri = source.DocumentUri;
        var filter = new XIncludeFilter(context, guard, baseUri, 0, source);
        if (baseUri is not null)
        {
            context.Active.Add(XIncludeContext.KeyOf(baseUri, null));
        }

        TreeReplay.Replay(NodeItem.Root(source), filter);
        return builder.Build();
    }
}
