using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Regex;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat.Schema.Compilation;

/// <summary>
/// Checks one schema document: the schema-for-schemas structure of the constructs this slice models, and the
/// schema component constraints of simple type definitions (XSD 1.1 Part 1 §3.16.6, Part 2 §3 and §4.3; XSD 1.0 Part 1 §3.14.6, Part 2 §4.1.5).
/// </summary>
internal sealed class SchemaDocumentChecker
{
    private const string Xs = "http://www.w3.org/2001/XMLSchema";
    private static readonly XNamespace XsNs = Xs;
    private static readonly XNamespace VersioningNs = "http://www.w3.org/2007/XMLSchema-versioning";
    private static readonly Regex IntegerLexical = new("^[+-]?[0-9]+$", RegexOptions.CultureInvariant);

    private readonly XsdVersion _version;
    private readonly List<string> _errors = new();
    private readonly List<string> _unsupported = new();
    private readonly Dictionary<string, XElement> _typeIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, SimpleTypeDefinition?> _built = new();
    private readonly HashSet<XElement> _inProgress = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _importedNamespaces = new(StringComparer.Ordinal);
    private string _targetNamespace = string.Empty;
    private string _finalDefault = string.Empty;

    /// <summary>Whether the document includes, redefines, overrides or imports another, which may declare what a reference names.</summary>
    private bool _hasOtherSources;

    private bool _usesConditionalInclusion;

    /// <summary>The components instance validation needs; complete only when the schema is valid and fully supported.</summary>
    public CompiledSchema Schema { get; } = new();

    private readonly HashSet<string> _notationNames = new(StringComparer.Ordinal);

    public SchemaDocumentChecker(XsdVersion version)
    {
        _version = version;
    }

    private bool Is11 => _version == XsdVersion.Xsd11;

    private enum Resolution
    {
        Found,
        Complex,
        Failed,
        Unsupported,
    }

    public SchemaCheckResult Check(XDocument document)
    {
        XElement? root = document.Root;
        if (root is null || root.Name != XsNs + "schema")
        {
            Error("src-schema-root", "The document element is not xs:schema.");
        }
        else
        {
            CheckSchema(root);
        }

        SchemaCheckOutcome outcome = _usesConditionalInclusion ? SchemaCheckOutcome.NotSupported : _errors.Count > 0 ? SchemaCheckOutcome.Invalid : _unsupported.Count > 0 ? SchemaCheckOutcome.NotSupported : SchemaCheckOutcome.Valid;
        return new SchemaCheckResult(outcome, _errors, _unsupported, outcome == SchemaCheckOutcome.Valid ? Schema : null);
    }

    private void Error(string code, string message) => _errors.Add(code + ": " + message);

    private void Error(XElement at, string code, string message) => _errors.Add(code + ": " + message + " (line " + ((IXmlLineInfo)at).LineNumber.ToString(CultureInfo.InvariantCulture) + ")");

    private void NotSupported(string what) => _unsupported.Add(what);

    // ------------------------------------------------------------------------------------------------------------
    // The schema element and its top-level components
    // ------------------------------------------------------------------------------------------------------------

    private void CheckSchema(XElement schema)
    {
        var allowed = new List<string> { "attributeFormDefault", "blockDefault", "elementFormDefault", "finalDefault", "id", "targetNamespace", "version" };
        if (Is11)
        {
            allowed.Add("defaultAttributes");
            allowed.Add("xpathDefaultNamespace");
        }

        CheckAttributes(schema, allowed);
        CheckId(schema);
        _targetNamespace = (string?)schema.Attribute("targetNamespace") ?? string.Empty;
        if (schema.Attribute("targetNamespace") is not null && _targetNamespace.Length == 0)
        {
            Error(schema, "s4s-att-invalid-value", "targetNamespace must not be the empty string.");
        }

        CheckEnumAttribute(schema, "attributeFormDefault", "qualified", "unqualified");
        CheckEnumAttribute(schema, "elementFormDefault", "qualified", "unqualified");
        CheckDerivationTokens(schema, "blockDefault", "extension", "restriction", "substitution");
        CheckDerivationTokens(schema, "finalDefault", "extension", "restriction", "list", "union");
        _finalDefault = (string?)schema.Attribute("finalDefault") ?? string.Empty;

        // Pass 1: index every top-level component, whatever its kind, so that references to components this slice
        // does not model resolve to "known but unsupported" and never to a false "undeclared" error.
        _hasOtherSources = schema.Elements().Any(e => e.Name.Namespace == XsNs && e.Name.LocalName is "include" or "import" or "redefine" or "override");
        if (schema.DescendantsAndSelf().Any(e => e.Attributes().Any(a => a.Name.Namespace == VersioningNs)))
        {
            // Conditional inclusion removes elements before the schema is read, so errors in the unfiltered text mean nothing.
            _usesConditionalInclusion = true;
            NotSupported("conditional inclusion with vc: attributes (Phase 7, slice 7)");
        }

        foreach (XElement e in schema.DescendantsAndSelf())
        {
            if (e.Name.Namespace != XsNs || e.Name.LocalName is "appinfo" or "documentation" || e.Ancestors(XsNs + "annotation").Any())
            {
                continue;
            }

            if (e.Nodes().OfType<XText>().Any(t => t.Value.Trim().Length > 0))
            {
                Error(e, "s4s-elt-character", "xs:" + e.Name.LocalName + " must not contain character data.");
            }
        }

        var topLevel = new List<XElement>();
        var symbols = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        bool seenComponent = false;
        foreach (XElement child in schema.Elements())
        {
            if (child.Name.Namespace != XsNs)
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected element " + child.Name + " in xs:schema.");
                continue;
            }

            string kind = child.Name.LocalName;
            switch (kind)
            {
                case "include":
                case "redefine":
                case "override":
                    if (seenComponent)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:" + kind + " must come before the components.");
                    }

                    if (kind == "override" && !Is11)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:override is XSD 1.1 only.");
                    }

                    NotSupported("xs:" + kind + " (Phase 7, slice 6)");
                    break;
                case "import":
                    if (seenComponent)
                    {
                        Error(child, "s4s-elt-invalid-content", "xs:import must come before the components.");
                    }

