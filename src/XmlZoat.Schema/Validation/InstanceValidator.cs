using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Validation;

/// <summary>
/// Validates an instance document against a compiled schema (XSD 1.1 Part 1 §3.3.4 "Element Locally Valid (Element)",
/// §3.4.4 "Element Locally Valid (Complex Type)", §3.2.4 attributes, §3.17.6 "Validation Root Valid" for ID and IDREF).
/// The walk uses an explicit frame stack, so document depth cannot overflow the call stack. Constraints the validator
/// does not model yet (xsi:type, xsi:nil, wildcards, identity constraints) report <see cref="ValidationOutcome.Unknown"/>.
/// </summary>
internal static class InstanceValidator
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";

    /// <summary>Validates the document at <paramref name="path"/>.</summary>
    public static ValidationResult ValidateFile(CompiledSchema schema, string path, XsdVersion version)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using FileStream stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, settings, new Uri(Path.GetFullPath(path)).AbsoluteUri);
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            return new ValidationResult(ValidationOutcome.Unknown, "The instance is not readable: " + e.Message);
        }

        return Validate(schema, document, version);
    }

    /// <summary>Validates <paramref name="document"/>.</summary>
    public static ValidationResult Validate(CompiledSchema schema, XDocument document, XsdVersion version) =>
        new Run(schema, version).Validate(document);

    private sealed class Frame
    {
        public Frame(XElement element, ComplexTypeDefinition type, ContentModelNode state)
        {
            Element = element;
            Type = type;
            State = state;
            Next = element.FirstNode;
        }

        public XElement Element { get; }

        public ComplexTypeDefinition Type { get; }

        public ContentModelNode State { get; set; }

        public XNode? Next { get; set; }
    }

    private sealed class Run
    {
        private readonly CompiledSchema _schema;
        private readonly SimpleTypeValidator _simple;
        private readonly XsdVersion _version;
        private readonly Stack<Frame> _frames = new();
        private readonly Dictionary<string, XElement> _ids = new(StringComparer.Ordinal);
        private readonly bool _multipleIds;
        private readonly List<string> _idrefs = new();
        private readonly bool _checkIdrefs;
        private bool _unknown;
        private string? _unknownReason;

        public Run(CompiledSchema schema, XsdVersion version)
        {
            _schema = schema;
            _simple = new SimpleTypeValidator(version);
            _version = version;
            _checkIdrefs = version == XsdVersion.Xsd10;
            _multipleIds = version != XsdVersion.Xsd10;
        }

        public ValidationResult Validate(XDocument document)
        {
            XElement? root = document.Root;
            if (root is null)
            {
                return ValidationResult.Invalid("The document has no element.");
            }

            ElementDeclaration? declaration = _schema.FindElement(root.Name.NamespaceName, root.Name.LocalName);
            if (declaration is null)
            {
                if (root.Attribute(Xsi + "type") is { } rootType)
                {
                    ValidationResult? typed = EnterByXsiType(root, rootType.Value);
                    return typed ?? Finish();
                }

                // A location hint may name a schema that declares it; hints are not followed yet.
                return HasXsiAttribute(root)
                    ? Unknown("The element may be declared by a schema named in xsi:schemaLocation.")
                    : ValidationResult.Invalid("No element declaration for " + root.Name + ".");
            }

            if (declaration.IsAbstract)
            {
                return ValidationResult.Invalid("The element " + root.Name + " is abstract.");
            }

            ValidationResult? failure = Enter(root, declaration);
            return failure ?? Finish();
        }

        private ValidationResult Finish()
        {
            ValidationResult? failure = null;
            while (failure is null && _frames.Count > 0)
            {
                failure = Advance(_frames.Peek());
            }

            if (failure is { } f)
            {
                return f;
            }

            if (_duplicateId is not null)
            {
                return ValidationResult.Invalid("The ID '" + _duplicateId + "' is not unique.");
            }

            foreach (string reference in _checkIdrefs ? _idrefs : new List<string>())
            {
                if (!_ids.ContainsKey(reference))
                {
                    return ValidationResult.Invalid("The IDREF '" + reference + "' matches no ID.");
                }
            }

            return _unknown ? new ValidationResult(ValidationOutcome.Unknown, _unknownReason) : new ValidationResult(ValidationOutcome.Valid);
        }

        private static ValidationResult Unknown(string reason) => new(ValidationOutcome.Unknown, reason);

        private static bool HasXsiTypeOrNil(XElement e)
        {
            foreach (XAttribute a in e.Attributes())
            {
                if (a.Name.Namespace == Xsi && (a.Name.LocalName == "type" || a.Name.LocalName == "nil"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasXsiAttribute(XElement e)
        {
            foreach (XAttribute a in e.Attributes())
            {
                if (a.Name.Namespace == Xsi)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsWhitespace(string s)
        {
            foreach (char c in s)
            {
                if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Starts validating <paramref name="element"/> against <paramref name="declaration"/>; null means no failure yet.</summary>
        private ValidationResult? Enter(XElement element, ElementDeclaration declaration)
        {
            if (!declaration.IsSupported)
            {
                return Unknown("The element declaration for " + element.Name.LocalName + " is not modelled yet.");
            }

            if (declaration.IsAbstract)
            {
                return ValidationResult.Invalid("The element " + element.Name.LocalName + " is abstract.");
            }

            SimpleTypeDefinition? simple = declaration.SimpleType;
            ComplexTypeDefinition? complex = declaration.ComplexType;
            if (element.Attribute(Xsi + "type") is { } xsiType)
            {
                ValidationResult? failure = ResolveXsiType(element, xsiType.Value, out SimpleTypeDefinition? actualSimple, out ComplexTypeDefinition? actualComplex);
                if (failure is not null)
                {
                    return failure;
                }

                string? reason = CheckSubstitutable(declaration, simple, complex, actualSimple, actualComplex);
                if (reason is not null)
                {
                    return ValidationResult.Invalid(reason);
                }

                simple = actualSimple;
                complex = actualComplex;
            }

            return EnterTyped(element, declaration, simple, complex);
        }

        /// <summary>Validates an element that has no declaration but names its type in <c>xsi:type</c> (XSD 1.1 Part 1 §3.3.4.5).</summary>
        private ValidationResult? EnterByXsiType(XElement element, string typeName)
        {
            ValidationResult? failure = ResolveXsiType(element, typeName, out SimpleTypeDefinition? simple, out ComplexTypeDefinition? complex);
            return failure ?? EnterTyped(element, null, simple, complex);
        }

        private ValidationResult? ResolveXsiType(XElement element, string value, out SimpleTypeDefinition? simple, out ComplexTypeDefinition? complex)
        {
            simple = null;
            complex = null;
            string qname = value.Trim();
            int colon = qname.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : qname.Substring(0, colon);
            string local = colon < 0 ? qname : qname.Substring(colon + 1);
            if (local.Length == 0 || (colon >= 0 && prefix.Length == 0) || qname.IndexOf(':', colon + 1 > 0 ? colon + 1 : 0) >= 0)
            {
                return ValidationResult.Invalid("xsi:type '" + qname + "' is not a QName.");
            }

            string? ns = colon < 0 ? element.GetDefaultNamespace().NamespaceName : element.GetNamespaceOfPrefix(prefix)?.NamespaceName;
            if (ns is null)
            {
                return ValidationResult.Invalid("The prefix of xsi:type '" + qname + "' is not bound.");
            }

            if (ns == SchemaNamespace)
            {
                if (BuiltInSimpleTypes.TryGet(local, _version, out simple))
                {
                    return null;
                }

                if (BuiltInSimpleTypes.IsComplexBuiltIn(local))
                {
                    complex = ComplexTypeDefinition.AnyType;
                    return null;
                }
            }
            else
            {
                simple = _schema.FindSimpleType(ns, local);
                complex = simple is null ? _schema.FindComplexType(ns, local) : null;
                if (simple is not null || complex is not null)
                {
                    return null;
                }
            }

            return DocumentHasLocationHints(element)
                ? Unknown("xsi:type '" + qname + "' may be declared by a schema named in xsi:schemaLocation.")
                : ValidationResult.Invalid("xsi:type '" + qname + "' names no type of the schema.");
        }

        /// <summary>Whether the type named by <c>xsi:type</c> may stand in for the declared type (XSD 1.1 Part 1 §3.3.4.3 "Type Derivation OK"); null if so.</summary>
        private static string? CheckSubstitutable(ElementDeclaration? declaration, SimpleTypeDefinition? simple, ComplexTypeDefinition? complex, SimpleTypeDefinition? actualSimple, ComplexTypeDefinition? actualComplex)
        {
            HashSet<string>? block = declaration?.Block;
            if (actualComplex is { IsAbstract: true })
            {
                return "The type " + actualComplex.DisplayName + " named by xsi:type is abstract.";
            }

            if (complex is not null)
            {
                if (complex.IsAnyType)
                {
                    return null;
                }

                if (actualComplex is null)
                {
                    return "xsi:type names a simple type, but the element has complex type " + complex.DisplayName + ".";
                }

                for (ComplexTypeDefinition? t = actualComplex; t is not null; t = t.Base)
                {
                    if (ReferenceEquals(t, complex))
                    {
                        return null;
                    }

                    ComplexTypeDefinition? parent = t.Base;
                    if (parent is null)
                    {
                        break;
                    }

                    bool extension = t.DerivedBy == ComplexDerivation.Extension;
                    if ((block is not null && block.Contains(extension ? "extension" : "restriction")) || (complex.Block & (extension ? DerivationSet.Extension : DerivationSet.Restriction)) != 0)
                    {
                        return "The derivation of " + actualComplex.DisplayName + " from " + complex.DisplayName + " is blocked.";
                    }
                }

                return "The type " + actualComplex.DisplayName + " named by xsi:type is not derived from " + complex.DisplayName + ".";
            }

            if (simple is null || actualSimple is null)
            {
                return "xsi:type does not name a simple type, which the element's declared type needs.";
            }

            if (!actualSimple.IsValidlyDerivedFrom(simple))
            {
                return "The type named by xsi:type is not derived from the declared type.";
            }

            return block is not null && block.Contains("restriction") && !ReferenceEquals(actualSimple, simple) ? "The restriction of the declared type is blocked." : null;
        }

        private ValidationResult? EnterTyped(XElement element, ElementDeclaration? declaration, SimpleTypeDefinition? simple, ComplexTypeDefinition? complex)
        {
            bool nil = false;
            if (element.Attribute(Xsi + "nil") is { } nilAttribute)
            {
                string text = nilAttribute.Value.Trim();
                if (text is not ("true" or "false" or "1" or "0"))
                {
                    return ValidationResult.Invalid("xsi:nil '" + text + "' is not a boolean.");
                }

                nil = text is "true" or "1";
                if (declaration is null || !declaration.Nillable)
                {
                    // A non-nillable element may not carry xsi:nil at all, even xsi:nil="false" (XSD 1.1 Part 1 §3.3.4.3 clause 3.1).
                    return ValidationResult.Invalid("The element " + element.Name.LocalName + " is not nillable, so it cannot have xsi:nil.");
                }

                if (nil && (declaration is null || !declaration.Nillable))
                {
                    return ValidationResult.Invalid("The element " + element.Name.LocalName + " is not nillable.");
                }

                if (nil && declaration!.Fixed is not null)
                {
                    return ValidationResult.Invalid("A nil element " + element.Name.LocalName + " cannot have a fixed value constraint.");
                }
            }

            if (simple is not null)
            {
                ValidationResult? attributeFailure = CheckAttributes(element, null);
                if (attributeFailure is not null)
                {
                    return attributeFailure;
                }

                return nil ? CheckNilEmpty(element) : ValidateSimpleContent(element, simple, declaration?.Default, declaration?.Fixed);
            }

            ComplexTypeDefinition type = complex!;
            if (type.IsAbstract)
            {
                return ValidationResult.Invalid("The type " + type.DisplayName + " is abstract.");
            }

            ValidationResult? failure = CheckAttributes(element, type);
            if (failure is not null)
            {
                return failure;
            }

            if (nil)
            {
                return CheckNilEmpty(element);
            }

            switch (type.Content)
            {
                case ContentKind.Empty:
                    for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
                    {
                        if (n is XElement || n is XText)
                        {
                            return ValidationResult.Invalid("An element with empty content has content.");
                        }
                    }

                    return null;
                case ContentKind.Simple:
                    for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
                    {
                        if (n is XElement)
                        {
                            return ValidationResult.Invalid("An element with simple content has element children.");
                        }
                    }

                    return ValidateSimpleContent(element, type.SimpleContent!, declaration?.Default, declaration?.Fixed);
                default:
                    _frames.Push(new Frame(element, type, type.Model ??= ContentModel.Build(type.Particle)));
                    return null;
            }
        }

        private static ValidationResult? CheckNilEmpty(XElement element)
        {
            for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
            {
                if (n is XElement || n is XText)
                {
                    return ValidationResult.Invalid("The nil element " + element.Name.LocalName + " has content.");
                }
            }

            return null;
        }

        /// <summary>Validates an element a wildcard matched, as its {process contents} says (XSD 1.1 Part 1 §3.10.4).</summary>
        private ValidationResult? EnterWildcard(XElement element, Wildcard wildcard)
        {
            if (wildcard.ProcessContents == ProcessContents.Skip)
            {
                return null;
            }

            ElementDeclaration? declaration = _schema.FindElement(element.Name.NamespaceName, element.Name.LocalName);
            if (declaration is not null)
            {
                return Enter(element, declaration);
            }

            if (wildcard.ProcessContents == ProcessContents.Strict)
            {
                if (element.Attribute(Xsi + "type") is { } strictType)
                {
                    return EnterByXsiType(element, strictType.Value);
                }

                if (DocumentHasLocationHints(element))
                {
                    return Unknown("A schema location hint may decide this element.");
                }

                return ValidationResult.Invalid("No element declaration for " + element.Name + ", which a strict wildcard needs.");
            }

            // Lax without a declaration: the element and its content are not assessed, unless xsi:type names a type.
            return element.Attribute(Xsi + "type") is { } laxType ? EnterByXsiType(element, laxType.Value) : null;
        }

        private ValidationResult? Advance(Frame frame)
        {
            XNode? node = frame.Next;
            if (node is null)
            {
                _frames.Pop();
                return ContentModel.IsNullable(frame.State)
                    ? null
                    : ValidationResult.Invalid("The element " + frame.Element.Name.LocalName + " is missing required content.");
            }

            frame.Next = node.NextNode;
            if (node is XElement child)
            {
                CmParticle? match = ContentModel.FindFirst(frame.State, child.Name.NamespaceName, child.Name.LocalName);
                if (match is null)
                {
                    return ValidationResult.Invalid("The element " + child.Name.LocalName + " is not expected in " + frame.Element.Name.LocalName + ".");
                }

                frame.State = ContentModel.StepByName(frame.State, child.Name.NamespaceName, child.Name.LocalName);
                if (frame.State is CmChoice { Items.Length: > 64 })
                {
                    // An ambiguous content model has outgrown the exploration bound (a UPA-violating or pathological model).
                    return Unknown("The content model of " + frame.Element.Name.LocalName + " is too ambiguous to follow.");
                }

                return match is CmElement declared ? Enter(child, declared.Declaration) : EnterWildcard(child, ((CmWildcard)match).Wildcard);
            }

            if (node is XText text && frame.Type.Content == ContentKind.ElementOnly && !IsWhitespace(text.Value))
            {
                return ValidationResult.Invalid("Character data is not allowed in element-only content of " + frame.Element.Name.LocalName + ".");
            }

            return null;
        }

        private ValidationResult? ValidateSimpleContent(XElement element, SimpleTypeDefinition type, string? defaultValue, string? fixedValue)
        {
            foreach (XNode? n in Nodes(element))
            {
                if (n is XElement)
                {
                    return ValidationResult.Invalid("An element of simple type has element children.");
                }
            }

            var text = new StringBuilder();
            foreach (XNode? n in Nodes(element))
            {
                if (n is XText t)
                {
                    text.Append(t.Value);
                }
            }

            string value = text.ToString();
            var namespaces = new ElementNamespaces(element);
            if (value.Length == 0 && (defaultValue is not null || fixedValue is not null))
            {
                return null;
            }

            return CheckValue(type, value, namespaces, fixedValue, element);
        }

        private static IEnumerable<XNode?> Nodes(XElement element)
        {
            for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
            {
                yield return n;
            }
        }

        private ValidationResult? CheckValue(SimpleTypeDefinition type, string value, INamespaceResolver namespaces, string? fixedValue, XElement owner)
        {
            ValidationResult r = _simple.Validate(type, value, namespaces);
            if (r.Outcome == ValidationOutcome.Invalid)
            {
                return r;
            }

            if (r.Outcome == ValidationOutcome.Unknown)
            {
                _unknown = true;
                _unknownReason = r.Message ?? "A constraint the validator does not model yet.";
            }

            if (fixedValue is not null && !_simple.AreEqual(type, value, fixedValue, namespaces))
            {
                return ValidationResult.Invalid("The value '" + value + "' differs from the fixed value '" + fixedValue + "'.");
            }

            RecordIdentity(type, value, owner);
            return null;
        }

        private void RecordIdentity(SimpleTypeDefinition type, string value, XElement owner)
        {
            if (type.Variety == TypeVariety.List && type.ItemType is { } item && IdKindOf(item) == TypeCodes.IDREF)
            {
                foreach (string token in value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    _idrefs.Add(token);
                }

                return;
            }

            int kind = IdKindOf(type);
            string normalized = Whitespace.Normalize(value, WhitespaceFacet.Collapse);
            if (kind == TypeCodes.ID)
            {
                if (_ids.TryGetValue(normalized, out XElement? existing))
                {
                    if (!_multipleIds || !ReferenceEquals(existing, owner))
                    {
                        _duplicateId = normalized;
                    }
                }
                else
                {
                    _ids[normalized] = owner;
                }
            }
            else if (kind == TypeCodes.IDREF)
            {
                _idrefs.Add(normalized);
            }
        }

        private string? _duplicateId;

        private static int IdKindOf(SimpleTypeDefinition type)
        {
            if (type.Variety != TypeVariety.Atomic)
            {
                return 0;
            }

            int code = type.NearestBuiltIn?.BuiltIn?.Code ?? 0;
            return code is TypeCodes.ID or TypeCodes.IDREF ? code : 0;
        }

        private static bool DocumentHasLocationHints(XElement element)
        {
            XNamespace xsiNs = Xsi;
            foreach (XElement e in element.Document!.Root!.DescendantsAndSelf())
            {
                if (e.Attribute(xsiNs + "schemaLocation") is not null || e.Attribute(xsiNs + "noNamespaceSchemaLocation") is not null)
                {
                    return true;
                }
            }

            return false;
        }

        private ValidationResult? CheckWildcardAttribute(XElement element, XAttribute attribute, Wildcard wildcard)
        {
            if (wildcard.ProcessContents == ProcessContents.Skip)
            {
                return null;
            }

            AttributeDeclaration? declaration = _schema.FindAttribute(attribute.Name.NamespaceName, attribute.Name.LocalName);
            if (declaration is not null)
            {
                return CheckValue(declaration.Type, attribute.Value, new ElementNamespaces(element), declaration.Fixed, element);
            }

            if (wildcard.ProcessContents != ProcessContents.Strict)
            {
                return null;
            }

            // A schema named by xsi:schemaLocation may declare it; hints are not followed yet.
            return DocumentHasLocationHints(element)
                ? Unknown("The attribute may be declared by a schema named in xsi:schemaLocation.")
                : ValidationResult.Invalid("The attribute " + attribute.Name + " has no declaration, which a strict wildcard needs.");
        }

        private ValidationResult? CheckAttributes(XElement element, ComplexTypeDefinition? type)
        {
            List<AttributeUse>? uses = type?.Attributes;
            int required = 0;
            if (uses is not null)
            {
                foreach (AttributeUse u in uses)
                {
                    if (u.Kind == AttributeUseKind.Required)
                    {
                        required++;
                    }
                }
            }

            int seenRequired = 0;
            foreach (XAttribute a in element.Attributes())
            {
                if (a.IsNamespaceDeclaration)
                {
                    continue;
                }

                if (a.Name.Namespace == Xsi)
                {
                    continue;
                }

                AttributeUse? use = null;
                if (uses is not null)
                {
                    foreach (AttributeUse u in uses)
                    {
                        if (u.Declaration.Name == a.Name.LocalName && u.Declaration.TargetNamespace == a.Name.NamespaceName)
                        {
                            use = u;
                            break;
                        }
                    }
                }

                if (use is { Kind: AttributeUseKind.Prohibited })
                {
                    // A prohibited use is not among the type's attribute uses (XSD 1.0 Part 1 §3.4.2), so a wildcard may still match.
                    use = null;
                }

                if (use is null && type?.AttributeWildcard is { } attributeWildcard && attributeWildcard.Allows(a.Name.NamespaceName))
                {
                    ValidationResult? wildcardFailure = CheckWildcardAttribute(element, a, attributeWildcard);
                    if (wildcardFailure is not null)
                    {
                        return wildcardFailure;
                    }

                    continue;
                }

                if (use is null)
                {
                    return ValidationResult.Invalid("The attribute " + a.Name + " is not declared.");
                }

                if (use.Kind == AttributeUseKind.Prohibited)
                {
                    return ValidationResult.Invalid("The attribute " + a.Name + " is prohibited.");
                }

                if (use.Kind == AttributeUseKind.Required)
                {
                    seenRequired++;
                }

                ValidationResult? failure = CheckValue(use.Declaration.Type, a.Value, new ElementNamespaces(element), use.Fixed, element);
                if (failure is not null)
                {
                    return failure;
                }
            }

            if (_duplicateId is not null)
            {
                return ValidationResult.Invalid("The ID '" + _duplicateId + "' is not unique.");
            }

            return seenRequired < required ? ValidationResult.Invalid("A required attribute of " + element.Name.LocalName + " is missing.") : null;
        }
    }

    private sealed class ElementNamespaces : INamespaceResolver
    {
        private readonly XElement _scope;

        public ElementNamespaces(XElement scope)
        {
            _scope = scope;
        }

        public string? LookupNamespace(string prefix) =>
            prefix.Length == 0 ? _scope.GetDefaultNamespace().NamespaceName : _scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
    }
}
