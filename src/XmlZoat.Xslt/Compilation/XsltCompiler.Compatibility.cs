using System;
using System.Collections.Generic;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt.Compilation;

/// <summary>Forwards-compatible processing (XSLT 2.0 §3.9) and extension instructions (§18.2).</summary>
internal sealed partial class XsltCompiler
{
    /// <summary>
    /// Whether the element is processed in forwards-compatible mode: its effective version is greater than the version this processor implements for it, 1.0 in XSLT 1.0 mode and 2.0 otherwise (XSLT 1.0 §2.5, XSLT 2.0 §3.9).
    /// An XSLT element that is not a known instruction is then not an error, and an unknown declaration is ignored.
    /// </summary>
    private bool IsForwardsCompatible(XslElement element) => element.EffectiveVersion() > (IsXslt10(element) ? 1.0 : 2.0);

    /// <summary>
    /// Whether the element is an extension instruction: a literal result element in a namespace that an
    /// <c>extension-element-prefixes</c> attribute on it or an ancestor names (XSLT 2.0 §18.2).
    /// </summary>
    private static bool IsExtensionInstruction(XslElement element)
    {
        if (element.NamespaceUri.Length == 0 || element.IsXsl)
        {
            return false;
        }

        for (XslElement? e = element; e is not null; e = e.Parent)
        {
            string? list = e.IsXsl ? e.Attr("extension-element-prefixes") : e.AttrInXsl("extension-element-prefixes");
            if (list is null)
            {
                continue;
            }

            foreach (string token in list.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
            {
                string prefix = token == "#default" ? string.Empty : token;
                if (e.Namespaces.TryGetValue(prefix, out string? uri) && uri == element.NamespaceUri)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// An instruction this processor does not implement: an extension instruction, or an XSLT element of a later version. Its
    /// <c>xsl:fallback</c> children are instantiated in its place; without any it is the error XTDE1450, raised only when it is
    /// evaluated (XSLT 2.0 §18.2.3 and §3.9).
    /// </summary>
    private Expression CompileUnsupportedInstruction(XslElement element, TemplateScope scope)
    {
        var fallbacks = new List<Expression>();
        foreach (XslNode child in element.Children)
        {
            if (child is XslElement { IsXsl: true, LocalName: "fallback" } fallback)
            {
                fallbacks.Add(CompileSequence(fallback.Children, scope));
            }
        }

        if (fallbacks.Count == 0)
        {
            return new UnsupportedInstructionExpression(element.IsXsl ? "xsl:" + element.LocalName : element.Prefix.Length == 0 ? element.LocalName : element.Prefix + ":" + element.LocalName);
        }

        return fallbacks.Count == 1 ? fallbacks[0] : new SequenceExpression(fallbacks.ToArray());
    }
}
