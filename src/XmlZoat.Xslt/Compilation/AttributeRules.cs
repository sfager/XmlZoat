using System.Collections.Generic;

namespace XmlZoat.Xslt.Compilation;

/// <summary>
/// The attributes each XSLT 2.0 element may have (XSLT 2.0 §3.5, and the element's own section). An attribute that is not in
/// the table is XTSE0090; the standard attributes are allowed on every element.
/// </summary>
internal static class AttributeRules
{
    private static readonly string[] Standard =
    {
        "default-collation", "exclude-result-prefixes", "extension-element-prefixes", "use-when", "version", "xpath-default-namespace",
    };

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["stylesheet"] = new[] { "id", "default-validation", "input-type-annotations" },
        ["transform"] = new[] { "id", "default-validation", "input-type-annotations" },
        ["template"] = new[] { "match", "name", "priority", "mode", "as" },
        ["apply-templates"] = new[] { "select", "mode" },
        ["call-template"] = new[] { "name" },
        ["with-param"] = new[] { "name", "select", "as", "tunnel" },
        ["param"] = new[] { "name", "select", "as", "required", "tunnel" },
        ["variable"] = new[] { "name", "select", "as" },
        ["value-of"] = new[] { "select", "separator", "disable-output-escaping" },
        ["text"] = new[] { "disable-output-escaping" },
        ["if"] = new[] { "test" },
        ["choose"] = System.Array.Empty<string>(),
        ["when"] = new[] { "test" },
        ["otherwise"] = System.Array.Empty<string>(),
        ["for-each"] = new[] { "select" },
        ["sort"] = new[] { "select", "lang", "order", "collation", "stable", "case-order", "data-type" },
        ["copy"] = new[] { "copy-namespaces", "inherit-namespaces", "use-attribute-sets", "type", "validation" },
        ["copy-of"] = new[] { "select", "copy-namespaces", "type", "validation" },
        ["element"] = new[] { "name", "namespace", "inherit-namespaces", "use-attribute-sets", "type", "validation" },
        ["attribute"] = new[] { "name", "namespace", "select", "separator", "type", "validation" },
        ["comment"] = new[] { "select" },
        ["processing-instruction"] = new[] { "name", "select" },
        ["namespace"] = new[] { "name", "select" },
        ["sequence"] = new[] { "select" },
        ["message"] = new[] { "select", "terminate" },
        ["fallback"] = System.Array.Empty<string>(),
        ["document"] = new[] { "validation", "type" },
        ["number"] = new[] { "value", "select", "level", "count", "from", "format", "lang", "letter-value", "ordinal", "grouping-separator", "grouping-size" },
        ["for-each-group"] = new[] { "select", "group-by", "group-adjacent", "group-starting-with", "group-ending-with", "collation" },
        ["analyze-string"] = new[] { "select", "regex", "flags" },
        ["matching-substring"] = System.Array.Empty<string>(),
        ["non-matching-substring"] = System.Array.Empty<string>(),
        ["next-match"] = System.Array.Empty<string>(),
        ["apply-imports"] = System.Array.Empty<string>(),
        ["perform-sort"] = new[] { "select" },
        ["result-document"] = new[]
        {
            "format", "href", "validation", "type", "method", "byte-order-mark", "cdata-section-elements", "doctype-public", "doctype-system",
            "encoding", "escape-uri-attributes", "include-content-type", "indent", "media-type", "normalization-form", "omit-xml-declaration",
            "standalone", "undeclare-prefixes", "use-character-maps", "output-version",
        },
        ["include"] = new[] { "href" },
        ["import"] = new[] { "href" },
        ["import-schema"] = new[] { "namespace", "schema-location" },
        ["key"] = new[] { "name", "match", "use", "collation" },
        ["decimal-format"] = new[]
        {
            "name", "decimal-separator", "grouping-separator", "infinity", "minus-sign", "NaN", "percent", "per-mille", "zero-digit", "digit", "pattern-separator",
        },
        ["function"] = new[] { "name", "as", "override" },
        ["output"] = new[]
        {
            "name", "method", "byte-order-mark", "cdata-section-elements", "doctype-public", "doctype-system", "encoding", "escape-uri-attributes",
            "include-content-type", "indent", "media-type", "normalization-form", "omit-xml-declaration", "standalone", "undeclare-prefixes",
            "use-character-maps", "version",
        },
        ["strip-space"] = new[] { "elements" },
        ["preserve-space"] = new[] { "elements" },
        ["namespace-alias"] = new[] { "stylesheet-prefix", "result-prefix" },
        ["character-map"] = new[] { "name", "use-character-maps" },
        ["output-character"] = new[] { "character", "string" },
        ["attribute-set"] = new[] { "name", "use-attribute-sets" },
    };

    /// <summary>The XSLT attributes a literal result element may carry (§11.1.1).</summary>
    private static readonly string[] LiteralResultElement =
    {
        "use-attribute-sets", "type", "validation", "inherit-namespaces", "default-collation", "exclude-result-prefixes",
        "extension-element-prefixes", "use-when", "version", "xpath-default-namespace",
    };

    /// <summary>Checks the attributes of <paramref name="root"/> and every element below it, except where the stylesheet asks for forwards-compatible processing (§3.9).</summary>
    public static void CheckTree(XslElement root)
    {
        if (!IsForwardsCompatible(root))
        {
            Check(root);
        }

        foreach (XslNode child in root.Children)
        {
            if (child is XslElement element)
            {
                CheckTree(element);
            }
        }
    }

    private static bool IsForwardsCompatible(XslElement element) =>
        element.Inherited("version") is { } version
        && double.TryParse(version.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number)
        && number > 2.0;

    /// <summary>Raises XTSE0090 for an attribute of an XSLT element that the element does not have, and XTSE0805 for an unknown XSLT attribute on a literal result element.</summary>
    public static void Check(XslElement element)
    {
        if (element.IsXsl)
        {
            foreach (XslAttribute attribute in element.Attributes)
            {
                if (attribute.NamespaceUri == XslNamespaces.Xsl)
                {
                    throw XsltErrors.Error("XTSE0090", "xsl:" + element.LocalName + " has the attribute xsl:" + attribute.LocalName + ", which an XSLT element cannot have.");
                }
            }

            if (!Allowed.TryGetValue(element.LocalName, out string[]? names))
            {
                return;
            }

            foreach (XslAttribute attribute in element.Attributes)
            {
                if (attribute.NamespaceUri.Length != 0)
                {
                    continue;
                }

                if (System.Array.IndexOf(names, attribute.LocalName) < 0 && System.Array.IndexOf(Standard, attribute.LocalName) < 0)
                {
                    throw XsltErrors.Error("XTSE0090", "xsl:" + element.LocalName + " has the attribute " + attribute.LocalName + ", which it cannot have.");
                }
            }

            return;
        }

        foreach (XslAttribute attribute in element.Attributes)
        {
            if (attribute.NamespaceUri == XslNamespaces.Xsl && System.Array.IndexOf(LiteralResultElement, attribute.LocalName) < 0)
            {
                throw XsltErrors.Error("XTSE0805", "The literal result element " + element.LocalName + " has the unknown attribute xsl:" + attribute.LocalName + ".");
            }
        }
    }
}
