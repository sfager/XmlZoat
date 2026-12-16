using XmlZoat.Serialization;
using XmlZoat.Xslt.Runtime;
using XmlZoat.Core.Items;

namespace XmlZoat.Xslt;

/// <summary>A secondary result tree made by <c>xsl:result-document</c> (XSLT 2.0 §19.1), with the serialization parameters that apply to it.</summary>
public sealed class XsltResultDocument
{
    private readonly ResultTree _tree;

    internal XsltResultDocument(ResultTree tree) => _tree = tree;

    /// <summary>The <c>href</c> of the instruction, as written; the empty string if it had none.</summary>
    public string Uri => _tree.Uri;

    /// <summary>The document node of the result tree.</summary>
    public XdmNode Document => new(_tree.Root);

    /// <summary>Serializes the result tree with the parameters of its output definition and the instruction.</summary>
    public string Serialize() => Serializer.ToString(new Item[] { _tree.Root }, _tree.Options);

}