                    _importedNamespaces.Add((string?)child.Attribute("namespace") ?? string.Empty);
                    NotSupported("xs:import (Phase 7, slice 6)");
                    break;
                case "annotation":
                    CheckAnnotation(child);
                    break;
                case "simpleType":
                case "complexType":
                case "element":
                case "attribute":
                case "group":
                case "attributeGroup":
                case "notation":
                    seenComponent = true;
                    topLevel.Add(child);
                    IndexComponent(child, symbols);
                    break;
                case "defaultOpenContent" when Is11:
                    NotSupported("xs:defaultOpenContent (Phase 7, slice 7)");
                    break;
                default:
                    Error(child, "s4s-elt-invalid-content", "xs:" + kind + " is not allowed in xs:schema.");
                    break;
            }
        }

        // Pass 2: check the components.
        foreach (XElement component in topLevel)
        {
            switch (component.Name.LocalName)
            {
                case "simpleType":
                    BuildGlobalSimpleType(component);
                    break;
                case "element":
                    CheckElementDeclaration(component);
                    break;
                case "attribute":
                    CheckAttributeDeclaration(component);
                    break;
                case "notation":
                    CheckNotation(component);
                    break;
                default:
                    NotSupported("xs:" + component.Name.LocalName + " (Phase 7, slice 4)");
                    break;
            }
        }
    }

    private void IndexComponent(XElement component, Dictionary<string, HashSet<string>> symbols)
    {
        string? name = (string?)component.Attribute("name");
        string kind = component.Name.LocalName;
        if (name is null)
        {
            Error(component, "s4s-att-must-appear", "xs:" + kind + " needs a name.");
            return;
        }

        name = name.Trim();
        if (!IsNCName(name))
        {
            Error(component, "s4s-att-invalid-value", "'" + name + "' is not an NCName.");
            return;
        }

        // Simple and complex types share one symbol space.
        string space = kind is "simpleType" or "complexType" ? "type" : kind;
        if (!symbols.TryGetValue(space, out HashSet<string>? names))
        {
            symbols[space] = names = new HashSet<string>(StringComparer.Ordinal);
        }

        if (!names.Add(name))
        {
            Error(component, "sch-props-correct.2", "Two " + space + " components are named '" + name + "'.");
            return;
        }

        if (space == "notation")
        {
            _notationNames.Add(name);
        }

        if (space == "type")
        {
            _typeIndex[name] = component;
        }
    }

    private void CheckNotation(XElement notation)
    {
        CheckAttributes(notation, "id", "name", "public", "system");
        CheckId(notation);
        CheckAnnotationOnly(notation);
        if (notation.Attribute("public") is null && notation.Attribute("system") is null)
        {
            Error(notation, "src-notation", "A notation needs a public or system identifier.");
        }
    }

    private void CheckElementDeclaration(XElement element)
    {
        bool onlyHandled = true;
        foreach (XAttribute a in element.Attributes().Where(a => a.Name.Namespace == XNamespace.None && !a.IsNamespaceDeclaration))
        {
            switch (a.Name.LocalName)
            {
                case "id":
                case "name":
                case "type":
                    break;
                case "nillable":
                case "abstract":
                case "block":
                case "final":
                case "substitutionGroup":
                case "default":
                case "fixed":
                    onlyHandled = false;
                    break;
                default:
                    Error(element, "s4s-att-not-allowed", "Attribute '" + a.Name.LocalName + "' is not allowed on a top-level xs:element.");
                    break;
            }
        }

        CheckId(element);
        XElement? local = null;
        bool seenOther = false;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && !child.ElementsBeforeSelf().Any())
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "simpleType" && local is null && !seenOther)
            {
                local = child;
            }
            else if (child.Name == XsNs + "annotation")
            {
                Error(child, "s4s-elt-invalid-content", "xs:annotation may only be the first child of xs:element.");
            }
            else
            {
                seenOther = true;
                onlyHandled = false;
            }
        }

        SimpleTypeDefinition? declaredType = null;
        string? typeAttribute = (string?)element.Attribute("type");
        if (typeAttribute is not null)
        {
            if (local is not null || element.Elements(XsNs + "complexType").Any())
            {
                Error(element, "src-element.3", "An element has a type attribute and a type child.");
            }

            ResolveSimpleOrComplex(element, typeAttribute, "type", out declaredType, allowMissing: true);
        }

        if (local is not null)
        {
            declaredType = BuildLocalSimpleType(local);
        }

        if (!onlyHandled)
        {
            NotSupported("xs:element features beyond name, type and a simple type child (Phase 7, slice 4)");
        }

        string elementName = ((string?)element.Attribute("name") ?? string.Empty).Trim();
        if (elementName.Length > 0)
        {
            Schema.Add(new ElementDeclaration(elementName, _targetNamespace, declaredType, onlyHandled && declaredType is not null));
        }
    }

    private void CheckAttributeDeclaration(XElement attribute)
    {
        bool onlyHandled = true;
        foreach (XAttribute a in attribute.Attributes().Where(a => a.Name.Namespace == XNamespace.None && !a.IsNamespaceDeclaration))
        {
            switch (a.Name.LocalName)
            {
                case "id":
                case "name":
                case "type":
                    break;
                case "default":
                case "fixed":
                    onlyHandled = false;
                    break;
                case "inheritable" when Is11:
                    break;
                default:
                    Error(attribute, "s4s-att-not-allowed", "Attribute '" + a.Name.LocalName + "' is not allowed on a top-level xs:attribute.");
                    break;
            }
        }

        CheckId(attribute);
        if (_targetNamespace == "http://www.w3.org/2001/XMLSchema-instance")
        {
            Error(attribute, "no-xsi", "An attribute declaration must not be in the xsi namespace.");
        }

        string name = ((string?)attribute.Attribute("name") ?? string.Empty).Trim();
        if (name == "xmlns")
        {
            Error(attribute, "no-xmlns", "An attribute must not be named 'xmlns'.");
        }

        XElement? local = null;
        foreach (XElement child in attribute.Elements())
        {
            if (child.Name == XsNs + "annotation" && !child.ElementsBeforeSelf().Any())
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "simpleType" && local is null)
            {
                local = child;
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:attribute.");
            }
        }

        string? typeAttribute = (string?)attribute.Attribute("type");
        if (typeAttribute is not null)
        {
            if (local is not null)
            {
                Error(attribute, "src-attribute.4", "An attribute has a type attribute and a simpleType child.");
            }

            Resolution typeResolution = Resolve(attribute, typeAttribute, out SimpleTypeDefinition? attributeType, allowMissing: true);
            RejectDirectNotation(attribute, attributeType);
            if (typeResolution == Resolution.Complex)
            {
                Error(attribute, "src-resolve", "The type of an attribute must be a simple type.");
            }
        }

        if (local is not null)
        {
            BuildLocalSimpleType(local);
        }

        if (!onlyHandled)
        {
            NotSupported("xs:attribute default and fixed values (Phase 7, slice 3)");
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Simple type definitions
    // ------------------------------------------------------------------------------------------------------------

    private SimpleTypeDefinition? BuildGlobalSimpleType(XElement element) => BuildSimpleType(element, isTopLevel: true);

    private SimpleTypeDefinition? BuildLocalSimpleType(XElement element) => BuildSimpleType(element, isTopLevel: false);

    private SimpleTypeDefinition? BuildSimpleType(XElement element, bool isTopLevel)
    {
        if (_built.TryGetValue(element, out SimpleTypeDefinition? done))
        {
            return done;
        }

        if (!_inProgress.Add(element))
        {
            Error(element, "st-props-correct.2", "Simple type '" + ((string?)element.Attribute("name") ?? "(anonymous)") + "' is defined in terms of itself.");
            return null;
        }

        SimpleTypeDefinition? result;
        try
        {
            result = BuildSimpleTypeCore(element, isTopLevel);
        }
        finally
        {
            _inProgress.Remove(element);
        }

        _built[element] = result;
        return result;
    }

    private SimpleTypeDefinition? BuildSimpleTypeCore(XElement element, bool isTopLevel)
    {
        CheckAttributes(element, isTopLevel ? new[] { "id", "name", "final" } : new[] { "id" });
        CheckId(element);
        string? name = null;
        if (isTopLevel)
        {
            name = ((string?)element.Attribute("name") ?? string.Empty).Trim();
        }
        else if (element.Attribute("name") is not null)
        {
            Error(element, "src-simple-type.3", "A local simple type must not have a name.");
        }

        DerivationSet final = DerivationSet.None;
        if (isTopLevel)
        {
            if (element.Attribute("final") is not null)
            {
                final = CheckDerivationTokens(element, "final", "restriction", "list", "union", "extension") ?? DerivationSet.None;
            }
            else if (_finalDefault.Length > 0)
            {
                final = ParseDerivationTokens(_finalDefault, out _) & ~DerivationSet.Extension;
            }
        }

        XElement? derivation = null;
        bool first = true;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "restriction" || child.Name == XsNs + "list" || child.Name == XsNs + "union")
            {
                if (derivation is not null)
                {
                    Error(child, "s4s-elt-invalid-content", "A simple type has one derivation.");
                }
                else
                {
                    derivation = child;
                }
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:simpleType.");
            }

            first = false;
        }

        if (derivation is null)
        {
            Error(element, "s4s-elt-must-match", "xs:simpleType needs a restriction, list or union.");
            return null;
        }

        string? targetNamespace = isTopLevel ? _targetNamespace : null;
        SimpleTypeDefinition? def = derivation.Name.LocalName switch
        {
            "restriction" => BuildRestriction(derivation, name, targetNamespace),
            "list" => BuildList(derivation, name, targetNamespace),
            _ => BuildUnion(derivation, name, targetNamespace),
        };
        if (def is not null)
        {
            def.Final = final;
        }

        return def;
    }

    private SimpleTypeDefinition? BuildRestriction(XElement restriction, string? name, string? targetNamespace)
    {
        CheckAttributes(restriction, "id", "base");
        CheckId(restriction);
        string? baseText = (string?)restriction.Attribute("base");
        XElement? inner = null;
        var facetElements = new List<XElement>();
        bool first = true;
        foreach (XElement child in restriction.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "simpleType" && inner is null && facetElements.Count == 0)
            {
                inner = child;
            }
            else if (child.Name.Namespace == XsNs && IsFacetName(child.Name.LocalName))
            {
                facetElements.Add(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:restriction.");
            }

            first = false;
        }

        if (baseText is not null && inner is not null)
        {
            Error(restriction, "src-simple-type.2", "xs:restriction has both a base attribute and a simpleType child.");
        }
        else if (baseText is null && inner is null)
        {
            Error(restriction, "src-simple-type.2", "xs:restriction needs a base attribute or a simpleType child.");
            return null;
        }

        SimpleTypeDefinition? baseDef;
        if (baseText is not null)
        {
            Resolution r = Resolve(restriction, baseText, out baseDef);
            if (r == Resolution.Complex)
            {
                Error(restriction, "cos-st-restricts.1", "The base type of a simple type restriction must be a simple type.");
            }

            if (baseDef is null)
            {
                return null;
            }
        }
        else
        {
            baseDef = BuildLocalSimpleType(inner!);
            if (baseDef is null)
            {
                return null;
            }
        }

        if (baseDef.Variety == TypeVariety.AnySimple || (baseDef.IsBuiltIn && baseDef.BuiltIn!.Code is TypeCodes.AnyAtomicType or TypeCodes.Error))
        {
            NotSupported("restriction of " + baseDef.DisplayName);
            return null;
        }

        if ((baseDef.Final & DerivationSet.Restriction) != 0)
        {
            Error(restriction, "st-props-correct.3", "The base type " + baseDef.DisplayName + " is final for restriction.");
        }

        SimpleTypeDefinition def = baseDef.Variety switch
        {
            TypeVariety.List => SimpleTypeDefinition.List(name, targetNamespace, baseDef, baseDef.ItemType!),
            TypeVariety.Union => SimpleTypeDefinition.Union(name, targetNamespace, baseDef, baseDef.MemberTypes),
            _ => SimpleTypeDefinition.Atomic(name, targetNamespace, baseDef),
        };
        new FacetChecker(this, def, baseDef).Apply(facetElements, restriction);
        CheckNotationDerivation(def, restriction);
        return def;
    }

    private SimpleTypeDefinition? BuildList(XElement list, string? name, string? targetNamespace)
    {
        CheckAttributes(list, "id", "itemType");
        CheckId(list);
        string? itemText = (string?)list.Attribute("itemType");
        XElement? inner = null;
        bool first = true;
        foreach (XElement child in list.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "simpleType" && inner is null)
            {
                inner = child;
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:list.");
            }

            first = false;
        }

        if (itemText is not null && inner is not null)
        {
            Error(list, "src-simple-type.3", "xs:list has both an itemType attribute and a simpleType child.");
        }
        else if (itemText is null && inner is null)
        {
            Error(list, "src-simple-type.3", "xs:list needs an itemType attribute or a simpleType child.");
            return null;
        }

        SimpleTypeDefinition? item;
        if (itemText is not null)
        {
            Resolution r = Resolve(list, itemText, out item, allowMissing: !Is11);
            if (r == Resolution.Complex)
            {
                Error(list, "cos-st-restricts.2.1", "The item type of a list must be a simple type.");
            }
        }
        else
        {
            item = BuildLocalSimpleType(inner!);
        }

        if (item is null)
        {
            return null;
        }

        RejectDirectNotation(list, item);
        if (item.Variety == TypeVariety.AnySimple)
        {
            Error(list, "cos-st-restricts.2.1", "The item type of a list must not be xs:anySimpleType.");
        }
        else if (item.Variety == TypeVariety.List || (item.Variety == TypeVariety.Union && ContainsList(item)))
        {
            Error(list, "cos-st-restricts.2.1", "The item type of a list must not be, or contain, a list type.");
        }

        if ((item.Final & DerivationSet.List) != 0)
        {
            Error(list, "cos-st-restricts.2.3", "The item type " + item.DisplayName + " is final for list.");
        }

        return SimpleTypeDefinition.List(name, targetNamespace, BuiltInSimpleTypes.AnySimpleType, item);
    }

    private SimpleTypeDefinition? BuildUnion(XElement union, string? name, string? targetNamespace)
    {
        CheckAttributes(union, "id", "memberTypes");
        CheckId(union);
        var members = new List<SimpleTypeDefinition>();
        bool failed = false;
        int declared = 0;
        string? memberText = (string?)union.Attribute("memberTypes");
        if (memberText is not null)
        {
            foreach (string token in memberText.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                declared++;
                Resolution r = Resolve(union, token, out SimpleTypeDefinition? member);
                if (r == Resolution.Complex)
                {
                    Error(union, "cos-st-restricts.3.1", "A member type of a union must be a simple type.");
                }

                if (member is null)
                {
                    failed = true;
                }
                else
                {
                    members.Add(member);
                }
            }
        }

        bool first = true;
        foreach (XElement child in union.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "simpleType")
            {
                declared++;
                SimpleTypeDefinition? member = BuildLocalSimpleType(child);
                if (member is null)
                {
                    failed = true;
                }
                else
                {
                    members.Add(member);
                }
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:union.");
            }

            first = false;
        }

        if (declared == 0)
        {
            Error(union, "src-union-memberTypes-or-simpleTypes", "xs:union needs memberTypes or simpleType children.");
            return null;
        }

        if (failed)
        {
            return null;
        }

        foreach (SimpleTypeDefinition member in members)
        {
            if ((member.Final & DerivationSet.Union) != 0)
            {
                Error(union, "cos-st-restricts.3.3", "The member type " + member.DisplayName + " is final for union.");
            }
        }

        return SimpleTypeDefinition.Union(name, targetNamespace, BuiltInSimpleTypes.AnySimpleType, members);
    }

    private static bool ContainsList(SimpleTypeDefinition union)
    {
        foreach (SimpleTypeDefinition member in union.MemberTypes)
        {
            if (member.Variety == TypeVariety.List || (member.Variety == TypeVariety.Union && ContainsList(member)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFacetName(string local) => local is "length" or "minLength" or "maxLength" or "pattern" or "enumeration" or "whiteSpace"
        or "maxInclusive" or "maxExclusive" or "minInclusive" or "minExclusive" or "totalDigits" or "fractionDigits" or "assertion" or "explicitTimezone";

    // ------------------------------------------------------------------------------------------------------------
    // Resolving QName references
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>xs:NOTATION cannot be used directly; only types derived from it with an enumeration can (XSD 1.1 Part 2 §3.3.19).</summary>
    private void RejectDirectNotation(XElement scope, SimpleTypeDefinition? type)
    {
        if (type is { IsBuiltIn: true } && type.BuiltIn!.Code == TypeCodes.Notation)
        {
            Error(scope, "cos-nt-notation", "xs:NOTATION must not be used directly; derive a type from it with an enumeration.");
        }
    }

    /// <summary>An enumeration value of a NOTATION type must be the QName of a declared notation (XSD 1.1 Part 2 §3.3.19).</summary>
    private void CheckNotationValue(XElement facet, string value)
    {
        string qname = value.Trim();
        int colon = qname.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : qname.Substring(0, colon);
        string local = colon < 0 ? qname : qname.Substring(colon + 1);
        string? ns = colon < 0 ? facet.GetDefaultNamespace().NamespaceName : facet.GetNamespaceOfPrefix(prefix)?.NamespaceName;
        if (!IsNCName(local) || (colon >= 0 && !IsNCName(prefix)) || ns is null)
        {
            Error(facet, "cos-valid-notation", "'" + qname + "' is not a QName in scope.");
        }
        else if (_hasOtherSources)
        {
            NotSupported("notation declared in another document (Phase 7, slice 6)");
        }
        else if (ns != _targetNamespace || !_notationNames.Contains(local))
        {
            Error(facet, "cos-valid-notation", "'" + qname + "' is not a declared notation.");
        }
    }

    private void CheckNotationDerivation(SimpleTypeDefinition def, XElement at)
    {
        if (def.Variety != TypeVariety.Atomic || def.Primitive?.BuiltIn?.Code != TypeCodes.Notation)
        {
            return;
        }

        for (SimpleTypeDefinition? t = def; t is not null; t = t.BaseType)
        {
            if (t.Facets.Enumeration.Count > 0)
            {
                return;
            }
        }

        Error(at, "enumeration-required-notation", "A type derived from xs:NOTATION needs an enumeration facet.");
    }

    private Resolution ResolveSimpleOrComplex(XElement scope, string text, string attributeName, out SimpleTypeDefinition? resolved, bool allowMissing = false)
    {
        Resolution r = Resolve(scope, text, out resolved, allowMissing);
        RejectDirectNotation(scope, resolved);
        if (r == Resolution.Complex)
        {
            NotSupported("complex type reference in " + attributeName + " (Phase 7, slice 4)");
        }

        return r;
    }

    private Resolution Resolve(XElement scope, string text, out SimpleTypeDefinition? type, bool allowMissing = false)
    {
        type = null;
        string qname = text.Trim();
        string prefix = string.Empty;
        string local = qname;
        int colon = qname.IndexOf(':');
        if (colon >= 0)
        {
            prefix = qname.Substring(0, colon);
            local = qname.Substring(colon + 1);
        }

        if (!IsNCName(local) || (colon >= 0 && !IsNCName(prefix)))
        {
            Error(scope, "s4s-att-invalid-value", "'" + qname + "' is not a QName.");
            return Resolution.Failed;
        }

        string? ns;
        if (colon >= 0)
        {
            ns = scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
            if (ns is null)
            {
                Error(scope, "src-resolve", "The prefix '" + prefix + "' of '" + qname + "' is not bound.");
                return Resolution.Failed;
            }
        }
        else
        {
            ns = scope.GetDefaultNamespace().NamespaceName;
        }

        if (ns == Xs)
        {
            if (BuiltInSimpleTypes.TryGet(local, _version, out type))
            {
                return Resolution.Found;
            }

            if (BuiltInSimpleTypes.IsComplexBuiltIn(local))
            {
                return Resolution.Complex;
            }

            Error(scope, "src-resolve", "xs:" + local + " is not a built-in type.");
            return Resolution.Failed;
        }

        if (ns == _targetNamespace)
        {
            if (!_typeIndex.TryGetValue(local, out XElement? declaration))
            {
                if (_hasOtherSources)
                {
                    NotSupported("reference to a type that an included, redefined or imported document may declare (Phase 7, slice 6)");
                    return Resolution.Unsupported;
                }

                if (!allowMissing)
                {
                    Error(scope, "src-resolve", "No type named '" + local + "' is declared.");
                }

                return Resolution.Failed;
            }

            if (declaration.Name == XsNs + "complexType")
            {
                return Resolution.Complex;
            }

            type = BuildGlobalSimpleType(declaration);
            return type is null ? Resolution.Failed : Resolution.Found;
        }

        if (_importedNamespaces.Contains(ns) || _hasOtherSources)
        {
            NotSupported("reference into the imported namespace '" + ns + "' (Phase 7, slice 6)");
            return Resolution.Unsupported;
        }

        if (!allowMissing)
        {
            Error(scope, "src-resolve", "The namespace '" + ns + "' of '" + qname + "' is neither the target namespace nor imported.");
        }

        return Resolution.Failed;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Schema-document structure helpers
    // ------------------------------------------------------------------------------------------------------------

    private void CheckAttributes(XElement element, params string[] allowed) => CheckAttributes(element, (IReadOnlyCollection<string>)allowed);

    private void CheckAttributes(XElement element, IReadOnlyCollection<string> allowed)
    {
        foreach (XAttribute a in element.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                continue;
            }

            if (a.Name.Namespace == XNamespace.None)
            {
                if (!allowed.Contains(a.Name.LocalName))
                {
                    Error(element, "s4s-att-not-allowed", "Attribute '" + a.Name.LocalName + "' is not allowed on xs:" + element.Name.LocalName + ".");
                }
            }
            else if (a.Name.Namespace == XsNs)
            {
                Error(element, "s4s-att-not-allowed", "Attribute '" + a.Name + "' is not allowed.");
            }
        }
    }

    private void CheckId(XElement element)
    {
        string? id = (string?)element.Attribute("id");
        if (id is null)
        {
            return;
        }

        id = id.Trim();
        if (!IsNCName(id))
        {
            Error(element, "s4s-att-invalid-value", "The id '" + id + "' is not an NCName.");
        }
        else if (!_ids.Add(id))
        {
            Error(element, "s4s-att-invalid-value", "The id '" + id + "' is not unique in the document.");
        }
    }

    private void CheckEnumAttribute(XElement element, string attribute, params string[] values)
    {
        string? value = (string?)element.Attribute(attribute);
        if (value is not null && Array.IndexOf(values, value.Trim()) < 0)
        {
            Error(element, "s4s-att-invalid-value", "'" + value + "' is not allowed for " + attribute + ".");
        }
    }

    private DerivationSet? CheckDerivationTokens(XElement element, string attribute, params string[] allowedTokens)
    {
        string? value = (string?)element.Attribute(attribute);
        if (value is null)
        {
            return null;
        }

        DerivationSet set = ParseDerivationTokens(value, out string[] tokens);
        foreach (string token in tokens)
        {
            if (token == "#all")
            {
                if (tokens.Length > 1)
                {
                    Error(element, "s4s-att-invalid-value", "#all must be the only token of " + attribute + ".");
                }
            }
            else if (Array.IndexOf(allowedTokens, token) < 0 || (token == "extension" && !Is11 && element.Name.LocalName == "simpleType"))
            {
                Error(element, "s4s-att-invalid-value", "'" + token + "' is not allowed in " + attribute + ".");
            }
        }

        return set;
    }

    private static DerivationSet ParseDerivationTokens(string value, out string[] tokens)
    {
        tokens = value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        DerivationSet set = DerivationSet.None;
        foreach (string token in tokens)
        {
            set |= token switch
            {
                "#all" => DerivationSet.All,
                "restriction" => DerivationSet.Restriction,
                "list" => DerivationSet.List,
                "union" => DerivationSet.Union,
                "extension" => DerivationSet.Extension,
                _ => DerivationSet.None,
            };
        }

        return set;
    }

    private void CheckAnnotation(XElement annotation)
    {
        CheckAttributes(annotation, "id");
        CheckId(annotation);
        foreach (XElement child in annotation.Elements())
        {
            if (child.Name == XsNs + "appinfo" || child.Name == XsNs + "documentation")
            {
                CheckAttributes(child, "source");
                string? lang = (string?)child.Attribute(XNamespace.Xml + "lang");
                if (lang is not null && !Regex.IsMatch(lang, "^[a-zA-Z]{1,8}(-[a-zA-Z0-9]{1,8})*$", RegexOptions.CultureInvariant))
                {
                    Error(child, "s4s-att-invalid-value", "'" + lang + "' is not a valid xml:lang.");
                }
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:annotation.");
            }
        }
    }

    private void CheckAnnotationOnly(XElement element)
    {
        bool first = true;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:" + element.Name.LocalName + ".");
            }

            first = false;
        }
    }

    private static bool IsNCName(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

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

    // ------------------------------------------------------------------------------------------------------------
    // Facets (XSD 1.1 Part 2 §4.3; cos-applicable-facets, derivation-ok-restriction)
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>An inherited facet value and the type that specifies it.</summary>
    private readonly struct Found<TValue>
    {
        public Found(TValue value, SimpleTypeDefinition? owner)
        {
            Value = value;
            Owner = owner;
        }

        public TValue Value { get; }

        public SimpleTypeDefinition? Owner { get; }

        public void Deconstruct(out TValue value, out SimpleTypeDefinition? owner)
        {
            value = Value;
            owner = Owner;
        }
    }

    private sealed class FacetChecker
    {
        private readonly SchemaDocumentChecker _owner;
        private readonly SimpleTypeDefinition _def;
        private readonly SimpleTypeDefinition _base;
        private readonly FacetSet _own;
        private XElement _at = null!;

        public FacetChecker(SchemaDocumentChecker owner, SimpleTypeDefinition def, SimpleTypeDefinition baseDef)
        {
            _owner = owner;
            _def = def;
            _base = baseDef;
            _own = def.Facets;
        }

        private bool Is11 => _owner.Is11;

        public void Apply(List<XElement> elements, XElement restriction)
        {
            _at = restriction;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> applicable = ApplicableFacets();
            foreach (XElement e in elements)
            {
                _at = e;
                string name = e.Name.LocalName;
                if (!Is11 && (name == "assertion" || name == "explicitTimezone"))
                {
                    _owner.Error(e, "s4s-elt-invalid-content", "xs:" + name + " is XSD 1.1 only.");
                    continue;
                }

                if (name == "assertion")
                {
                    _owner.CheckAttributes(e, "id", "test", "xpathDefaultNamespace");
                    _owner.CheckId(e);
                    _own.Assertions++;
                    _owner.NotSupported("xs:assertion facet (Phase 7, slice 7)");
                    if (!applicable.Contains(name))
                    {
                        _owner.Error(e, "cos-applicable-facets", "xs:assertion does not apply here.");
                    }

                    continue;
                }

                bool noFixed = name is "pattern" or "enumeration";
                _owner.CheckAttributes(e, noFixed ? new[] { "id", "value" } : new[] { "id", "value", "fixed" });
                _owner.CheckId(e);
                _owner.CheckAnnotationOnly(e);
                if (e.Attribute("value") is null)
                {
                    _owner.Error(e, "s4s-att-must-appear", "xs:" + name + " needs a value.");
                    continue;
                }

                if (!applicable.Contains(name))
                {
                    _owner.Error(e, "cos-applicable-facets", "The facet " + name + " does not apply to " + _base.DisplayName + ".");
                    continue;
                }

                if (!noFixed && !seen.Add(name))
                {
                    _owner.Error(e, "src-single-facet-value", "The facet " + name + " is specified twice.");
                    continue;
                }

                bool isFixed = false;
                if (e.Attribute("fixed") is { } fixedAttribute)
                {
                    string f = fixedAttribute.Value.Trim();
                    if (f is "true" or "1")
                    {
                        isFixed = true;
                    }
                    else if (f is not ("false" or "0"))
                    {
                        _owner.Error(e, "s4s-att-invalid-value", "'" + f + "' is not a boolean.");
                    }
                }

                ReadFacet(e, name, e.Attribute("value")!.Value, isFixed);
            }

            _at = restriction;
            CheckLengths();
            CheckDigits();
            CheckWhitespace();
            CheckExplicitTimezone();
            CheckBounds();
        }

        private HashSet<string> ApplicableFacets()
        {
            var set = new HashSet<string>(StringComparer.Ordinal) { "pattern", "enumeration", "assertion" };
            switch (_def.Variety)
            {
                case TypeVariety.List:
                    set.UnionWith(new[] { "length", "minLength", "maxLength", "whiteSpace" });
                    break;
                case TypeVariety.Union:
                    break;
                default:
                    set.Add("whiteSpace");
                    switch (_def.Primitive?.BuiltIn?.Code)
                    {
                        case TypeCodes.String:
                        case TypeCodes.AnyURI:
                        case TypeCodes.HexBinary:
                        case TypeCodes.Base64Binary:
                        case TypeCodes.QName:
                        case TypeCodes.Notation:
                            set.UnionWith(new[] { "length", "minLength", "maxLength" });
                            break;
                        case TypeCodes.Decimal:
                            set.UnionWith(new[] { "totalDigits", "fractionDigits", "maxInclusive", "maxExclusive", "minInclusive", "minExclusive" });
                            break;
                        case TypeCodes.Float:
                        case TypeCodes.Double:
                        case TypeCodes.Duration:
                            set.UnionWith(new[] { "maxInclusive", "maxExclusive", "minInclusive", "minExclusive" });
                            break;
                        case TypeCodes.DateTime:
                        case TypeCodes.Time:
                        case TypeCodes.Date:
                        case TypeCodes.GYearMonth:
                        case TypeCodes.GYear:
                        case TypeCodes.GMonthDay:
                        case TypeCodes.GDay:
                        case TypeCodes.GMonth:
                            set.UnionWith(new[] { "maxInclusive", "maxExclusive", "minInclusive", "minExclusive", "explicitTimezone" });
                            break;
                    }

                    break;
            }

            return set;
        }

        private void ReadFacet(XElement e, string name, string raw, bool isFixed)
        {
            string value = name is "pattern" or "enumeration" ? raw : raw.Trim();
            switch (name)
            {
                case "length":
                    _own.Length = NonNegative(name, value);
                    break;
                case "minLength":
                    _own.MinLength = NonNegative(name, value);
                    break;
                case "maxLength":
                    _own.MaxLength = NonNegative(name, value);
                    break;
                case "totalDigits":
                    BigInteger? digits = NonNegative(name, value);
                    if (digits is { } d && d.IsZero)
                    {
                        _owner.Error(e, "totalDigits-valid-restriction", "totalDigits must be a positive integer.");
                        digits = null;
                    }

                    _own.TotalDigits = digits;
                    break;
                case "fractionDigits":
                    _own.FractionDigits = NonNegative(name, value);
                    break;
                case "whiteSpace":
                    switch (value)
                    {
                        case "preserve":
                            _own.WhiteSpace = WhitespaceFacet.Preserve;
                            break;
                        case "replace":
                            _own.WhiteSpace = WhitespaceFacet.Replace;
                            break;
                        case "collapse":
                            _own.WhiteSpace = WhitespaceFacet.Collapse;
                            break;
                        default:
                            _owner.Error(e, "s4s-att-invalid-value", "'" + value + "' is not a whiteSpace value.");
                            return;
                    }

                    break;
                case "explicitTimezone":
                    if (value is "required" or "prohibited" or "optional")
                    {
                        _own.ExplicitTimezone = value;
                    }
                    else
                    {
                        _owner.Error(e, "s4s-att-invalid-value", "'" + value + "' is not an explicitTimezone value.");
                        return;
                    }

                    break;
                case "minInclusive":
                    _own.MinInclusive = CheckValueInBase(name, value);
                    break;
                case "maxInclusive":
                    _own.MaxInclusive = CheckValueInBase(name, value);
                    break;
                case "minExclusive":
                    _own.MinExclusive = CheckValueInBase(name, value);
                    break;
                case "maxExclusive":
                    _own.MaxExclusive = CheckValueInBase(name, value);
                    break;
                case "pattern":
                    try
                    {
                        _ = XsdRegex.Get(value, string.Empty);
                        _own.Patterns.Add(value);
                    }
                    catch (XmlZoatException)
                    {
                        _owner.Error(e, "s4s-att-invalid-value", "'" + value + "' is not a valid regular expression.");
                    }

                    break;
                case "enumeration":
                    CheckValueInBase(name, value);
                    if (_def.Primitive?.BuiltIn?.Code == TypeCodes.Notation)
                    {
                        _owner.CheckNotationValue(e, value);
                    }

                    _own.Enumeration.Add(value);
                    break;
            }

            if (isFixed)
            {
                _own.Fixed.Add(name);
            }
        }

        private BigInteger? NonNegative(string facet, string value)
        {
            if (!IntegerLexical.IsMatch(value))
            {
                _owner.Error(_at, "s4s-att-invalid-value", "'" + value + "' is not a valid " + facet + ".");
                return null;
            }

            BigInteger parsed = BigInteger.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (parsed.Sign < 0)
            {
                _owner.Error(_at, "s4s-att-invalid-value", facet + " must not be negative.");
                return null;
            }

            return parsed;
        }

        /// <summary>Parses a facet value against the nearest built-in ancestor of the base type; facets of intermediate user-defined types are not applied yet.</summary>
        private AtomicValue? CheckValueInBase(string facet, string value)
        {
            SimpleTypeDefinition? builtIn = _base.NearestBuiltIn;
            if (_def.Variety != TypeVariety.Atomic || builtIn?.BuiltIn is not AtomicType target || target.Code is TypeCodes.QName or TypeCodes.Notation)
            {
                return null;
            }

            if (AtomicCaster.TryCastString(value, target, fromUntyped: true, new CastContext(_owner._version, null), out AtomicValue? parsed, out _))
            {
                return parsed;
            }

            _owner.Error(_at, "cos-valid-facet-value", "'" + value + "' is not a valid value of " + _base.DisplayName + " for the facet " + facet + ".");
            return null;
        }

        private Found<T?> Inherited<T>(Func<FacetSet, T?> selector)
            where T : struct
        {
            for (SimpleTypeDefinition? t = _base; t is not null; t = t.BaseType)
            {
                if (selector(t.Facets) is { } v)
                {
                    return new Found<T?>(v, t);
                }
            }

            return default;
        }

        private Found<AtomicValue?> InheritedValue(Func<FacetSet, AtomicValue?> selector)
        {
            for (SimpleTypeDefinition? t = _base; t is not null; t = t.BaseType)
            {
                if (selector(t.Facets) is { } v)
                {
                    return new Found<AtomicValue?>(v, t);
                }
            }

            return default;
        }

        private static int? Order(AtomicValue a, AtomicValue b)
        {
            try
            {
                return XsdOrdering.Compare(a, b);
            }
            catch (XmlZoatException)
            {
                return null;
            }
        }

        private void FixedMustMatch<T>(string facet, T? own, Found<T?> inherited)
            where T : struct
        {
            if (own is { } o && inherited.Value is { } b && inherited.Owner!.Facets.Fixed.Contains(facet) && !EqualityComparer<T>.Default.Equals(o, b))
            {
                _owner.Error(_at, "derivation-ok-restriction.2.1.3", facet + " is fixed in the base type " + inherited.Owner.DisplayName + ".");
            }
        }

        private void CheckLengths()
        {
            (BigInteger? baseLength, SimpleTypeDefinition? lengthOwner) = Inherited(f => f.Length);
            (BigInteger? baseMin, SimpleTypeDefinition? minOwner) = Inherited(f => f.MinLength);
            (BigInteger? baseMax, SimpleTypeDefinition? maxOwner) = Inherited(f => f.MaxLength);
            FixedMustMatch("length", _own.Length, new Found<BigInteger?>(baseLength, lengthOwner));
            FixedMustMatch("minLength", _own.MinLength, new Found<BigInteger?>(baseMin, minOwner));
            FixedMustMatch("maxLength", _own.MaxLength, new Found<BigInteger?>(baseMax, maxOwner));

            if (!Is11 && _own.Length is not null && (_own.MinLength is not null || _own.MaxLength is not null))
            {
                _owner.Error(_at, "length-minLength-maxLength", "length cannot be combined with minLength or maxLength in one derivation step.");
            }

            if (_own.Length is { } len && baseLength is { } bl && len != bl)
            {
                _owner.Error(_at, "length-valid-restriction", "length " + len + " differs from the base type's length " + bl + ".");
            }

            BigInteger? min = _own.MinLength ?? baseMin;
            BigInteger? max = _own.MaxLength ?? baseMax;
            BigInteger? length = _own.Length ?? baseLength;
            if (min is { } mn && max is { } mx && mn > mx)
            {
                _owner.Error(_at, "minLength-less-than-equal-to-maxLength", "minLength " + mn + " exceeds maxLength " + mx + ".");
            }

            if (length is { } l && ((min is { } mn2 && l < mn2) || (max is { } mx2 && l > mx2)))
            {
                _owner.Error(_at, "length-minLength-maxLength", "length " + l + " lies outside minLength and maxLength.");
            }

            if (_own.MinLength is { } ownMin && baseMin is { } bm && ownMin < bm)
            {
                _owner.Error(_at, "minLength-valid-restriction", "minLength " + ownMin + " is below the base type's minLength " + bm + ".");
            }

            if (_own.MaxLength is { } ownMax && baseMax is { } bx && ownMax > bx)
            {
                _owner.Error(_at, "maxLength-valid-restriction", "maxLength " + ownMax + " is above the base type's maxLength " + bx + ".");
            }
        }

        private void CheckDigits()
        {
            (BigInteger? baseTotal, SimpleTypeDefinition? totalOwner) = Inherited(f => f.TotalDigits);
            (BigInteger? baseFraction, SimpleTypeDefinition? fractionOwner) = Inherited(f => f.FractionDigits);
            FixedMustMatch("totalDigits", _own.TotalDigits, new Found<BigInteger?>(baseTotal, totalOwner));
            FixedMustMatch("fractionDigits", _own.FractionDigits, new Found<BigInteger?>(baseFraction, fractionOwner));
            if (_own.TotalDigits is { } t && baseTotal is { } bt && t > bt)
            {
                _owner.Error(_at, "totalDigits-valid-restriction", "totalDigits " + t + " exceeds the base type's " + bt + ".");
            }

            if (_own.FractionDigits is { } fd && baseFraction is { } bf && fd > bf)
            {
                _owner.Error(_at, "fractionDigits-valid-restriction", "fractionDigits " + fd + " exceeds the base type's " + bf + ".");
            }

            BigInteger? total = _own.TotalDigits ?? baseTotal;
            BigInteger? fraction = _own.FractionDigits ?? baseFraction;
            if (total is { } tt && fraction is { } ff && ff > tt)
            {
                _owner.Error(_at, "fractionDigits-totalDigits", "fractionDigits " + ff + " exceeds totalDigits " + tt + ".");
            }
        }

        /// <summary>explicitTimezone: a restriction may move from <c>optional</c> to either other value but not between <c>required</c> and <c>prohibited</c>, nor back to <c>optional</c> (XSD 1.1 Part 2 §4.3.15).</summary>
        private void CheckExplicitTimezone()
        {
            if (_own.ExplicitTimezone is not { } own)
            {
                return;
            }

            for (SimpleTypeDefinition? t = _base; t is not null; t = t.BaseType)
            {
                if (t.Facets.ExplicitTimezone is { } inherited)
                {
                    if (inherited != "optional" && inherited != own)
                    {
                        _owner.Error(_at, "explicitTimezone-valid-restriction", "explicitTimezone " + own + " cannot restrict " + inherited + ".");
                    }

                    return;
                }
            }
        }

        private void CheckWhitespace()
        {
            if (_own.WhiteSpace is not { } ws)
            {
                return;
            }

            (WhitespaceFacet? inherited, SimpleTypeDefinition? owner) = Inherited(f => f.WhiteSpace);
            if (_def.Variety == TypeVariety.List && ws != WhitespaceFacet.Collapse)
            {
                _owner.Error(_at, "whiteSpace-restriction", "A list type's whiteSpace must be collapse.");
            }

            if (inherited is { } b)
            {
                if ((int)ws < (int)b)
                {
                    _owner.Error(_at, "whiteSpace-valid-restriction", "whiteSpace " + ws + " is looser than the base type's " + b + ".");
                }

                if (owner!.Facets.Fixed.Contains("whiteSpace") && ws != b)
                {
                    _owner.Error(_at, "derivation-ok-restriction.2.1.3", "whiteSpace is fixed in the base type " + owner.DisplayName + ".");
                }
            }
        }

        private void CheckBounds()
        {
            if (_own.MaxInclusive is not null && _own.MaxExclusive is not null)
            {
                _owner.Error(_at, "maxInclusive-maxExclusive", "maxInclusive and maxExclusive cannot both be specified in one step.");
            }

            if (_own.MinInclusive is not null && _own.MinExclusive is not null)
            {
                _owner.Error(_at, "minInclusive-minExclusive", "minInclusive and minExclusive cannot both be specified in one step.");
            }

            AtomicValue? bMaxInc = InheritedValue(f => f.MaxInclusive).Value;
            AtomicValue? bMaxExc = InheritedValue(f => f.MaxExclusive).Value;
            AtomicValue? bMinInc = InheritedValue(f => f.MinInclusive).Value;
            AtomicValue? bMinExc = InheritedValue(f => f.MinExclusive).Value;
            FixedBound("maxInclusive", _own.MaxInclusive, f => f.MaxInclusive);
            FixedBound("maxExclusive", _own.MaxExclusive, f => f.MaxExclusive);
            FixedBound("minInclusive", _own.MinInclusive, f => f.MinInclusive);
            FixedBound("minExclusive", _own.MinExclusive, f => f.MinExclusive);

            // A new bound may only narrow the range (derivation-ok-restriction, Part 2 §4.3.7 to §4.3.10).
            Narrower("maxInclusive", _own.MaxInclusive, upper: true, inclusive: true, bMaxInc, bMaxExc);
            Narrower("maxExclusive", _own.MaxExclusive, upper: true, inclusive: false, bMaxInc, bMaxExc);
            Narrower("minInclusive", _own.MinInclusive, upper: false, inclusive: true, bMinInc, bMinExc);
            Narrower("minExclusive", _own.MinExclusive, upper: false, inclusive: false, bMinInc, bMinExc);

            AtomicValue? maxInc = _own.MaxInclusive ?? bMaxInc;
            AtomicValue? maxExc = _own.MaxExclusive ?? bMaxExc;
            AtomicValue? minInc = _own.MinInclusive ?? bMinInc;
            AtomicValue? minExc = _own.MinExclusive ?? bMinExc;
            Require("minInclusive", "maxInclusive", minInc, maxInc, strict: false);
            Require("minExclusive", "maxExclusive", minExc, maxExc, strict: false);
            Require("minInclusive", "maxExclusive", minInc, maxExc, strict: true);
            Require("minExclusive", "maxInclusive", minExc, maxInc, strict: true);
        }

        private void FixedBound(string facet, AtomicValue? own, Func<FacetSet, AtomicValue?> selector)
        {
            if (own is null)
            {
                return;
            }

            (AtomicValue? value, SimpleTypeDefinition? owner) = InheritedValue(selector);
            if (value is not null && owner!.Facets.Fixed.Contains(facet) && Order(own, value) is { } c && c != 0)
            {
                _owner.Error(_at, "derivation-ok-restriction.2.1.3", facet + " is fixed in the base type " + owner.DisplayName + ".");
            }
        }

        private void Narrower(string facet, AtomicValue? value, bool upper, bool inclusive, AtomicValue? baseInclusive, AtomicValue? baseExclusive)
        {
            if (value is null)
            {
                return;
            }

            // For an upper bound the new value may not exceed the base's inclusive bound; against the base's exclusive
            // bound an inclusive new bound must be below it, while an exclusive one may equal it. Lower bounds mirror this.
            int sign = upper ? 1 : -1;
            bool widens = (baseInclusive is not null && Order(value, baseInclusive) is { } c1 && (c1 * sign) > 0)
                || (baseExclusive is not null && Order(value, baseExclusive) is { } c2 && (c2 * sign) > (inclusive ? -1 : 0));
            if (widens)
            {
                _owner.Error(_at, facet + "-valid-restriction", facet + " widens the range of the base type.");
            }
        }

        private void Require(string lower, string upper, AtomicValue? low, AtomicValue? high, bool strict)
        {
            if (low is null || high is null || Order(low, high) is not { } c)
            {
                return;
            }

            if (strict ? c >= 0 : c > 0)
            {
                _owner.Error(_at, lower + "-less-than" + (strict ? string.Empty : "-equal-to") + "-" + upper, lower + " is not " + (strict ? "less than " : "less than or equal to ") + upper + ".");
            }
        }
    }
}
