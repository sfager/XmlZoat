using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

/// <summary>
/// Conditional inclusion (XSD 1.1 Part 1 §4.2.2): before a schema document is read, every element whose <c>vc:</c> attributes
/// do not hold for this processor is removed with its attributes and descendants. The processor's version V is 1.1 for an
/// XSD 1.1 check and 1.0 for an XSD 1.0 check; <c>vc:minVersion</c> is inclusive and <c>vc:maxVersion</c> exclusive.
/// </summary>
internal static class ConditionalInclusion
{
    public static readonly XNamespace Ns = "http://www.w3.org/2007/XMLSchema-versioning";

    private static readonly XNamespace Xs = "http://www.w3.org/2001/XMLSchema";

    private static readonly string[] Facets10 =
    {
        "length", "minLength", "maxLength", "pattern", "enumeration", "whiteSpace",
        "maxInclusive", "maxExclusive", "minExclusive", "minInclusive", "totalDigits", "fractionDigits",
    };

    private static readonly string[] Facets11 = { "assertion", "explicitTimezone" };

    /// <summary>Whether any element of the document carries an attribute of the versioning namespace.</summary>
    public static bool Uses(XElement root) => root.DescendantsAndSelf().Any(e => e.Attributes().Any(a => a.Name.Namespace == Ns));

    /// <summary>
    /// Removes the elements whose conditions fail. A malformed condition is reported to <paramref name="error"/> and the element is
    /// kept. The root element is never removed; if its own condition fails it keeps only <c>targetNamespace</c>,
    /// <c>vc:minVersion</c> and <c>vc:maxVersion</c> and loses its children (§4.2.2).
    /// </summary>
    public static void Apply(XElement root, XsdVersion version, Action<XElement, string> error)
    {
        if (!Uses(root))
        {
            return;
        }

        decimal v = version == XsdVersion.Xsd11 ? 1.1m : 1.0m;
        if (!Holds(root, version, v, error))
        {
            foreach (XAttribute attribute in root.Attributes().ToList())
            {
                if (attribute.Name != "targetNamespace" && attribute.Name != Ns + "minVersion" && attribute.Name != Ns + "maxVersion" && !attribute.IsNamespaceDeclaration)
                {
                    attribute.Remove();
                }
            }

            root.RemoveNodes();
            return;
        }

        Prune(root, version, v, error);
    }

    private static void Prune(XElement parent, XsdVersion version, decimal v, Action<XElement, string> error)
    {
        foreach (XElement child in parent.Elements().ToList())
        {
            if (!Holds(child, version, v, error))
            {
                child.Remove();
            }
            else
            {
                Prune(child, version, v, error);
            }
        }
    }

    private static bool Holds(XElement element, XsdVersion version, decimal v, Action<XElement, string> error)
    {
        bool keep = true;
        foreach (XAttribute attribute in element.Attributes().Where(a => a.Name.Namespace == Ns).ToList())
        {
            switch (attribute.Name.LocalName)
            {
                case "minVersion":
                    if (!TryDecimal(attribute.Value, out decimal min))
                    {
                        error(element, "vc:minVersion must be an xs:decimal.");
                    }
                    else if (v < min)
                    {
                        keep = false;
                    }

                    break;
                case "maxVersion":
                    if (!TryDecimal(attribute.Value, out decimal max))
                    {
                        error(element, "vc:maxVersion must be an xs:decimal.");
                    }
                    else if (v >= max)
                    {
                        keep = false;
                    }

                    break;
                case "typeAvailable":
                    keep &= AllKnown(element, attribute, error, name => TypeKnown(name, version)) ?? true;
                    break;
                case "typeUnavailable":
                    keep &= !(AllKnown(element, attribute, error, name => TypeKnown(name, version)) ?? false);
                    break;
                case "facetAvailable":
                    keep &= AllKnown(element, attribute, error, name => FacetKnown(name, version)) ?? true;
                    break;
                case "facetUnavailable":
                    keep &= !(AllKnown(element, attribute, error, name => FacetKnown(name, version)) ?? false);
                    break;
            }
        }

        return keep;
    }

    /// <summary>
    /// Whether every name in the list is known to the processor (true for an empty list), or null if the list is malformed, which is
    /// reported and leaves the element in place (§4.2.2: <c>typeAvailable</c> and <c>facetAvailable</c> ignore an element when a name
    /// is unknown, <c>typeUnavailable</c> and <c>facetUnavailable</c> when every name is known).
    /// </summary>
    private static bool? AllKnown(XElement element, XAttribute attribute, Action<XElement, string> error, Func<XName, bool> known)
    {
        var names = new List<XName>();
        foreach (string token in attribute.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = token.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : token.Substring(0, colon);
            string local = colon < 0 ? token : token.Substring(colon + 1);
            string? ns = colon < 0 ? element.GetDefaultNamespace().NamespaceName : element.GetNamespaceOfPrefix(prefix)?.NamespaceName;
            if (!IsNCName(local) || (colon >= 0 && !IsNCName(prefix)) || ns is null)
            {
                error(element, "vc:" + attribute.Name.LocalName + " must be a list of QNames in scope; '" + token + "' is not.");
                return null;
            }

            names.Add(XName.Get(local, ns));
        }

        return names.All(known);
    }
    private static bool TypeKnown(XName name, XsdVersion version) =>
        name.Namespace == Xs
        && ((BuiltInSimpleTypes.TryGet(name.LocalName, version, out _) && !(version == XsdVersion.Xsd10 && name.LocalName == "precisionDecimal"))
            || BuiltInSimpleTypes.IsComplexBuiltIn(name.LocalName));

    private static bool FacetKnown(XName name, XsdVersion version) =>
        name.Namespace == Xs
        && (Array.IndexOf(Facets10, name.LocalName) >= 0 || (version == XsdVersion.Xsd11 && Array.IndexOf(Facets11, name.LocalName) >= 0));

    private static bool TryDecimal(string text, out decimal value)
    {
        string trimmed = text.Trim(' ', '\t', '\r', '\n');
        value = 0m;
        if (trimmed.Length == 0)
        {
            return false;
        }

        int i = trimmed[0] is '+' or '-' ? 1 : 0;
        int digits = 0;
        bool dot = false;
        for (; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c == '.' && !dot)
            {
                dot = true;
            }
            else if (c is >= '0' and <= '9')
            {
                digits++;
            }
            else
            {
                return false;
            }
        }

        return digits > 0 && decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsNCName(string value)
    {
        try
        {
            XmlConvert.VerifyNCName(value);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
