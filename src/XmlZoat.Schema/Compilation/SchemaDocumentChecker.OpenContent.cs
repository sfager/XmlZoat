using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

/// <summary><c>xs:openContent</c> and <c>xs:defaultOpenContent</c> (XSD 1.1 Part 1 §3.4.2, §3.4.6).</summary>
internal sealed partial class SchemaDocumentChecker
{
    /// <summary>Reads an <c>xs:openContent</c> or <c>xs:defaultOpenContent</c>; null when the mode is <c>none</c> or on error.</summary>
    private OpenContent? ParseOpenContent(XElement element, bool isDefault)
    {
        var allowed = new List<string> { "id", "mode" };
        if (isDefault)
        {
            allowed.Add("appliesToEmpty");
        }

        CheckAttributes(element, allowed);
        CheckId(element);
        string mode = ((string?)element.Attribute("mode") ?? "interleave").Trim();
        if (mode is not ("interleave" or "suffix" or "none") || (isDefault && mode == "none"))
        {
            Error(element, "s4s-att-invalid-value", "'" + mode + "' is not a valid mode here.");
            return null;
        }

        if (isDefault && element.Attribute("appliesToEmpty") is { } applies && !TryParseBoolean(applies.Value, out _))
        {
            Error(element, "s4s-att-invalid-value", "'" + applies.Value + "' is not a boolean.");
        }

        XElement? any = null;
        bool first = true;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "any" && any is null)
            {
                any = child;
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:" + element.Name.LocalName + ".");
            }

            first = false;
        }

        if (mode == "none")
        {
            if (any is not null)
            {
                Error(any, "s4s-elt-invalid-content", "xs:openContent with mode none has no wildcard.");
            }

            return null;
        }

        if (any is null)
        {
            Error(element, "s4s-elt-must-match", "xs:" + element.Name.LocalName + " needs an xs:any.");
            return null;
        }

        if (any.Attribute("minOccurs") is not null || any.Attribute("maxOccurs") is not null)
        {
            Error(any, "s4s-att-not-allowed", "The wildcard of an open content has no minOccurs or maxOccurs.");
        }

        Wildcard? wildcard = ParseWildcard(any, isElement: true);
        return wildcard is null ? null : new OpenContent(mode == "suffix" ? OpenContentMode.Suffix : OpenContentMode.Interleave, wildcard);
    }

    /// <summary>The open content a type's explicit <c>xs:openContent</c> or the schema default gives it (§3.4.2.2 {open content}).</summary>
    private OpenContent? EffectiveOpenContent(XElement scope, XElement? explicitElement, ComplexTypeDefinition type)
    {
        if (explicitElement is not null)
        {
            return ParseOpenContent(explicitElement, isDefault: false);
        }

        DocContext ctx = DefaultsContext(scope);
        return ctx.DefaultOpen is not null && (type.Content != ContentKind.Empty || ctx.DefaultOpenAppliesToEmpty) ? ctx.DefaultOpen : null;
    }

    /// <summary>An extension's open content is the union of its base's and its own (§3.4.2.3.3).</summary>
    private static OpenContent? ExtendOpenContent(OpenContent? own, OpenContent? baseOpen)
    {
        if (own is null || baseOpen is null)
        {
            return own ?? baseOpen;
        }

        OpenContentMode mode = own.Mode == OpenContentMode.Interleave || baseOpen.Mode == OpenContentMode.Interleave ? OpenContentMode.Interleave : OpenContentMode.Suffix;
        return new OpenContent(mode, own.Wildcard.Union(baseOpen.Wildcard));
    }

    /// <summary>A restriction's open content must be within its base's (§3.4.6.3 "Particle Valid (Restriction)", open content clause).</summary>
    private void CheckOpenContentRestriction(XElement at, OpenContent? derived, OpenContent? baseOpen, ContentKind derivedContent)
    {
        if (derived is null)
        {
            return;
        }

        if (baseOpen is null)
        {
            // Open content on a type whose base has none is decided with the content models (CheckContentRestriction): it may be harmless, as when the base's own wildcard covers it.
            return;
        }

        if (baseOpen.Mode == OpenContentMode.Suffix && derived.Mode == OpenContentMode.Interleave && derivedContent != ContentKind.Empty)
        {
            Error(at, "derivation-ok-restriction.5.4.2", "A restriction of suffix open content cannot interleave.");
        }
        else if (!derived.Wildcard.IsSubsetOf(baseOpen.Wildcard))
        {
            Error(at, "derivation-ok-restriction.5.4.2", "The open content wildcard of a restriction must be a subset of its base's.");
        }
    }

    /// <summary>An extension keeps what its base's open content allows (§3.4.6.2 clause 1.4.3.2.3).</summary>
    private void CheckOpenContentExtension(XElement at, OpenContent? derived, OpenContent? baseOpen)
    {
        if (baseOpen is null)
        {
            return;
        }

        if (derived is not null && baseOpen.Mode == OpenContentMode.Interleave && derived.Mode == OpenContentMode.Suffix)
        {
            Error(at, "cos-ct-extends.1.4.3.2.2.3", "An extension of interleaved open content cannot be suffix only.");
        }
    }

    /// <summary>The document whose <c>defaultOpenContent</c> a component sees: for an override's replacement, the overridden document's (§4.2.5).</summary>
    private readonly Dictionary<XElement, DocContext> _overrideContext = new();

    private DocContext DefaultsContext(XElement scope)
    {
        for (XElement? e = scope; e is not null; e = e.Parent)
        {
            if (_overrideContext.TryGetValue(e, out DocContext? overridden))
            {
                return overridden;
            }
        }

        return Ctx(scope);
    }
}
