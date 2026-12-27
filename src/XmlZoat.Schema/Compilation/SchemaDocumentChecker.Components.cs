using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat.Schema.Compilation;

/// <summary>Element and attribute declarations, complex types, model groups and attribute groups (XSD 1.1 Part 1 §3.2 to §3.9).</summary>
internal sealed partial class SchemaDocumentChecker
{
    private static readonly Regex OccursLexical = new(@"^\+?[0-9]+$", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, XElement> _elementIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> _attributeIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> _groupIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XElement> _attributeGroupIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, ElementDeclaration> _elementDecls = new();
    private readonly Dictionary<XElement, bool> _elementFilled = new();
    private readonly Dictionary<XElement, ComplexTypeDefinition> _complexBuilt = new();
    private readonly HashSet<ComplexTypeDefinition> _completing = new();
    private readonly Dictionary<XElement, ModelGroup?> _groupBuilt = new();
    private readonly HashSet<XElement> _groupInProgress = new();
    private readonly Dictionary<XElement, ModelGroup> _groupObjects = new();
    private HashSet<XElement> _directGroups = new();
    private readonly Dictionary<XElement, List<AttributeUse>?> _attributeGroupBuilt = new();
    private readonly Dictionary<XElement, Wildcard?> _attributeGroupWildcard = new();
    private readonly HashSet<XElement> _attributeGroupInProgress = new();
    private readonly Dictionary<XElement, AttributeDeclaration?> _attributeDecls = new();
    private readonly List<Action> _deferred = new();

    private enum ParticleContext
    {
        /// <summary>The top particle of a complex type or group definition.</summary>
        Top,

        /// <summary>Inside a sequence or choice.</summary>
        Nested,

        /// <summary>Inside an <c>xs:all</c>.</summary>
        InAll,
    }

    private void RunDeferredChecks()
    {
        // Checks may add further checks while they run.
        for (int i = 0; i < _deferred.Count; i++)
        {
            _deferred[i]();
        }
    }

    private bool ElementsQualified(XElement scope) => Ctx(scope).ElementsQualified;

    private bool AttributesQualified(XElement scope) => Ctx(scope).AttributesQualified;

    private bool TryResolveName(XElement scope, string text, out string ns, out string local)
    {
        string qname = text.Trim();
        int colon = qname.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : qname.Substring(0, colon);
        local = colon < 0 ? qname : qname.Substring(colon + 1);
        ns = string.Empty;
        if (!IsNCName(local) || (colon >= 0 && !IsNCName(prefix)))
        {
            Error(scope, "s4s-att-invalid-value", "'" + qname + "' is not a QName.");
            return false;
        }

        if (colon < 0)
        {
            ns = Adopt(scope, scope.GetDefaultNamespace().NamespaceName);
            return CheckVisible(scope, qname, ns);
        }

        string? bound = scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
        if (bound is null)
        {
            Error(scope, "src-resolve", "The prefix '" + prefix + "' of '" + qname + "' is not bound.");
            return false;
        }

        ns = Adopt(scope, bound);
        return CheckVisible(scope, qname, ns);
    }

    private void CheckInheritableValue(XElement attribute)
    {
        if (Is11 && attribute.Attribute("inheritable") is { } value && !TryParseBoolean(value.Value, out _))
        {
            Error(attribute, "s4s-att-invalid-value", "'" + value.Value + "' is not a boolean.");
        }
    }

    private static bool TryParseBoolean(string value, out bool result)
    {
        switch (value.Trim())
        {
            case "true":
            case "1":
                result = true;
                return true;
            case "false":
            case "0":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    /// <summary>A reference may name only the document's own namespace, an imported one, or one of the built-in namespaces (XSD 1.1 Part 1 §3.17.6.2 "src-resolve").</summary>
    private bool CheckVisible(XElement scope, string qname, string ns)
    {
        if (ns == Tns(scope) || Ctx(scope).Imported.Contains(ns) || ns == Xs || ns == "http://www.w3.org/XML/1998/namespace" || ns == "http://www.w3.org/2001/XMLSchema-instance")
        {
            return true;
        }

        Error(scope, "src-resolve", "The namespace '" + ns + "' of '" + qname + "' is neither the target namespace nor imported.");
        return false;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Element declarations
    // ------------------------------------------------------------------------------------------------------------

    private void CompleteGlobalElement(XElement element)
    {
        if (_elementDecls.TryGetValue(element, out ElementDeclaration? decl))
        {
            FillElement(decl, element, isTopLevel: true);
        }
    }

    private ElementDeclaration? ResolveElementRef(XElement scope, string text)
    {
        if (!TryResolveName(scope, text, out string ns, out string local))
        {
            return null;
        }

        if (_elementIndex.TryGetValue(CompiledSchema.Key(ns, local), out XElement? declaration))
        {
            return _elementDecls[declaration];
        }

        if (IsUnloaded(ns))
        {
            NotSupported("element reference that another document may declare (Phase 7, slice 6)");
        }
        else
        {
            Error(scope, "src-resolve", "No element named '" + text.Trim() + "' is declared.");
        }

        return null;
    }

    private void FillElement(ElementDeclaration decl, XElement element, bool isTopLevel)
    {
        if (_elementFilled.ContainsKey(element))
        {
            return;
        }

        _elementFilled[element] = true;
        _elementsInProgress.Add(decl);
        HashSet<XElement> outerGroups = _directGroups;
        _directGroups = new HashSet<XElement>();
        try
        {
            FillElementCore(decl, element, isTopLevel);
        }
        finally
        {
            _directGroups = outerGroups;
            _elementsInProgress.Remove(decl);
        }
    }

    private void FillElementCore(ElementDeclaration decl, XElement element, bool isTopLevel)
    {
        var allowed = new List<string> { "id", "name", "type", "default", "fixed", "nillable", "block" };
        if (isTopLevel)
        {
            allowed.AddRange(new[] { "abstract", "final", "substitutionGroup" });
        }
        else
        {
            allowed.AddRange(new[] { "form", "minOccurs", "maxOccurs" });
            if (Is11)
            {
                allowed.Add("targetNamespace");
            }
        }

        CheckAttributes(element, allowed);
        CheckId(element);
        if (element.Attribute("nillable") is { } nillable && !TryParseBoolean(nillable.Value, out _))
        {
            Error(element, "s4s-att-invalid-value", "'" + nillable.Value + "' is not a boolean.");
        }

        decl.Nillable = element.Attribute("nillable") is { } nillableValue && TryParseBoolean(nillableValue.Value, out bool isNillable) && isNillable;
        string blockText = element.Attribute("block") is { } blockAttribute ? blockAttribute.Value : (string?)Ctx(element).Root.Attribute("blockDefault") ?? string.Empty;
        foreach (string token in blockText.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "#all")
            {
                decl.Block.UnionWith(new[] { "extension", "restriction", "substitution" });
            }
            else
            {
                decl.Block.Add(token);
            }
        }

        if (element.Attribute("abstract") is { } abstractAttribute)
        {
            if (!TryParseBoolean(abstractAttribute.Value, out bool isAbstract))
            {
                Error(element, "s4s-att-invalid-value", "'" + abstractAttribute.Value + "' is not a boolean.");
            }

            decl.IsAbstract = isAbstract;
        }

        CheckDerivationTokens(element, "block", "extension", "restriction", "substitution");
        DerivationSet? finalSet = CheckDerivationTokens(element, "final", "extension", "restriction");
        if (isTopLevel)
        {
            DerivationSet effectiveFinal = finalSet ?? (element.Attribute("final") is null ? ParseDerivationTokens(Ctx(element).FinalDefault, out _) : DerivationSet.None);
            if ((effectiveFinal & DerivationSet.Extension) != 0)
            {
                decl.Final.Add("extension");
            }

            if ((effectiveFinal & DerivationSet.Restriction) != 0)
            {
                decl.Final.Add("restriction");
            }
        }

        List<ElementDeclaration> heads = isTopLevel && element.Attribute("substitutionGroup") is { } groupAttribute
            ? ResolveHeads(decl, element, groupAttribute.Value)
            : new List<ElementDeclaration>();

        XElement? typeChild = null;
        var alternativeElements = new List<XElement>();
        bool first = true;
        bool afterConstraint = false;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if ((child.Name == XsNs + "simpleType" || child.Name == XsNs + "complexType") && typeChild is null && !afterConstraint)
            {
                typeChild = child;
            }
            else if (child.Name == XsNs + "unique" || child.Name == XsNs + "key" || child.Name == XsNs + "keyref")
            {
                afterConstraint = true;
                ParseIdentityConstraint(decl, child);
            }
            else if (Is11 && child.Name == XsNs + "alternative" && !afterConstraint)
            {
                alternativeElements.Add(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:element.");
            }

            first = false;
        }

        string? typeText = (string?)element.Attribute("type");
        if (typeText is not null)
        {
            if (typeChild is not null)
            {
                Error(element, "src-element.3", "An element has a type attribute and a type child.");
            }

            Resolution r = Resolve(element, typeText, out SimpleTypeDefinition? simple, out ComplexTypeDefinition? complex, allowMissing: !Is11);
            RejectDirectNotation(element, simple);
            decl.SimpleType = simple;
            decl.ComplexType = complex;
            if (r is Resolution.Failed or Resolution.Unsupported)
            {
                decl.IsSupported = false;
                decl.IsUnresolved |= r == Resolution.Failed && !Is11;
            }
        }
        else if (typeChild is not null)
        {
            if (typeChild.Name == XsNs + "simpleType")
            {
                decl.SimpleType = BuildLocalSimpleType(typeChild);
            }
            else
            {
                decl.ComplexType = BuildComplexType(typeChild, isTopLevel: false);
            }
        }
        else if (heads.Count > 0)
        {
            // An element with no type takes the type of the head of its substitution group (XSD 1.1 Part 1 §3.3.2).
            decl.SimpleType = heads[0].SimpleType;
            decl.ComplexType = heads[0].ComplexType;
            decl.IsSupported &= heads[0].IsSupported;
        }
        else
        {
            decl.ComplexType = ComplexTypeDefinition.AnyType;
        }

        if (decl.SimpleType is null && decl.ComplexType is null)
        {
            decl.IsSupported = false;
        }

        if (alternativeElements.Count > 0)
        {
            ParseAlternatives(decl, element, alternativeElements);
        }

        string? defaultValue = (string?)element.Attribute("default");
        string? fixedValue = (string?)element.Attribute("fixed");
        if (defaultValue is not null && fixedValue is not null)
        {
            Error(element, "src-element.1", "An element declaration has both default and fixed.");
        }

        decl.Default = defaultValue;
        decl.Fixed = fixedValue;
        if (defaultValue is not null || fixedValue is not null)
        {
            string value = defaultValue ?? fixedValue!;
            _deferred.Add(() => CheckElementValueConstraint(decl, element, value));
        }
    }

    private void CheckElementValueConstraint(ElementDeclaration decl, XElement element, string value)
    {
        SimpleTypeDefinition? type = decl.SimpleType;
        if (type is null && decl.ComplexType is { } complex)
        {
            if (complex.Content == ContentKind.Simple)
            {
                type = complex.SimpleContent;
            }
            else if (complex.Content != ContentKind.Mixed)
            {
                Error(element, "cos-valid-default.2.1", "A default or fixed value needs simple or mixed content.");
                return;
            }
        }

        if (type is not null && !Is11 && IsIdType(type))
        {
            // XSD 1.0 Part 1 §3.3.6 e-props-correct.5: no value constraint on an element of type ID, or with simple content of type ID.
            // XSD 1.1 drops the rule (sunData ElemDecl valueconstraint01001m2, m3, m5, m6).
            Error(element, "e-props-correct.5", "An element of type ID cannot have a default or fixed value.");
        }
        else if (type is not null)
        {
            CheckValueAgainstType(element, type, value, "e-props-correct.2");
        }
    }

    private void CheckValueAgainstType(XElement scope, SimpleTypeDefinition type, string value, string code)
    {
        ValidationResult r = new SimpleTypeValidator(_version).Validate(type, value, new ScopeNamespaces(scope));
        if (r.Outcome == ValidationOutcome.Invalid)
        {
            Error(scope, code, "The value '" + value + "' is not valid for " + type.DisplayName + ": " + r.Message);
        }
    }

    private sealed class ScopeNamespaces : INamespaceResolver
    {
        private readonly XElement _scope;

        public ScopeNamespaces(XElement scope)
        {
            _scope = scope;
        }

        public string? LookupNamespace(string prefix) =>
            prefix.Length == 0 ? _scope.GetDefaultNamespace().NamespaceName : _scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Particles
    // ------------------------------------------------------------------------------------------------------------

    private bool ParseOccurs(XElement element, out int min, out int max)
    {
        min = 1;
        max = 1;
        bool ok = true;
        if (element.Attribute("minOccurs") is { } minAttribute)
        {
            string text = minAttribute.Value.Trim();
            if (!OccursLexical.IsMatch(text))
            {
                Error(element, "s4s-att-invalid-value", "'" + text + "' is not a valid minOccurs.");
                ok = false;
            }
            else
            {
                min = Clamp(BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            }
        }

        if (element.Attribute("maxOccurs") is { } maxAttribute)
        {
            string text = maxAttribute.Value.Trim();
            if (text == "unbounded")
            {
                max = Particle.Unbounded;
            }
            else if (!OccursLexical.IsMatch(text))
            {
                Error(element, "s4s-att-invalid-value", "'" + text + "' is not a valid maxOccurs.");
                ok = false;
            }
            else
            {
                max = Clamp(BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            }
        }

        if (ok && max != Particle.Unbounded && min > max)
        {
            Error(element, "p-props-correct.2.1", "minOccurs " + min + " exceeds maxOccurs " + max + ".");
            ok = false;
        }

        return ok;
    }

    private static int Clamp(BigInteger value) => value >= Particle.Unbounded - 1 ? Particle.Unbounded - 1 : (int)value;

    private Particle? ParseParticle(XElement el, ParticleContext context)
    {
        switch (el.Name.LocalName)
        {
            case "element":
                return ParseElementParticle(el, context);
            case "group":
                return ParseGroupReference(el, context);
            case "sequence":
            case "choice":
                return ParseModelGroup(el, context == ParticleContext.InAll ? ParticleContext.InAll : ParticleContext.Nested);
            case "all":
                if (context != ParticleContext.Top)
                {
                    Error(el, "cos-all-limited.1.2", "xs:all is only allowed as the whole content model.");
                }

                return ParseModelGroup(el, ParticleContext.InAll);
            case "any":
                return ParseWildcardParticle(el, context);
            default:
                Error(el, "s4s-elt-invalid-content", "Unexpected " + el.Name.LocalName + " in a content model.");
                return null;
        }
    }

    /// <summary>
    /// The namespace a local element or attribute declaration takes from its <c>targetNamespace</c> attribute, or null
    /// when it has none. XML Schema 1.1 Part 1 §3.3.2 (src-element.4) and §3.2.2 (src-attribute.4): the attribute
    /// excludes <c>form</c>, and is allowed only inside a restriction of a base other than <c>xs:anyType</c>, or when it
    /// repeats the schema's own target namespace.
    /// </summary>
    private string? LocalTargetNamespace(XElement declaration)
    {
        if (!Is11 || declaration.Attribute("targetNamespace") is not { } attribute)
        {
            return null;
        }

        string value = attribute.Value.Trim();
        string code = declaration.Name.LocalName == "element" ? "src-element.4" : "src-attribute.4";
        if (declaration.Attribute("form") is not null)
        {
            Error(declaration, code, "A declaration with a targetNamespace must not have a form.");
        }

        if (value != Tns(declaration))
        {
            XElement? type = declaration.Ancestors(XsNs + "complexType").FirstOrDefault();
            XElement? derivation = (type?.Element(XsNs + "complexContent") ?? type?.Element(XsNs + "simpleContent"))?.Element(XsNs + "restriction");
            if (derivation is null || BaseIsAnyType(derivation))
            {
                Error(declaration, code, "A targetNamespace that differs from the schema's is allowed only in a restriction of a type other than xs:anyType.");
            }
        }

        return value;
    }

    private static bool BaseIsAnyType(XElement derivation)
    {
        string? text = ((string?)derivation.Attribute("base"))?.Trim();
        if (text is null)
        {
            return false;
        }

        int colon = text.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : text.Substring(0, colon);
        string local = colon < 0 ? text : text.Substring(colon + 1);
        XNamespace? ns = colon < 0 ? derivation.GetDefaultNamespace() : derivation.GetNamespaceOfPrefix(prefix);
        return local == "anyType" && ns == XsNs;
    }

    private Particle? ParseElementParticle(XElement el, ParticleContext context)
    {
        if (!ParseOccurs(el, out int min, out int max))
        {
            return null;
        }

        ElementDeclaration? decl;
        if (el.Attribute("ref") is { } reference)
        {
            CheckAttributes(el, "id", "ref", "minOccurs", "maxOccurs");
            CheckId(el);
            foreach (XElement child in el.Elements())
            {
                if (child.Name == XsNs + "annotation" && !child.ElementsBeforeSelf().Any())
                {
                    CheckAnnotation(child);
                }
                else
                {
                    Error(child, "src-element.2.2", "An element reference must be empty.");
                }
            }

            if (el.Attribute("name") is not null)
            {
                Error(el, "src-element.2.1", "An element has both ref and name.");
            }

            decl = ResolveElementRef(el, reference.Value);
        }
        else
        {
            string? name = ((string?)el.Attribute("name"))?.Trim();
            if (name is null)
            {
                Error(el, "src-element.2.1", "A local element needs a name or a ref.");
                return null;
            }

            if (!IsNCName(name))
            {
                Error(el, "s4s-att-invalid-value", "'" + name + "' is not an NCName.");
                return null;
            }

            string? form = ((string?)el.Attribute("form"))?.Trim();
            if (form is not null && form is not ("qualified" or "unqualified"))
            {
                Error(el, "s4s-att-invalid-value", "'" + form + "' is not a valid form.");
            }

            bool qualified = form is null ? ElementsQualified(el) : form == "qualified";
            string elementNamespace = LocalTargetNamespace(el) ?? (qualified ? Tns(el) : string.Empty);
            if (!_elementDecls.TryGetValue(el, out decl))
            {
                decl = new ElementDeclaration(name, elementNamespace);
                _elementDecls[el] = decl;
            }

            FillElement(decl, el, isTopLevel: false);
        }

        if (decl is null)
        {
            return null;
        }

        if (context == ParticleContext.InAll && !Is11 && max > 1)
        {
            Error(el, "cos-all-limited.2", "An element in xs:all must have maxOccurs of 0 or 1.");
        }

        return new Particle(min, max, decl);
    }

    private Particle? ParseModelGroup(XElement el, ParticleContext context)
    {
        CheckAttributes(el, "id", "minOccurs", "maxOccurs");
        CheckId(el);
        if (!ParseOccurs(el, out int min, out int max))
        {
            return null;
        }

        Compositor compositor = el.Name.LocalName switch
        {
            "sequence" => Compositor.Sequence,
            "choice" => Compositor.Choice,
            _ => Compositor.All,
        };
        // XSD 1.0 needs maxOccurs 1 exactly; XSD 1.1 also takes 0, which removes the group, but not more than 1 (msData mgC013, mgP039, mgO001).
        if (compositor == Compositor.All && (min > 1 || (Is11 ? max > 1 : max != 1)))
        {
            Error(el, "cos-all-limited.1.2", "An xs:all group must have minOccurs 0 or 1 and maxOccurs 1.");
        }

        var group = new ModelGroup(compositor);
        FillModelGroup(group, el, context);
        return new Particle(min, max, group);
    }

    private void FillModelGroup(ModelGroup group, XElement el, ParticleContext context)
    {
        bool first = true;
        foreach (XElement child in el.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else
            {
                if (group.Compositor == Compositor.All && (!Is11 ? child.Name != XsNs + "element" : child.Name == XsNs + "sequence" || child.Name == XsNs + "choice" || child.Name == XsNs + "all"))
                {
                    Error(child, "cos-all-limited.1.2", "An xs:all group may contain only elements.");
                }

                Particle? p = ParseParticle(child, group.Compositor == Compositor.All ? ParticleContext.InAll : context == ParticleContext.InAll ? ParticleContext.InAll : ParticleContext.Nested);
                if (p is not null)
                {
                    group.Particles.Add(p);
                }
            }

            first = false;
        }
    }

    private Particle? ParseGroupReference(XElement el, ParticleContext context)
    {
        CheckAttributes(el, "id", "ref", "minOccurs", "maxOccurs");
        CheckId(el);
        if (!ParseOccurs(el, out int min, out int max))
        {
            return null;
        }

        foreach (XElement child in el.Elements())
        {
            if (child.Name == XsNs + "annotation" && !child.ElementsBeforeSelf().Any())
            {
                CheckAnnotation(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "A group reference must be empty.");
            }
        }

        string? reference = (string?)el.Attribute("ref");
        if (reference is null)
        {
            Error(el, "s4s-att-must-appear", "A group reference needs a ref.");
            return null;
        }

        if (!TryResolveName(el, reference, out string ns, out string local))
        {
            return null;
        }

        if (!_groupIndex.TryGetValue(CompiledSchema.Key(ns, local), out XElement? declaration))
        {
            if (IsUnloaded(ns))
            {
                NotSupported("group reference that another document may declare (Phase 7, slice 6)");
            }
            else
            {
                Error(el, "src-resolve", "No group named '" + reference.Trim() + "' is declared.");
            }

            return null;
        }

        ModelGroup? group = BuildGroup(Original(el, declaration));
        if (group is null)
        {
            return null;
        }

        if (group.Compositor == Compositor.All && context != ParticleContext.Top && (!Is11 || context == ParticleContext.Nested))
        {
            Error(el, "cos-all-limited.1.2", "A reference to an xs:all group is only allowed as the whole content model" + (Is11 ? " or inside another xs:all (msData mgA020)." : "."));
        }
        else if (group.Compositor == Compositor.All && context == ParticleContext.Top && (min > 1 || max > 1))
        {
            Error(el, "cos-all-limited.1.2", "A reference to an xs:all group used as the whole content model must have maxOccurs 1 (msData particlesEa025).");
        }
        else if (Is11 && group.Compositor != Compositor.All && context == ParticleContext.InAll)
        {
            Error(el, "cos-all-limited.1.2", "A group reference inside xs:all must refer to an xs:all group (saxon all008 to all011).");
        }
        else if (Is11 && context == ParticleContext.InAll && (min != 1 || max != 1))
        {
            Error(el, "cos-all-limited.1.2", "A group reference inside xs:all must have minOccurs and maxOccurs 1 (saxon all009, all010).");
        }

        return new Particle(min, max, group);
    }

    private ModelGroup? BuildGroup(XElement declaration)
    {
        if (_groupBuilt.TryGetValue(declaration, out ModelGroup? done))
        {
            return done;
        }

        if (!_groupInProgress.Add(declaration))
        {
            // A group may contain itself through an element's type; only a chain of direct references is circular.
            if (_directGroups.Contains(declaration))
            {
                Error(declaration, "mg-props-correct.2", "The group '" + ((string?)declaration.Attribute("name")) + "' refers to itself.");
                return null;
            }

            return _groupObjects.TryGetValue(declaration, out ModelGroup? partial) ? partial : null;
        }

        _directGroups.Add(declaration);

        ModelGroup? result = null;
        try
        {
            CheckAttributes(declaration, "id", "name");
            CheckId(declaration);
            XElement? body = null;
            bool first = true;
            foreach (XElement child in declaration.Elements())
            {
                if (child.Name == XsNs + "annotation" && first)
                {
                    CheckAnnotation(child);
                }
                else if ((child.Name == XsNs + "sequence" || child.Name == XsNs + "choice" || child.Name == XsNs + "all") && body is null)
                {
                    body = child;
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:group.");
                }

                first = false;
            }

            if (body is null)
            {
                Error(declaration, "s4s-elt-must-match", "xs:group needs a sequence, choice or all.");
            }
            else
            {
                CheckAttributes(body, "id");
                CheckId(body);
                if (body.Attribute("minOccurs") is not null || body.Attribute("maxOccurs") is not null)
                {
                    Error(body, "s4s-att-not-allowed", "The model group of a group definition has no occurrence range.");
                }

                Compositor compositor = body.Name.LocalName switch
                {
                    "sequence" => Compositor.Sequence,
                    "choice" => Compositor.Choice,
                    _ => Compositor.All,
                };
                result = new ModelGroup(compositor);
                _groupObjects[declaration] = result;
                FillModelGroup(result, body, compositor == Compositor.All ? ParticleContext.InAll : ParticleContext.Nested);
            }
        }
        finally
        {
            _groupInProgress.Remove(declaration);
            _directGroups.Remove(declaration);
        }

        _groupBuilt[declaration] = result;
        return result;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Attributes and attribute groups
    // ------------------------------------------------------------------------------------------------------------

    // ------------------------------------------------------------------------------------------------------------
    // Wildcards
    // ------------------------------------------------------------------------------------------------------------

    private Particle? ParseWildcardParticle(XElement el, ParticleContext context)
    {
        if (!ParseOccurs(el, out int min, out int max))
        {
            return null;
        }

        if (context == ParticleContext.InAll && !Is11)
        {
            Error(el, "cos-all-limited.1.2", "An xs:all group may contain only elements.");
        }

        Wildcard? wildcard = ParseWildcard(el, isElement: true);
        return wildcard is null ? null : new Particle(min, max, wildcard);
    }

    /// <summary>Reads <c>xs:any</c> or <c>xs:anyAttribute</c> (XSD 1.1 Part 1 §3.10.2); null if it is in error or uses a feature not modelled yet.</summary>
    private Wildcard? ParseWildcard(XElement el, bool isElement)
    {
        Wildcard? wildcard = ParseWildcardCore(el, isElement);
        if (wildcard is not null)
        {
            if (Is11 && el.Attribute("notQName") is { } notQName)
            {
                string[] tokens = notQName.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                bool defined = Array.IndexOf(tokens, "##defined") >= 0;
                bool sibling = Array.IndexOf(tokens, "##definedSibling") >= 0;
                if (sibling && !isElement)
                {
                    Error(el, "s4s-att-invalid-value", "'##definedSibling' is not allowed in the notQName of xs:anyAttribute.");
                    sibling = false;
                }

                if (defined || sibling)
                {
                    wildcard.SetKeywords(defined, sibling, Schema, isElement);
                }
            }

            foreach (string key in wildcard.DisallowedNames)
            {
                int end = key.IndexOf((char)125);
                if (!wildcard.Allows(key.Substring(1, end - 1)))
                {
                    Error(el, "w-props-correct.4", "The name " + key + " in notQName would not be allowed anyway.");
                }
            }
        }

        return wildcard;
    }

    private Wildcard? ParseWildcardCore(XElement el, bool isElement)
    {
        var allowed = new List<string> { "id", "namespace", "processContents" };
        if (isElement)
        {
            allowed.AddRange(new[] { "minOccurs", "maxOccurs" });
        }

        if (Is11)
        {
            allowed.AddRange(new[] { "notNamespace", "notQName" });
        }

        CheckAttributes(el, allowed);
        CheckId(el);
        bool first = true;
        foreach (XElement child in el.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in " + el.Name.LocalName + ".");
            }

            first = false;
        }

        List<string>? disallowed = null;
        if (Is11 && el.Attribute("notQName") is { } notQName)
        {
            disallowed = new List<string>();
            foreach (string token in notQName.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token is "##defined" or "##definedSibling")
                {
                    // The keywords are recorded by ParseWildcard; they name no QName here.
                    continue;
                }

                int colon = token.IndexOf(':');
                string prefix = colon < 0 ? string.Empty : token.Substring(0, colon);
                string local = colon < 0 ? token : token.Substring(colon + 1);
                string? bound = colon < 0 ? el.GetDefaultNamespace().NamespaceName : prefix.Length == 0 ? null : el.GetNamespaceOfPrefix(prefix)?.NamespaceName;
                if (!IsNCName(local) || (colon >= 0 && !IsNCName(prefix)) || bound is null)
                {
                    Error(el, "s4s-att-invalid-value", "'" + token + "' is not a QName in scope.");
                    continue;
                }

                disallowed.Add(Wildcard.NameKey(bound, local));
            }
        }

        if (Is11 && el.Attribute("notNamespace") is { } notNamespace)
        {
            if (el.Attribute("namespace") is not null)
            {
                Error(el, "src-wildcard.1", "namespace and notNamespace cannot both be present.");
            }

            var excluded = new List<string>();
            foreach (string token in notNamespace.Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (token)
                {
                    case "##targetNamespace":
                        excluded.Add(Tns(el));
                        break;
                    case "##local":
                        excluded.Add(string.Empty);
                        break;
                    case "##any":
                    case "##other":
                        Error(el, "src-wildcard.1", "'" + token + "' is not allowed in notNamespace.");
                        break;
                    default:
                        CheckNamespaceToken(el, token);
                        excluded.Add(token);
                        break;
                }
            }

            return new Wildcard(NamespaceConstraintKind.Not, excluded, ParseProcessContents(el), disallowed);
        }

        ProcessContents process = ParseProcessContents(el);
        string text = ((string?)el.Attribute("namespace") ?? "##any").Trim();
        if (text == "##any")
        {
            return new Wildcard(NamespaceConstraintKind.Any, Array.Empty<string>(), process, disallowed);
        }

        if (text == "##other")
        {
            return new Wildcard(NamespaceConstraintKind.Not, new[] { Tns(el), string.Empty }, process, disallowed);
        }

        var namespaces = new List<string>();
        foreach (string token in text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token)
            {
                case "##targetNamespace":
                    namespaces.Add(Tns(el));
                    break;
                case "##local":
                    namespaces.Add(string.Empty);
                    break;
                case "##any":
                case "##other":
                    Error(el, "src-wildcard.1", "'" + token + "' cannot be combined with other namespace tokens.");
                    break;
                default:
                    CheckNamespaceToken(el, token);
                    namespaces.Add(token);
                    break;
            }
        }

        return new Wildcard(NamespaceConstraintKind.Set, namespaces, process, disallowed);
    }

    /// <summary>
    /// Reports a <c>namespace</c> or <c>notNamespace</c> token that is not a namespace name. The attribute is a list of
    /// <c>xs:anyURI</c> values and the four keywords (XSD 1.1 Part 1 §3.10.2); a token that starts with <c>##</c> and is no keyword,
    /// such as <c>##target</c> or <c>##anyAttribute</c>, is not a valid URI reference because a fragment cannot start with <c>#</c>.
    /// </summary>
    private void CheckNamespaceToken(XElement el, string token)
    {
        if (token.StartsWith("##", StringComparison.Ordinal))
        {
            Error(el, "s4s-att-invalid-value", "'" + token + "' is not a namespace name or one of the keywords ##any, ##other, ##local and ##targetNamespace.");
        }
    }

    private ProcessContents ParseProcessContents(XElement el)
    {
        ProcessContents process = ProcessContents.Strict;
        if (el.Attribute("processContents") is { } pc)
        {
            switch (pc.Value.Trim())
            {
                case "strict":
                    break;
                case "lax":
                    process = ProcessContents.Lax;
                    break;
                case "skip":
                    process = ProcessContents.Skip;
                    break;
                default:
                    Error(el, "s4s-att-invalid-value", "'" + pc.Value + "' is not a valid processContents.");
                    break;
            }
        }

        return process;
    }

    /// <summary>The complete attribute wildcard of a type or group: the intersection of its wildcards (XSD 1.1 Part 1 §3.4.2.5.3), the first one's {process contents} winning.</summary>
    private static Wildcard? IntersectAll(List<Wildcard> wildcards)
    {
        if (wildcards.Count == 0)
        {
            return null;
        }

        Wildcard result = wildcards[0];
        for (int i = 1; i < wildcards.Count; i++)
        {
            result = result.Intersect(wildcards[i]);
        }

        return result;
    }

    /// <summary>The wildcard of an extension: the union of the derived type's and its base's (§3.4.2.5.3).</summary>
    private Wildcard? ExtendWildcard(XElement at, Wildcard? own, Wildcard? baseWildcard)
    {
        if (own is null || baseWildcard is null)
        {
            return own ?? baseWildcard;
        }

        if (!Is11 && own.UnionNotExpressibleIn10(baseWildcard))
        {
            Error(at, "cos-aw-union", "XSD 1.0 cannot state the union of the extension's attribute wildcard and the base type's: one is ##other and the other allows no namespace but not the one ##other leaves out.");
        }

        return own.Union(baseWildcard);
    }

    private AttributeDeclaration? GetGlobalAttribute(XElement attribute)
    {
        if (_attributeDecls.TryGetValue(attribute, out AttributeDeclaration? done))
        {
            return done;
        }

        _attributeDecls[attribute] = null;
        string name = ((string?)attribute.Attribute("name") ?? string.Empty).Trim();
        AttributeDeclaration? decl = ParseAttributeDeclaration(attribute, name, Tns(attribute), isTopLevel: true);
        _attributeDecls[attribute] = decl;
        if (decl is not null)
        {
            Schema.Add(decl);
        }

        return decl;
    }

    private AttributeDeclaration? ParseAttributeDeclaration(XElement attribute, string name, string ns, bool isTopLevel)
    {
        var allowed = new List<string> { "id", "name", "type", "default", "fixed" };
        if (!isTopLevel)
        {
            allowed.AddRange(new[] { "form", "use" });
        }

        if (Is11)
        {
            allowed.Add("inheritable");
            if (!isTopLevel)
            {
                allowed.Add("targetNamespace");
            }
        }

        CheckAttributes(attribute, allowed);
        CheckId(attribute);
        if (ns == "http://www.w3.org/2001/XMLSchema-instance")
        {
            Error(attribute, "no-xsi", "An attribute declaration must not be in the xsi namespace.");
        }

        if (name == "xmlns")
        {
            Error(attribute, "no-xmlns", "An attribute must not be named 'xmlns'.");
        }

        XElement? local = null;
        bool first = true;
        foreach (XElement child in attribute.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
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

            first = false;
        }

        SimpleTypeDefinition? type = null;
        string? typeText = (string?)attribute.Attribute("type");
        if (typeText is not null)
        {
            if (local is not null)
            {
                Error(attribute, "src-attribute.4", "An attribute has a type attribute and a simpleType child.");
            }

            Resolution r = Resolve(attribute, typeText, out type, allowMissing: false);
            RejectDirectNotation(attribute, type);
            if (r == Resolution.Complex)
            {
                Error(attribute, "src-resolve", "The type of an attribute must be a simple type.");
            }
        }
        else if (local is not null)
        {
            type = BuildLocalSimpleType(local);
        }
        else
        {
            type = BuiltInSimpleTypes.AnySimpleType;
        }

        if (type is null)
        {
            return null;
        }

        CheckInheritableValue(attribute);
        var decl = new AttributeDeclaration(name, ns, type)
        {
            Default = (string?)attribute.Attribute("default"),
            Fixed = (string?)attribute.Attribute("fixed"),
            Inheritable = Is11 && TryParseBoolean((string?)attribute.Attribute("inheritable") ?? "false", out bool inheritable) && inheritable,
        };
        if (decl.Inheritable)
        {
            Schema.HasInheritable = true;
        }

        CheckAttributeValueConstraints(attribute, decl.Type, decl.Default, decl.Fixed);
        return decl;
    }

    private void CheckAttributeValueConstraints(XElement attribute, SimpleTypeDefinition type, string? defaultValue, string? fixedValue)
    {
        if (defaultValue is not null && fixedValue is not null)
        {
            Error(attribute, "src-attribute.1", "An attribute declaration has both default and fixed.");
            return;
        }

        string? value = defaultValue ?? fixedValue;
        if (value is null)
        {
            return;
        }

        _deferred.Add(() =>
        {
            if (!Is11 && IsIdType(type))
            {
                Error(attribute, "a-props-correct.3", "An attribute of type ID cannot have a default or fixed value.");
            }
            else
            {
                CheckValueAgainstType(attribute, type, value, "a-props-correct.2");
            }
        });
    }

    private static bool IsIdType(SimpleTypeDefinition type)
    {
        SimpleTypeDefinition? builtIn = type.NearestBuiltIn;
        return type.Variety == TypeVariety.Atomic && builtIn?.BuiltIn?.Code == TypeCodes.ID;
    }

    private AttributeUse? ParseAttributeUse(XElement attribute)
    {
        string? use = ((string?)attribute.Attribute("use"))?.Trim();
        AttributeUseKind kind = AttributeUseKind.Optional;
        if (use is not null)
        {
            switch (use)
            {
                case "optional":
                    break;
                case "required":
                    kind = AttributeUseKind.Required;
                    break;
                case "prohibited":
                    kind = AttributeUseKind.Prohibited;
                    break;
                default:
                    Error(attribute, "s4s-att-invalid-value", "'" + use + "' is not a valid use.");
                    break;
            }
        }

        AttributeDeclaration? decl;
        string? defaultValue = (string?)attribute.Attribute("default");
        string? fixedValue = (string?)attribute.Attribute("fixed");
        if (attribute.Attribute("ref") is { } reference)
        {
            CheckAttributes(attribute, "id", "ref", "use", "default", "fixed", "inheritable");
            CheckId(attribute);
            foreach (string forbidden in new[] { "name", "type", "form" })
            {
                if (attribute.Attribute(forbidden) is not null)
                {
                    Error(attribute, "src-attribute.3.1", "An attribute reference has a " + forbidden + ".");
                }
            }

            foreach (XElement child in attribute.Elements())
            {
                if (child.Name == XsNs + "annotation" && !child.ElementsBeforeSelf().Any())
                {
                    CheckAnnotation(child);
                }
                else
                {
                    Error(child, "src-attribute.3.2", "An attribute reference must be empty.");
                }
            }

            if (!TryResolveName(attribute, reference.Value, out string ns, out string local))
            {
                return null;
            }

            if (_attributeIndex.TryGetValue(CompiledSchema.Key(ns, local), out XElement? declaration))
            {
                decl = GetGlobalAttribute(declaration);
            }
            else if (!BuiltInAttributes.TryGet(ns, local, out decl))
            {
                if (IsUnloaded(ns))
                {
                    NotSupported("attribute reference that another document may declare (Phase 7, slice 6)");
                }
                else
                {
                    Error(attribute, "src-resolve", "No attribute named '" + reference.Value.Trim() + "' is declared.");
                }

                return null;
            }

            if (decl is null)
            {
                return null;
            }

            if (decl.Fixed is not null && fixedValue is not null && decl.Fixed != fixedValue)
            {
                Error(attribute, "au-props-correct.2", "The fixed value of an attribute use differs from its declaration.");
            }

            CheckAttributeValueConstraints(attribute, decl.Type, defaultValue, fixedValue);
        }
        else
        {
            string? name = ((string?)attribute.Attribute("name"))?.Trim();
            if (name is null)
            {
                Error(attribute, "src-attribute.3.1", "A local attribute needs a name or a ref.");
                return null;
            }

            if (!IsNCName(name))
            {
                Error(attribute, "s4s-att-invalid-value", "'" + name + "' is not an NCName.");
                return null;
            }

            string? form = ((string?)attribute.Attribute("form"))?.Trim();
            if (form is not null && form is not ("qualified" or "unqualified"))
            {
                Error(attribute, "s4s-att-invalid-value", "'" + form + "' is not a valid form.");
            }

            bool qualified = form is null ? AttributesQualified(attribute) : form == "qualified";
            decl = ParseAttributeDeclaration(attribute, name, LocalTargetNamespace(attribute) ?? (qualified ? Tns(attribute) : string.Empty), isTopLevel: false);
            if (decl is null)
            {
                return null;
            }
        }

        if (defaultValue is not null && kind != AttributeUseKind.Optional)
        {
            Error(attribute, "src-attribute.2", "An attribute with a default must have use 'optional'.");
        }

        if (Is11 && fixedValue is not null && kind == AttributeUseKind.Prohibited)
        {
            // XSD 1.1 only: a prohibited use may not carry a fixed value (msData attKb009, attKc009, attP029, attP031; "bug 14245").
            Error(attribute, "src-attribute.2", "An attribute with use 'prohibited' cannot have a fixed value in XSD 1.1.");
        }

        CheckInheritableValue(attribute);
        bool useInheritable = attribute.Attribute("ref") is not null && attribute.Attribute("inheritable") is { } inheritableAttribute && TryParseBoolean(inheritableAttribute.Value, out bool declared) ? declared : decl.Inheritable;
        if (useInheritable)
        {
            Schema.HasInheritable = true;
        }

        return new AttributeUse(decl, kind, defaultValue ?? decl.Default, fixedValue ?? decl.Fixed) { Inheritable = useInheritable };
    }

    private List<AttributeUse>? BuildAttributeGroup(XElement declaration)
    {
        if (_attributeGroupBuilt.TryGetValue(declaration, out List<AttributeUse>? done))
        {
            return done;
        }

        if (!_attributeGroupInProgress.Add(declaration))
        {
            if (!Is11)
            {
                Error(declaration, "ag-props-correct.3", "The attribute group '" + ((string?)declaration.Attribute("name")) + "' refers to itself.");
            }

            return null;
        }

        var uses = new List<AttributeUse>();
        var wild = new List<Wildcard>();
        try
        {
            CheckAttributes(declaration, "id", "name");
            CheckId(declaration);
            bool first = true;
            foreach (XElement child in declaration.Elements())
            {
                if (child.Name == XsNs + "annotation" && first)
                {
                    CheckAnnotation(child);
                }
                else if (!CollectAttributeChild(child, uses, wild))
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:attributeGroup.");
                }

                first = false;
            }

            CheckAttributeUses(declaration, uses, "ag-props-correct.2");
        }
        finally
        {
            _attributeGroupInProgress.Remove(declaration);
        }

        _attributeGroupWildcard[declaration] = IntersectAll(wild);
        _attributeGroupBuilt[declaration] = uses;
        return uses;
    }

    /// <summary>Adds the uses an <c>xs:attribute</c>, <c>xs:attributeGroup</c> reference or <c>xs:anyAttribute</c> child contributes. Returns false for any other element.</summary>
    private bool CollectAttributeChild(XElement child, List<AttributeUse> uses, List<Wildcard> wildcards)
    {
        // The content is (attribute | attributeGroup)*, anyAttribute?, assert* (XSD 1.1 Part 1 §3.4.2), so neither may follow xs:anyAttribute.
        // XSD 1.0 has the same order without the assertions (msData ctB121, ctE016, ctG077, ctH077).
        if (child.Name == XsNs + "attribute" || child.Name == XsNs + "attributeGroup")
        {
            if (child.ElementsBeforeSelf(XsNs + "anyAttribute").Any())
            {
                Error(child, "s4s-elt-invalid-content", "xs:" + child.Name.LocalName + " cannot follow xs:anyAttribute.");
            }
            else if (child.ElementsBeforeSelf(XsNs + "assert").Any())
            {
                Error(child, "s4s-elt-invalid-content", "xs:" + child.Name.LocalName + " cannot follow xs:assert.");
            }
        }

        if (child.Name == XsNs + "attribute")
        {
            AttributeUse? use = ParseAttributeUse(child);
            if (use is not null)
            {
                uses.Add(use);
            }

            return true;
        }

        if (child.Name == XsNs + "attributeGroup")
        {
            CheckAttributes(child, "id", "ref");
            CheckId(child);
            string? reference = (string?)child.Attribute("ref");
            if (reference is null)
            {
                Error(child, "s4s-att-must-appear", "An attribute group reference needs a ref.");
                return true;
            }

            // The content of a reference is an optional annotation, and nothing else (msData attgD037 to attgD039, annotB010).
            foreach (XElement inner in child.Elements())
            {
                if (inner.Name == XsNs + "annotation" && !inner.ElementsBeforeSelf().Any())
                {
                    CheckAnnotation(inner);
                }
                else
                {
                    Error(inner, "s4s-elt-invalid-content", "An attribute group reference may contain only one annotation.");
                }
            }

            if (!TryResolveName(child, reference, out string ns, out string local))
            {
                return true;
            }

            if (!_attributeGroupIndex.TryGetValue(CompiledSchema.Key(ns, local), out XElement? declaration))
            {
                if (IsUnloaded(ns))
                {
                    NotSupported("attribute group reference that another document may declare (Phase 7, slice 6)");
                }
                else
                {
                    Error(child, "src-resolve", "No attribute group named '" + reference.Trim() + "' is declared.");
                }

                return true;
            }

            List<AttributeUse>? group = BuildAttributeGroup(Original(child, declaration));
            if (group is not null && _attributeGroupWildcard.TryGetValue(declaration, out Wildcard? groupWildcard) && groupWildcard is not null)
            {
                wildcards.Add(groupWildcard);
            }

            if (group is not null)
            {
                // A prohibited attribute does not count among the uses an attribute group contributes: it does not remove the
                // attribute a restriction inherits (msData attZ015).
                foreach (AttributeUse use in group)
                {
                    if (use.Kind != AttributeUseKind.Prohibited)
                    {
                        uses.Add(use);
                    }
                }
            }

            return true;
        }

        if (child.Name == XsNs + "anyAttribute")
        {
            if (child.ElementsBeforeSelf(XsNs + "anyAttribute").Any())
            {
                Error(child, "s4s-elt-invalid-content.1", "Only one xs:anyAttribute is allowed in a content.");
            }

            Wildcard? attributeWildcard = ParseWildcard(child, isElement: false);
            if (attributeWildcard is not null)
            {
                wildcards.Insert(0, attributeWildcard);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Adds the attribute group that the schema document's <c>defaultAttributes</c> names, as if the complex type that contains
    /// <paramref name="inside"/> had an <c>xs:attributeGroup</c> reference to it after its other attribute children, unless the type
    /// has <c>defaultAttributesApply="false"</c> (XSD 1.1 Part 1 §3.4.2.4 and §3.4.2.5). For a type that an <c>xs:override</c> replaces, the schema is\n    /// the overridden document, whose <c>defaultAttributes</c> applies (§4.2.5).
    /// </summary>
    private void AddDefaultAttributeGroup(XElement inside, List<AttributeUse> uses, List<Wildcard> wildcards)
    {
        XElement? type = inside.AncestorsAndSelf(XsNs + "complexType").FirstOrDefault();
        DocContext context = DefaultsContext(inside);
        XElement schema = context.Root;
        if (!Is11 || type is null || schema.Attribute("defaultAttributes") is not { } defaultGroup)
        {
            return;
        }

        if (type.Attribute("defaultAttributesApply") is { } apply)
        {
            if (!TryParseBoolean(apply.Value, out bool applies))
            {
                Error(type, "s4s-att-invalid-value", "defaultAttributesApply must be a boolean.");
                return;
            }

            if (!applies)
            {
                return;
            }
        }

        // The reference is resolved with the namespace declarations of the xs:schema element that names the group, and as
        // part of that document, so it sits in a stand-in document whose root has the same context.
        var reference = new XElement(XsNs + "attributeGroup", new XAttribute("ref", defaultGroup.Value));
        var root = new XElement(schema.Name, schema.Attributes().Where(a => a.IsNamespaceDeclaration), reference);
        _ = new XDocument(root);
        _contexts[root] = context;
        try
        {
            CollectAttributeChild(reference, uses, wildcards);
        }
        finally
        {
            _contexts.Remove(root);
        }
    }

    private void CheckAttributeUses(XElement at, List<AttributeUse> uses, string code)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool seenId = false;
        foreach (AttributeUse use in uses)
        {
            AttributeDeclaration d = use.Declaration;
            if (!seen.Add(CompiledSchema.Key(d.TargetNamespace, d.Name)))
            {
                Error(at, code, "Two attribute uses have the name '" + d.Name + "'.");
            }

            if (!Is11 && IsIdType(d.Type))
            {
                if (seenId && use.Kind != AttributeUseKind.Prohibited)
                {
                    Error(at, "ct-props-correct.5", "A type has more than one attribute of type ID.");
                }

                seenId = use.Kind != AttributeUseKind.Prohibited || seenId;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Complex types
    // ------------------------------------------------------------------------------------------------------------

    private ComplexTypeDefinition BuildComplexType(XElement element, bool isTopLevel)
    {
        if (_complexBuilt.TryGetValue(element, out ComplexTypeDefinition? shell))
        {
            return shell;
        }

        string? name = isTopLevel ? ((string?)element.Attribute("name") ?? string.Empty).Trim() : null;
        shell = new ComplexTypeDefinition(name, isTopLevel ? Tns(element) : null);
        _complexBuilt[element] = shell;
        CompleteComplexType(shell, element, isTopLevel);

        return shell;
    }

    private Resolution ResolveBase(ComplexTypeDefinition type, XElement scope, string text, out SimpleTypeDefinition? simple, out ComplexTypeDefinition? complex, out bool circular)
    {
        _completing.Add(type);
        try
        {
            Resolution r = Resolve(scope, text, out simple, out complex, allowMissing: false);
            circular = complex is not null && _completing.Contains(complex);
            return r;
        }
        finally
        {
            _completing.Remove(type);
        }
    }


    private void CompleteComplexType(ComplexTypeDefinition type, XElement element, bool isTopLevel)
    {
        var allowed = new List<string> { "id", "mixed" };
        if (isTopLevel)
        {
            allowed.AddRange(new[] { "name", "abstract", "final", "block" });
        }

        if (Is11)
        {
            allowed.Add("defaultAttributesApply");
        }

        CheckAttributes(element, allowed);
        CheckId(element);
        if (!isTopLevel && element.Attribute("name") is not null)
        {
            Error(element, "s4s-att-not-allowed", "A local complex type must not have a name.");
        }

        bool mixed = false;
        if (element.Attribute("mixed") is { } mixedAttribute && !TryParseBoolean(mixedAttribute.Value, out mixed))
        {
            Error(element, "s4s-att-invalid-value", "'" + mixedAttribute.Value + "' is not a boolean.");
        }

        if (element.Attribute("abstract") is { } abstractAttribute)
        {
            if (TryParseBoolean(abstractAttribute.Value, out bool isAbstract))
            {
                type.IsAbstract = isAbstract;
            }
            else
            {
                Error(element, "s4s-att-invalid-value", "'" + abstractAttribute.Value + "' is not a boolean.");
            }
        }

        DerivationSet blockSet = element.Attribute("block") is not null ? CheckDerivationTokens(element, "block", "extension", "restriction") ?? DerivationSet.None : ParseDerivationTokens((string?)Ctx(element).Root.Attribute("blockDefault") ?? string.Empty, out _) & (DerivationSet.Extension | DerivationSet.Restriction);
        if (isTopLevel)
        {
            type.Block = blockSet;
        }

        if (isTopLevel)
        {
            if (element.Attribute("final") is not null)
            {
                type.Final = CheckDerivationTokens(element, "final", "extension", "restriction") ?? DerivationSet.None;
            }
            else if (Ctx(element).FinalDefault.Length > 0)
            {
                type.Final = ParseDerivationTokens(Ctx(element).FinalDefault, out _) & (DerivationSet.Extension | DerivationSet.Restriction);
            }
        }

        // Content: annotation?, then simpleContent | complexContent | (particle?, attributes*, anyAttribute?, assert*).
        var children = element.Elements().ToList();
        int index = 0;
        if (children.Count > 0 && children[0].Name == XsNs + "annotation")
        {
            CheckAnnotation(children[0]);
            index = 1;
        }

        if (index < children.Count && (children[index].Name == XsNs + "simpleContent" || children[index].Name == XsNs + "complexContent"))
        {
            if (index + 1 < children.Count)
            {
                Error(children[index + 1], "s4s-elt-invalid-content", "Nothing may follow xs:" + children[index].Name.LocalName + ".");
            }

            if (children[index].Name == XsNs + "simpleContent")
            {
                CompleteSimpleContent(type, children[index]);
            }
            else
            {
                CompleteComplexContent(type, children[index], mixed, element);
            }

            return;
        }

        Particle? particle = null;
        XElement? openElement = null;
        if (Is11 && index < children.Count && children[index].Name == XsNs + "openContent")
        {
            openElement = children[index];
            index++;
        }

        if (index < children.Count && IsParticleElement(children[index]))
        {
            particle = ParseParticle(children[index], ParticleContext.Top);
            index++;
        }

        var uses = new List<AttributeUse>();
        var wild = new List<Wildcard>();
        for (; index < children.Count; index++)
        {
            XElement child = children[index];
            if (!CollectAttributeChild(child, uses, wild))
            {
                if (Is11 && child.Name == XsNs + "assert")
                {
                    ParseTypeAssertion(type, child);
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:complexType.");
                }
            }
        }

        AddDefaultAttributeGroup(element, uses, wild);
        SetContent(type, particle, mixed);
        type.Open = EffectiveOpenContent(element, openElement, type);
        type.AttributeWildcard = IntersectAll(wild);
        type.Attributes.AddRange(uses);
        FinishComplexType(type, element);
    }

    private static bool IsParticleElement(XElement e) =>
        e.Name.Namespace == XsNs && e.Name.LocalName is "group" or "all" or "choice" or "sequence";

    private void SetContent(ComplexTypeDefinition type, Particle? particle, bool mixed)
    {
        type.Particle = particle;
        // While a group is being built it is incomplete, so an apparently empty model proves nothing.
        bool empty = _groupInProgress.Count == 0 && ContentModel.Build(particle) is CmEmpty;
        type.Content = mixed ? ContentKind.Mixed : empty ? ContentKind.Empty : ContentKind.ElementOnly;
        if (empty)
        {
            type.Particle = null;
        }
    }

    /// <summary>Checks the constraints that need the finished content model and attribute uses.</summary>
    private void FinishComplexType(ComplexTypeDefinition type, XElement at)
    {
        CheckAttributeUses(at, type.Attributes, "ct-props-correct.4");
        if (type.Particle is null)
        {
            return;
        }

        Particle particle = type.Particle;
        _deferred.Add(() =>
        {
            type.Model = ContentModel.Build(particle);
            // XSD 1.1 still forbids two elements competing for one name (saxon subsgroup902, 903; sg-abstract-upa) but lets an element and a wildcard overlap (Part 1 §3.8.6).
            string? ambiguous = ContentModel.FindAmbiguity(type.Model, elementMayOverlapWildcard: Is11);
            if (ambiguous is not null)
            {
                Error(at, "cos-nonambig", "The content model of " + type.DisplayName + " is ambiguous on the element '" + ambiguous + "'.");
            }

            var byName = new Dictionary<string, ElementDeclaration>(StringComparer.Ordinal);
            CheckElementConsistency(particle, byName, at);
            if (Is11)
            {
                CheckAllWildcards(particle, at);
                var locals = new List<ElementDeclaration>();
                var wildcards = new List<Wildcard>();
                CollectElementsAndWildcards(particle, locals, wildcards);
                CheckWildcardConsistency(locals, wildcards, at);
            }
        });
    }

    /// <summary>Whether two declarations have alike type tables: the same alternatives in order (same test text, same type) and the same default (XSD 1.1 Part 1 §3.3.6 cos-element-consistent.3).</summary>
    private static bool SameTypeTable(ElementDeclaration a, ElementDeclaration b)
    {
        if (a.Alternatives.Count != b.Alternatives.Count || (a.DefaultAlternative is null) != (b.DefaultAlternative is null))
        {
            return false;
        }

        for (int i = 0; i < a.Alternatives.Count; i++)
        {
            if (!SameAlternative(a.Alternatives[i], b.Alternatives[i]))
            {
                return false;
            }
        }

        return a.DefaultAlternative is null || SameAlternative(a.DefaultAlternative, b.DefaultAlternative!);
    }

    private static bool SameAlternative(TypeAlternative x, TypeAlternative y) =>
        string.Equals(x.Test?.Text, y.Test?.Text, StringComparison.Ordinal) && ReferenceEquals(x.SimpleType, y.SimpleType) && ReferenceEquals(x.ComplexType, y.ComplexType);

    private void CheckElementConsistency(Particle particle, Dictionary<string, ElementDeclaration> byName, XElement at)
    {
        if (particle.Term is ElementDeclaration head)
        {
            // An element that heads a substitution group stands for its members too, so a member must agree with any
            // same-named declaration elsewhere in the model (Part 1 §3.8.6 Element Declarations Consistent; saxon subsgroup901).
            CheckDeclarationConsistency(head, byName, at);
            foreach (ElementDeclaration member in head.Members)
            {
                CheckDeclarationConsistency(member, byName, at);
            }

            return;
        }

        if (particle.Term is not ModelGroup group)
        {
            return;
        }

        foreach (Particle child in group.Particles)
        {
            CheckElementConsistency(child, byName, at);
        }
    }

    private static void CollectElementsAndWildcards(Particle particle, List<ElementDeclaration> locals, List<Wildcard> wildcards)
    {
        switch (particle.Term)
        {
            case ElementDeclaration declaration:
                locals.Add(declaration);
                break;
            case Wildcard wildcard when wildcard.ProcessContents != ProcessContents.Skip:
                wildcards.Add(wildcard);
                break;
            case ModelGroup group:
                foreach (Particle child in group.Particles)
                {
                    CollectElementsAndWildcards(child, locals, wildcards);
                }

                break;
        }
    }

    /// <summary>A strict or lax wildcard that could match a global element must find the same type table as a like-named element of the model (XSD 1.1 Part 1 §3.8.6 Element Declarations Consistent; saxon wild078, wild079, wild081). Types are checked dynamically, not here.</summary>
    private void CheckWildcardConsistency(List<ElementDeclaration> locals, List<Wildcard> wildcards, XElement at)
    {
        if (wildcards.Count == 0)
        {
            return;
        }

        foreach (ElementDeclaration local in locals)
        {
            if (!_elementIndex.TryGetValue(CompiledSchema.Key(local.TargetNamespace ?? string.Empty, local.Name), out XElement? element) || !_elementDecls.TryGetValue(element, out ElementDeclaration? global) || ReferenceEquals(global, local))
            {
                continue;
            }

            foreach (Wildcard wildcard in wildcards)
            {
                if (wildcard.Allows(local.TargetNamespace ?? string.Empty, local.Name) && !SameTypeTable(local, global))
                {
                    Error(at, "cos-element-consistent", "A wildcard can match the global element '" + local.Name + "', whose type table differs from that of the element of the same name in this content model.");
                    return;
                }
            }
        }
    }

    /// <summary>Two wildcards of one xs:all group may not accept the same name; XSD 1.1 Part 1 §3.8.6 cos-nonambig applies to an xs:all group as to any other (saxon all243).</summary>
    private void CheckAllWildcards(Particle particle, XElement at)
    {
        if (particle.Term is not ModelGroup group)
        {
            return;
        }

        if (group.Compositor == Compositor.All)
        {
            for (int i = 0; i < group.Particles.Count; i++)
            {
                for (int j = i + 1; j < group.Particles.Count; j++)
                {
                    string? clash = ContentModel.FindOverlap(ContentModel.Build(group.Particles[i]), ContentModel.Build(group.Particles[j]), wildcardsOnly: true);
                    if (clash is not null)
                    {
                        Error(at, "cos-nonambig", "Two wildcards of one xs:all group accept the same name.");
                        return;
                    }
                }
            }
        }

        foreach (Particle child in group.Particles)
        {
            CheckAllWildcards(child, at);
        }
    }

    private void CheckDeclarationConsistency(ElementDeclaration decl, Dictionary<string, ElementDeclaration> byName, XElement at)
    {
        string key = CompiledSchema.Key(decl.TargetNamespace, decl.Name);
        if (!byName.TryGetValue(key, out ElementDeclaration? other))
        {
            byName[key] = decl;
        }
        else if (!ReferenceEquals(other, decl) && (!ReferenceEquals(other.SimpleType, decl.SimpleType) || !ReferenceEquals(other.ComplexType, decl.ComplexType)))
        {
            Error(at, "cos-element-consistent", "Two elements named '" + decl.Name + "' in one content model have different types.");
        }
        else if (!ReferenceEquals(other, decl) && !SameTypeTable(other, decl))
        {
            Error(at, "cos-element-consistent", "Two elements named '" + decl.Name + "' in one content model have different type tables.");
        }
    }

    private void CompleteSimpleContent(ComplexTypeDefinition type, XElement content)
    {
        CheckAttributes(content, "id");
        CheckId(content);
        var children = content.Elements().ToList();
        int index = 0;
        if (children.Count > 0 && children[0].Name == XsNs + "annotation")
        {
            CheckAnnotation(children[0]);
            index = 1;
        }

        if (index >= children.Count || (children[index].Name != XsNs + "extension" && children[index].Name != XsNs + "restriction"))
        {
            Error(content, "s4s-elt-must-match", "xs:simpleContent needs an extension or a restriction.");
            return;
        }

        XElement derivation = children[index];
        if (index + 1 < children.Count)
        {
            Error(children[index + 1], "s4s-elt-invalid-content", "Nothing may follow xs:" + derivation.Name.LocalName + " in xs:simpleContent (msData ctC010, ctC011).");
        }

        if (derivation.Name == XsNs + "restriction")
        {
            CompleteSimpleRestriction(type, content, derivation);
            return;
        }

        CheckAttributes(derivation, "id", "base");
        CheckId(derivation);
        string? baseText = (string?)derivation.Attribute("base");
        if (baseText is null)
        {
            Error(derivation, "s4s-att-must-appear", "xs:extension needs a base.");
            return;
        }

        Resolution r = ResolveBase(type, derivation, baseText, out SimpleTypeDefinition? simpleBase, out ComplexTypeDefinition? complexBase, out bool circular);
        var uses = new List<AttributeUse>();
        var wild = new List<Wildcard>();
        if (r == Resolution.Found && simpleBase is not null)
        {
            type.SimpleContent = simpleBase;
            if ((simpleBase.Final & DerivationSet.Extension) != 0)
            {
                Error(derivation, "cos-ct-extends.1.1", "The base type is final for extension.");
            }
        }
        else if (r == Resolution.Complex && complexBase is not null)
        {
            if (complexBase.IsAnyType || circular)
            {
                if (circular)
                {
                    Error(derivation, "ct-props-correct.3", "The type " + type.DisplayName + " is derived from itself.");
                }
                else
                {
                    Error(derivation, "cos-ct-extends.1.4.3.1", "The base of a simple content extension must have simple content.");
                }

                return;
            }

            if (complexBase.Content != ContentKind.Simple)
            {
                Error(derivation, "cos-ct-extends.1.4.3.2.1", "The base of a simple content extension must have simple content.");
                return;
            }

            if ((complexBase.Final & DerivationSet.Extension) != 0)
            {
                Error(derivation, "cos-ct-extends.1.1", "The base type is final for extension.");
            }

            type.SimpleContent = complexBase.SimpleContent;
            type.Base = complexBase;
            type.DerivedBy = ComplexDerivation.Extension;
            uses.AddRange(complexBase.Attributes);
        }
        else
        {
            return;
        }

        type.Content = ContentKind.Simple;
        bool first = true;
        foreach (XElement child in derivation.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (!CollectAttributeChild(child, uses, wild))
            {
                if (Is11 && child.Name == XsNs + "assert")
                {
                    ParseTypeAssertion(type, child);
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:extension.");
                }
            }

            first = false;
        }

        AddDefaultAttributeGroup(derivation, uses, wild);
        type.AttributeWildcard = ExtendWildcard(derivation, IntersectAll(wild), type.Base?.AttributeWildcard);
        type.Attributes.AddRange(uses);
        FinishComplexType(type, content);
    }

    private void CompleteComplexContent(ComplexTypeDefinition type, XElement content, bool typeMixed, XElement typeElement)
    {
        CheckAttributes(content, "id", "mixed");
        CheckId(content);
        bool mixed = typeMixed;
        if (content.Attribute("mixed") is { } mixedAttribute)
        {
            if (!TryParseBoolean(mixedAttribute.Value, out bool contentMixed))
            {
                Error(content, "s4s-att-invalid-value", "'" + mixedAttribute.Value + "' is not a boolean.");
            }
            else
            {
                if (typeElement.Attribute("mixed") is not null && contentMixed != typeMixed)
                {
                    Error(content, "src-ct.4", "The mixed attributes of xs:complexType and xs:complexContent differ.");
                }

                mixed = contentMixed;
            }
        }

        var children = content.Elements().ToList();
        int index = 0;
        if (children.Count > 0 && children[0].Name == XsNs + "annotation")
        {
            CheckAnnotation(children[0]);
            index = 1;
        }

        if (index >= children.Count || (children[index].Name != XsNs + "extension" && children[index].Name != XsNs + "restriction"))
        {
            Error(content, "s4s-elt-must-match", "xs:complexContent needs an extension or a restriction.");
            return;
        }

        XElement derivation = children[index];
        if (derivation.Name == XsNs + "restriction")
        {
            CompleteComplexRestriction(type, content, derivation, mixed, index, children);
            return;
        }

        CheckAttributes(derivation, "id", "base");
        CheckId(derivation);
        string? baseText = (string?)derivation.Attribute("base");
        if (baseText is null)
        {
            Error(derivation, "s4s-att-must-appear", "xs:extension needs a base.");
            return;
        }

        Resolution r = ResolveBase(type, derivation, baseText, out SimpleTypeDefinition? simpleBase, out ComplexTypeDefinition? complexBase, out bool circular);
        if (r == Resolution.Found && simpleBase is not null)
        {
            Error(derivation, "src-ct.1", "The base of a complex content extension must be a complex type.");
            return;
        }

        if (r != Resolution.Complex || complexBase is null)
        {
            return;
        }

        if (circular)
        {
            Error(derivation, "ct-props-correct.3", "The type " + type.DisplayName + " is derived from itself.");
            return;
        }

        if ((complexBase.Final & DerivationSet.Extension) != 0)
        {
            Error(derivation, "cos-ct-extends.1.1", "The base type " + complexBase.DisplayName + " is final for extension.");
        }

        int next = index + 1;
        if (next < children.Count)
        {
            Error(children[next], "s4s-elt-invalid-content", "Nothing may follow xs:extension.");
        }

        var derivedChildren = derivation.Elements().ToList();
        int i = 0;
        if (derivedChildren.Count > 0 && derivedChildren[0].Name == XsNs + "annotation")
        {
            CheckAnnotation(derivedChildren[0]);
            i = 1;
        }

        Particle? own = null;
        XElement? openElement = null;
        if (Is11 && i < derivedChildren.Count && derivedChildren[i].Name == XsNs + "openContent")
        {
            openElement = derivedChildren[i];
            i++;
        }

        if (i < derivedChildren.Count && IsParticleElement(derivedChildren[i]))
        {
            own = ParseParticle(derivedChildren[i], ParticleContext.Top);
            i++;
        }

        var uses = new List<AttributeUse>(complexBase.Attributes);
        var wild = new List<Wildcard>();
        for (; i < derivedChildren.Count; i++)
        {
            XElement child = derivedChildren[i];
            if (!CollectAttributeChild(child, uses, wild))
            {
                if (Is11 && child.Name == XsNs + "assert")
                {
                    ParseTypeAssertion(type, child);
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:extension.");
                }
            }
        }

        AddDefaultAttributeGroup(derivation, uses, wild);
        type.Base = complexBase;
        type.DerivedBy = ComplexDerivation.Extension;
        bool ownEmpty = ContentModel.Build(own) is CmEmpty;
        if (complexBase.Content == ContentKind.Simple)
        {
            if (Is11)
            {
                // XSD 1.0 accepts an empty complex content extension of a simple content type; XSD 1.1 does not (msData particlesZ031).
                Error(derivation, "cos-ct-extends.1.4.3.2", "A complex content extension cannot extend a type with simple content.");
                return;
            }

            if (!ownEmpty)
            {
                Error(derivation, "cos-ct-extends.1.4.3.2", "A complex content extension cannot add element content to a type with simple content.");
                return;
            }

            type.Content = ContentKind.Simple;
            type.SimpleContent = complexBase.SimpleContent;
            type.AttributeWildcard = ExtendWildcard(derivation, IntersectAll(wild), complexBase.AttributeWildcard);
            type.Attributes.AddRange(uses);
            FinishComplexType(type, content);
            return;
        }

        bool baseHasParticle = complexBase.Particle is not null && !(complexBase.Particle.Term is ModelGroup { Particles.Count: 0 });
        if (ownEmpty && mixed && baseHasParticle && complexBase.Content != ContentKind.Mixed)
        {
            // mixed="true" makes the explicit content type mixed even without a particle, so it must match the base (msData ctF008).
            Error(derivation, "cos-ct-extends.1.4.3.2.2.1", "A type and its extension must both be mixed or both element-only.");
        }

        if (!ownEmpty && baseHasParticle)
        {
            if ((complexBase.Content == ContentKind.Mixed) != mixed)
            {
                Error(derivation, "cos-ct-extends.1.4.3.2.2.1", "A type and its extension must both be mixed or both element-only.");
            }

            ModelGroup? baseAll = complexBase.Particle!.Term is ModelGroup { Compositor: Compositor.All } b ? b : null;
            ModelGroup? ownAll = own!.Term is ModelGroup { Compositor: Compositor.All } o ? o : null;
            if (baseAll is not null && ownAll is not null && Is11)
            {
                // XSD 1.1 Part 1 §3.4.2.3.3 clause 4.2.3.2: two xs:all groups combine into one, the extension's minOccurs and maxOccurs 1.
                if (complexBase.Particle.Min != own.Min || complexBase.Particle.Max != 1 || own.Max != 1)
                {
                    Error(derivation, "cos-ct-extends.1.4.3.2.2.3", "An xs:all extension of an xs:all group needs the same minOccurs as the base and maxOccurs 1.");
                }

                // Substitution group members are known only once every group is computed, so the names are compared then.
                _deferred.Add(() =>
                {
                    string? overlap = ContentModel.FindOverlap(ContentModel.Build(new Particle(1, 1, baseAll)), ContentModel.Build(new Particle(1, 1, ownAll)));
                    if (overlap is not null)
                    {
                        Error(derivation, "cos-ct-extends.1.4.3.2.2.3", "The xs:all groups of a type and its extension both accept '" + overlap + "'.");
                    }
                });

                var merged = new ModelGroup(Compositor.All);
                merged.Particles.AddRange(baseAll.Particles);
                merged.Particles.AddRange(ownAll.Particles);
                SetContent(type, new Particle(own.Min, 1, merged), mixed);
            }
            else if (baseAll is not null || ownAll is not null)
            {
                // An xs:all group may only be the whole content model (cos-all-limited), so it cannot join the sequence that an extension makes.
                Error(derivation, "cos-all-limited.1.2", "An extension that involves an xs:all group must extend an xs:all group with another one (XSD 1.1 only).");
            }
            else
            {
                var sequence = new ModelGroup(Compositor.Sequence);
                sequence.Particles.Add(complexBase.Particle);
                sequence.Particles.Add(own);
                SetContent(type, new Particle(1, 1, sequence), mixed);
            }
        }
        else if (!ownEmpty)
        {
            if (own!.Term is ModelGroup { Compositor: Compositor.All } && complexBase.Content == ContentKind.Mixed)
            {
                // A mixed base with no element content has an empty sequence as its particle (§3.4.2.3.3), so the extension would put an xs:all in a sequence.
                Error(derivation, "cos-all-limited.1.2", "An xs:all extension of a mixed type with empty content would nest the xs:all group in a sequence.");
            }

            SetContent(type, own, mixed);
        }
        else
        {
            // No own content: the content type is the base type's (XSD 1.1 Part 1 §3.4.2).
            SetContent(type, complexBase.Particle, complexBase.Content == ContentKind.Mixed);
        }

        OpenContent? ownOpen = EffectiveOpenContent(derivation, openElement, type);
        if (ownOpen is not null)
        {
            CheckOpenContentExtension(derivation, ownOpen, complexBase.Open);
        }

        type.Open = ExtendOpenContent(ownOpen, complexBase.Open);
        type.AttributeWildcard = ExtendWildcard(derivation, IntersectAll(wild), complexBase.AttributeWildcard);
        type.Attributes.AddRange(uses);
        FinishComplexType(type, content);
    }
}
