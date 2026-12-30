using System;
using XmlZoat.Core.Items;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
            document = XDocument.Load(reader, LoadOptions.SetBaseUri);
        }
        catch (XmlException e)
        {
            // A document that is not well-formed has no information set to be valid (suite psContents00201m1, psContents00301m2, psContents00302m2).
            return ValidationResult.Invalid("The instance is not well-formed: " + e.Message);
        }

        return new Run(schema, version).Validate(document, ReadUnparsedEntities(path));
    }

    /// <summary>
    /// The unparsed entities the internal subset of the document at <paramref name="path"/> declares. The instance itself is read with DTDs ignored, which drops the
    /// document type, so the subset is read separately and no external resource is fetched.
    /// </summary>
    private static HashSet<string> ReadUnparsedEntities(string path)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1000000 };
            using FileStream stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, settings, new Uri(Path.GetFullPath(path)).AbsoluteUri);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.DocumentType)
                {
                    return Run.UnparsedEntitiesIn(reader.Value);
                }

                if (reader.NodeType == XmlNodeType.Element)
                {
                    break;
                }
            }
        }
        catch (XmlException)
        {
        }

        return new HashSet<string>(StringComparer.Ordinal);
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

        public ElementDeclaration? Declaration { get; init; }

        public ContentModelNode State { get; set; }

        public XNode? Next { get; set; }

        /// <summary>True once a suffix open content element has been seen; no model element may follow.</summary>
        public bool InSuffix { get; set; }
    }

    /// <summary>
    /// Validates <paramref name="document"/> and, when it is valid, returns it as a tree whose nodes carry the type annotations the validation gave them
    /// (XDM 1.0 §3.3.1.1 and §3.3.1.2: the type of an element, the simple type of an attribute, and the nilled property). Nodes the validation did not
    /// assess are annotated xs:anyType (elements) and xs:untypedAtomic (attributes). An absent attribute that has a default or fixed value is added.
    /// </summary>
    public static AnnotatedValidation ValidateAnnotated(CompiledSchema schema, XDocument document, XsdVersion version, bool checkIdentity = true, bool checkEntities = true, bool byTypeOnly = false, string? baseUri = null)
    {
        var run = new Run(schema, version, annotate: true, checkIdentity, checkEntities) { ByTypeOnly = byTypeOnly };
        ValidationResult result = run.Validate(document);
        return new AnnotatedValidation(result, result.Outcome == ValidationOutcome.Valid ? run.BuildAnnotatedTree(document, baseUri) : null);
    }

    /// <summary>
    /// Validates <paramref name="text"/> against the simple type <paramref name="type"/> and gives the typed value it has: the atoms, annotated with the
    /// type (the member type for a union), or null when the type is xs:anySimpleType or the validator gives no value.
    /// </summary>
    public static ValidationResult ValidateSimpleValue(CompiledSchema schema, SimpleTypeDefinition type, string text, INamespaceResolver? namespaces, XsdVersion version, out AtomicValue[]? typed)
    {
        var run = new Run(schema, version);
        INamespaceResolver resolver = namespaces ?? new NoNamespaces();
        ValidationResult result = run.ValidateSimple(type, text, resolver);
        typed = result.Outcome == ValidationOutcome.Valid ? run.TypedValueFor(type, text, resolver) : null;
        return result;
    }

    private sealed class NoNamespaces : INamespaceResolver
    {
        public string? LookupNamespace(string prefix) => prefix.Length == 0 ? string.Empty : null;
    }

    private sealed class Run : ITypedValues
    {
        private readonly CompiledSchema _schema;
        private readonly SimpleTypeValidator _simple;
        private readonly XsdVersion _version;
        private readonly Stack<Frame> _frames = new();
        private readonly Dictionary<string, XElement> _ids = new(StringComparer.Ordinal);
        private readonly bool _multipleIds;
        private readonly List<string> _idrefs = new();

        // The owner of an ID in the content of the root element: it has no parent, so the ID denotes no element and no IDREF resolves to it
        // (msData idIDREF s3_3_4ii26 and s3_3_4ii27, "ID on root does not denote any element"). Inferred from those two tests.
        private readonly XElement _noOwner = new("noOwner");
        private readonly bool _checkIdrefs;
        private readonly bool _checkEntities;
        private bool _unknown;
        private string? _unknownReason;

        private readonly bool _annotate;
        private readonly Dictionary<XElement, int> _annotatedElements = new();
        private readonly Dictionary<XAttribute, int> _annotatedAttributes = new();
        private readonly Dictionary<XElement, SimpleTypeDefinition> _annotatedValueTypes = new();
        private readonly Dictionary<XElement, ContentKind> _annotatedContentKinds = new();
        private readonly Dictionary<XAttribute, SimpleTypeDefinition> _annotatedAttributeTypes = new();

        /// <summary>Whether the root element is assessed by its xsi:type alone, whatever its declaration says.</summary>
        public bool ByTypeOnly { get; init; }

        public Run(CompiledSchema schema, XsdVersion version, bool annotate = false, bool checkIdentity = true, bool checkEntities = true)
        {
            _checkEntities = checkEntities;
            _annotate = annotate;
            _schema = schema;
            _simple = new SimpleTypeValidator(version);
            _version = version;
            _checkIdrefs = checkIdentity;
            _multipleIds = version != XsdVersion.Xsd10;
        }

        private static readonly Regex UnparsedEntity = new(@"<!ENTITY\s+([^\s%]+)\s+(?:SYSTEM|PUBLIC)\s+(?:""[^""]*""|'[^']*')(?:\s+(?:""[^""]*""|'[^']*'))?\s+NDATA\b", RegexOptions.CultureInvariant);

        /// <summary>The names of the unparsed entities (those with NDATA) that the internal subset of the document type declares. An external subset is not read.</summary>
        private static HashSet<string> UnparsedEntitiesOf(XDocument document) => UnparsedEntitiesIn(document.DocumentType?.InternalSubset);

        public static HashSet<string> UnparsedEntitiesIn(string? subset)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (subset is not null)
            {
                foreach (Match match in UnparsedEntity.Matches(subset))
                {
                    names.Add(match.Groups[1].Value);
                }
            }

            return names;
        }

        public ValidationResult Validate(XDocument document, ICollection<string>? unparsedEntities = null)
        {
            XElement? root = document.Root;
            if (root is null)
            {
                return ValidationResult.Invalid("The document has no element.");
            }

            _simple.UnparsedEntities = _checkEntities ? unparsedEntities ?? UnparsedEntitiesOf(document) : null;
            if (_schema.ConflictingHintNamespace is { } conflicting)
            {
                return ValidationResult.Invalid("The schema location hints give the namespace '" + conflicting + "' more than one document.");
            }

            ElementDeclaration? declaration = ByTypeOnly && root.Attribute(Xsi + "type") is not null ? null : _schema.FindElement(root.Name.NamespaceName, root.Name.LocalName);
            if (declaration is null)
            {
                if (root.Attribute(Xsi + "type") is { } rootType)
                {
                    ValidationResult? typed = EnterByXsiType(root, rootType.Value);
                    return typed ?? Finish();
                }

                // A location hint may name a schema that declares it; hints are not followed yet.
                return DocumentHasLocationHints(root)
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

            if (_duplicateId is not null && _checkIdrefs)
            {
                return ValidationResult.Invalid("The ID '" + _duplicateId + "' is not unique.");
            }

            foreach (string reference in _checkIdrefs ? _idrefs : new List<string>())
            {
                if (!_ids.TryGetValue(reference, out XElement? idOwner) || ReferenceEquals(idOwner, _noOwner))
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
            if (declaration.IsUnresolved)
            {
                return ValidationResult.Invalid("The declaration of " + element.Name.LocalName + " refers to a type or substitution group head that is not declared.");
            }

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
            if (declaration.Alternatives.Count > 0 || declaration.DefaultAlternative is not null)
            {
                // Conditional type assignment: the first alternative whose test holds, else the default one (XSD 1.1 Part 1 §3.12.4).
                TypeAlternative? chosen = declaration.DefaultAlternative;
                _inheritedAttributes.TryGetValue(element.Parent ?? element, out List<XAttribute>? inheritedFromParent);
                NodeItem tree = SchemaXPath.ShallowTree(element, element.Parent is null ? null : inheritedFromParent);
                foreach (TypeAlternative alternative in declaration.Alternatives)
                {
                    bool holds = alternative.Test!.Test(tree, null, out bool gap);
                    if (gap)
                    {
                        return Unknown("A type alternative test could not be evaluated.");
                    }

                    if (holds)
                    {
                        chosen = alternative;
                        break;
                    }
                }

                if (chosen is not null)
                {
                    simple = chosen.SimpleType;
                    complex = chosen.ComplexType;
                }
            }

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
            if (actualComplex is { IsAbstract: true })
            {
                return "The type " + actualComplex.DisplayName + " named by xsi:type is abstract.";
            }

            string? reason = TypeDerivation.Check(simple, complex, actualSimple, actualComplex, declaration?.Block, useTypeBlock: true);
            return reason is null ? null : "xsi:type: " + reason + ".";
        }

        // ----------------------------------------------------------------------------------------------------------
        // Identity constraints (XSD 1.1 Part 1 §3.11.4)
        // ----------------------------------------------------------------------------------------------------------

        private bool Track => _schema.HasIdentityConstraints || _schema.HasAssertions;
        private readonly Dictionary<XElement, ComplexTypeDefinition> _complexElements = new();
        private readonly Dictionary<ComplexTypeDefinition, List<SchemaXPath>> _assertionCache = new();
        private readonly Dictionary<XElement, SimpleTypeDefinition> _elementTypes = new();
        private readonly Dictionary<XAttribute, SimpleTypeDefinition> _attributeTypes = new();
        private readonly HashSet<XAttribute> _untypedAttributes = new();
        private readonly HashSet<XElement> _nilled = new();
        private readonly HashSet<XElement> _assessed = new();
        private readonly HashSet<XElement> _skipped = new();
        private readonly Dictionary<XElement, List<XAttribute>> _inheritedAttributes = new();

        /// <summary>Records the attributes an element passes to its descendants: its own inheritable ones, and those it inherited that it does not override (XSD 1.1 Part 1 §3.2.1).</summary>
        private void RecordInheritable(XElement element, List<AttributeUse>? uses)
        {
            List<XAttribute>? list = null;
            if (uses is not null)
            {
                foreach (XAttribute a in element.Attributes())
                {
                    foreach (AttributeUse u in uses)
                    {
                        if (u.Inheritable && u.Declaration.Name == a.Name.LocalName && u.Declaration.TargetNamespace == a.Name.NamespaceName)
                        {
                            (list ??= new List<XAttribute>()).Add(a);
                            break;
                        }
                    }
                }
            }

            if (element.Parent is { } parent && _inheritedAttributes.TryGetValue(parent, out List<XAttribute>? fromParent))
            {
                foreach (XAttribute a in fromParent)
                {
                    if (list is null || !list.Exists(o => o.Name == a.Name))
                    {
                        (list ??= new List<XAttribute>()).Add(a);
                    }
                }
            }

            if (list is not null)
            {
                _inheritedAttributes[element] = list;
            }
        }

        private readonly Dictionary<XElement, List<DefaultedAttribute>> _defaultedAttributes = new();

        private sealed class DefaultedAttribute
        {
            public DefaultedAttribute(XName name, SimpleTypeDefinition type, string value)
            {
                Name = name;
                Type = type;
                Value = value;
            }

            public XName Name { get; }

            public SimpleTypeDefinition Type { get; }

            public string Value { get; }
        }

        private readonly List<ScopeTable> _scopes = new();

        private sealed class ScopeTable
        {
            public ScopeTable(XElement scope, IdentityConstraint constraint, List<KeyField[]> rows)
            {
                Scope = scope;
                Constraint = constraint;
                Rows = rows;
            }

            public XElement Scope { get; }

            public IdentityConstraint Constraint { get; }

            public List<KeyField[]> Rows { get; }
        }

        private readonly struct KeyField
        {
            public KeyField(SimpleTypeDefinition type, string value, XElement owner)
            {
                Type = type;
                Value = value;
                Owner = owner;
            }

            public SimpleTypeDefinition Type { get; }

            public string Value { get; }

            public XElement Owner { get; }
        }

        private ValidationResult? RunConstraints(XElement element, ElementDeclaration declaration)
        {
            foreach (IdentityConstraint constraint in declaration.Constraints)
            {
                if (!constraint.IsSupported)
                {
                    return Unknown("An identity constraint is not modelled.");
                }
            }

            for (int pass = 0; pass < 2; pass++)
            {
                foreach (IdentityConstraint constraint in declaration.Constraints)
                {
                    if ((constraint.Kind == IdentityKind.KeyRef) != (pass == 1))
                    {
                        continue;
                    }

                    ValidationResult? failure = EvaluateConstraint(element, constraint);
                    if (failure is not null)
                    {
                        return failure;
                    }
                }
            }

            return null;
        }

        private bool UnderSkipped(XElement element, XElement scope)
        {
            for (XElement? e = element; e is not null && !ReferenceEquals(e, scope); e = e.Parent)
            {
                if (_skipped.Contains(e))
                {
                    return true;
                }
            }

            return false;
        }

        private ValidationResult? EvaluateConstraint(XElement scope, IdentityConstraint constraint)
        {
            var targets = new List<XElement>();
            var seen = new HashSet<XElement>();
            foreach (IdentityPath path in constraint.Selector)
            {
                foreach (XElement target in path.SelectElements(scope))
                {
                    if (!seen.Add(target))
                    {
                        continue;
                    }

                    if (!_assessed.Contains(target))
                    {
                        if (UnderSkipped(target, scope))
                        {
                            continue;
                        }

                        return Unknown("An identity constraint selects an element that is not assessed.");
                    }

                    targets.Add(target);
                }
            }

            var rows = new List<KeyField[]>();
            foreach (XElement target in targets)
            {
                var row = new KeyField[constraint.Fields.Count];
                bool complete = true;
                for (int i = 0; i < row.Length && complete; i++)
                {
                    ValidationResult? failure = EvaluateField(target, constraint.Fields[i], out KeyField? field);
                    if (failure is not null)
                    {
                        return failure;
                    }

                    if (field is null)
                    {
                        complete = false;
                    }
                    else
                    {
                        row[i] = field.Value;
                    }
                }

                if (!complete)
                {
                    if (constraint.Kind == IdentityKind.Key)
                    {
                        return ValidationResult.Invalid("A field of the key '" + constraint.Name + "' has no value for " + target.Name.LocalName + ".");
                    }

                    continue;
                }

                if (constraint.Kind != IdentityKind.KeyRef)
                {
                    foreach (KeyField[] other in rows)
                    {
                        if (RowsEqual(row, other))
                        {
                            return ValidationResult.Invalid("The " + constraint.Kind.ToString().ToLowerInvariant() + " '" + constraint.Name + "' has a duplicate value.");
                        }
                    }
                }

                rows.Add(row);
            }

            _scopes.Add(new ScopeTable(scope, constraint, rows));
            if (constraint.Kind == IdentityKind.KeyRef && constraint.Refer is { } referred)
            {
                foreach (KeyField[] row in rows)
                {
                    if (!ReferredRowExists(scope, referred, row))
                    {
                        return ValidationResult.Invalid("The keyref '" + constraint.Name + "' has a value that no '" + referred.Name + "' has.");
                    }
                }
            }

            return null;
        }

        private bool ReferredRowExists(XElement scope, IdentityConstraint referred, KeyField[] row)
        {
            foreach (ScopeTable table in _scopes)
            {
                if (!ReferenceEquals(table.Constraint, referred) || !(ReferenceEquals(table.Scope, scope) || IsAncestor(scope, table.Scope)))
                {
                    continue;
                }

                foreach (KeyField[] candidate in table.Rows)
                {
                    if (RowsEqual(row, candidate))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsAncestor(XElement ancestor, XElement node)
        {
            for (XElement? e = node.Parent; e is not null; e = e.Parent)
            {
                if (ReferenceEquals(e, ancestor))
                {
                    return true;
                }
            }

            return false;
        }

        private bool RowsEqual(KeyField[] a, KeyField[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (!_simple.AreKeyValuesEqual(a[i].Type, a[i].Value, new ElementNamespaces(a[i].Owner), b[i].Type, b[i].Value, new ElementNamespaces(b[i].Owner)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Evaluates one field at <paramref name="target"/>: no node (<paramref name="field"/> null), one node, or an error if there are several (§3.11.4 clause 3).</summary>
        private ValidationResult? EvaluateField(XElement target, List<IdentityPath> alternatives, out KeyField? field)
        {
            field = null;
            object? found = null;
            foreach (IdentityPath path in alternatives)
            {
                foreach (XElement e in path.SelectElements(target))
                {
                    if (path.Attribute is { } test)
                    {
                        foreach (XAttribute a in e.Attributes())
                        {
                            if (!a.IsNamespaceDeclaration && test.Matches(a.Name))
                            {
                                if (found is not null && !ReferenceEquals(found, a))
                                {
                                    return ValidationResult.Invalid("A field of an identity constraint selects more than one node.");
                                }

                                found = a;
                            }
                        }

                        if (_defaultedAttributes.TryGetValue(e, out List<DefaultedAttribute>? defaults))
                        {
                            foreach (DefaultedAttribute d in defaults)
                            {
                                if (test.Matches(d.Name))
                                {
                                    if (found is not null && !ReferenceEquals(found, d))
                                    {
                                        return ValidationResult.Invalid("A field of an identity constraint selects more than one node.");
                                    }

                                    found = d;
                                }
                            }
                        }
                    }
                    else
                    {
                        if (found is not null && !ReferenceEquals(found, e))
                        {
                            return ValidationResult.Invalid("A field of an identity constraint selects more than one node.");
                        }

                        found = e;
                    }
                }
            }

            switch (found)
            {
                case null:
                    return null;
                case DefaultedAttribute defaulted:
                    field = new KeyField(defaulted.Type, defaulted.Value, target);
                    return null;
                case XAttribute attribute:
                    if (!_attributeTypes.TryGetValue(attribute, out SimpleTypeDefinition? attributeType))
                    {
                        // A wildcard that skips an attribute, or finds no declaration for it, leaves it with no type, and a field needs one (suite idZ015).
                        return _untypedAttributes.Contains(attribute)
                            ? ValidationResult.Invalid("A field of an identity constraint selects the attribute " + attribute.Name + ", which has no type.")
                            : Unknown("A field selects an attribute whose type is not known.");
                    }

                    field = new KeyField(attributeType, attribute.Value, attribute.Parent!);
                    return null;
                default:
                    var node = (XElement)found;

                    // An element whose type has no simple value is an error even when it is nilled; a nilled element of a simple type has no field value (suite idF018).
                    if (!_elementTypes.TryGetValue(node, out SimpleTypeDefinition? elementType))
                    {
                        return ValidationResult.Invalid("A field of an identity constraint selects " + node.Name.LocalName + ", which has no simple value.");
                    }

                    if (_nilled.Contains(node))
                    {
                        return null;
                    }

                    var text = new StringBuilder();
                    foreach (XNode? n in Nodes(node))
                    {
                        if (n is XText t)
                        {
                            text.Append(t.Value);
                        }
                    }

                    field = new KeyField(elementType, text.ToString(), node);
                    return null;
            }
        }

        /// <summary>The <c>xs:assert</c> tests of <paramref name="type"/> and its base types, base first (XSD 1.1 Part 1 §3.4.2.3 {assertions}).</summary>
        private List<SchemaXPath> AssertionsOf(ComplexTypeDefinition type)
        {
            if (_assertionCache.TryGetValue(type, out List<SchemaXPath>? cached))
            {
                return cached;
            }

            var chain = new List<ComplexTypeDefinition>();
            for (ComplexTypeDefinition? t = type; t is not null && !t.IsAnyType; t = t.Base)
            {
                chain.Add(t);
            }

            var all = new List<SchemaXPath>();
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                all.AddRange(chain[i].Assertions);
            }

            _assertionCache[type] = all;
            return all;
        }

        /// <summary>Evaluates the assertions of the element's complex type once the element is complete (XSD 1.1 Part 1 §3.4.4 cvc-assertion).</summary>
        private ValidationResult? RunAssertions(XElement element, ComplexTypeDefinition type)
        {
            if (!_schema.HasAssertions)
            {
                return null;
            }

            List<SchemaXPath> tests = AssertionsOf(type);
            if (tests.Count == 0)
            {
                return null;
            }

            // The root of the subtree is annotated xs:anyType whatever the element's type (XSD 1.1 Part 1 §3.13.4.1 Assertion Satisfied).
            NodeItem? tree = SchemaXPath.FullTree(element, e => ReferenceEquals(e, element) ? TypeCodes.AnyType : ElementTypeCode(e), AttributeTypeCode);
            if (tree is null)
            {
                return Unknown("An assertion needs a typed value the validator cannot annotate yet.");
            }

            Item[]? typedValue = Array.Empty<Item>();
            if (_elementTypes.TryGetValue(element, out SimpleTypeDefinition? valueType) && valueType.Variety == TypeVariety.AnySimple)
            {
                // The typed value of xs:anySimpleType content is its text, untyped.
                typedValue = new Item[] { StringValue.Untyped(element.Value) };
            }
            else if (_elementTypes.TryGetValue(element, out valueType))
            {
                ValidationResult validated = _simple.Validate(valueType, element.Value, new ElementNamespaces(element));
                if (validated.Items is { } listItems)
                {
                    // The typed value of a list type is the sequence of its items (XSD 1.1 Part 1 §3.13.4.1, $value).
                    var sequence = new Item[listItems.Count];
                    for (int i = 0; i < sequence.Length; i++)
                    {
                        sequence[i] = listItems[i];
                    }

                    typedValue = sequence;
                }
                else
                {
                    typedValue = validated.Value is null ? null : new Item[] { validated.Value };
                }
            }

            bool unknown = false;
            foreach (SchemaXPath test in tests)
            {
                if (test.UsesValue && typedValue is null)
                {
                    unknown = true;
                    continue;
                }

                bool holds = test.Test(tree, typedValue, out bool gap);
                if (gap)
                {
                    unknown = true;
                }
                else if (!holds)
                {
                    return ValidationResult.Invalid("An assertion of " + type.DisplayName + " is false for the element " + element.Name.LocalName + ".");
                }
            }

            return unknown ? Unknown("An assertion could not be evaluated.") : null;
        }

        private int ElementTypeCode(XElement element)
        {
            if (_nilled.Contains(element))
            {
                return -1;
            }

            if (_elementTypes.TryGetValue(element, out SimpleTypeDefinition? simple))
            {
                return AnnotationCode(simple);
            }

            if (_complexElements.TryGetValue(element, out ComplexTypeDefinition? complex))
            {
                return complex.Content == ContentKind.Mixed ? TypeCodes.Untyped : TypeCodes.AnyType;
            }

            return TypeCodes.Untyped;
        }

        private int AttributeTypeCode(XAttribute attribute) =>
            _attributeTypes.TryGetValue(attribute, out SimpleTypeDefinition? type) ? AnnotationCode(type) : TypeCodes.UntypedAtomic;

        /// <summary>The built-in type code a node of <paramref name="type"/> carries, or -1 for list, union, QName and NOTATION types.</summary>
        private static int AnnotationCode(SimpleTypeDefinition type)
        {
            if (type.Variety == TypeVariety.AnySimple)
            {
                // xs:anySimpleType itself, the type of an attribute or element declared with no type (XSD 1.1 Part 1 §3.13.4.1).
                return TypeCodes.AnySimpleType;
            }

            if (type.Variety != TypeVariety.Atomic || type.NearestBuiltIn?.BuiltIn is not AtomicType builtIn)
            {
                return -1;
            }

            int primitive = type.Primitive?.BuiltIn?.Code ?? builtIn.Code;
            return primitive == TypeCodes.Notation || builtIn.Code == TypeCodes.AnyAtomicType ? -1 : builtIn.Code;
        }

        /// <summary>Runs what needs the whole element: its type's assertions, then the identity constraints it declares.</summary>
        private ValidationResult? CompleteElement(XElement element, ElementDeclaration? declaration, ComplexTypeDefinition? type)
        {
            ValidationResult? result = type is null ? null : RunAssertions(element, type);
            if (result is { Outcome: ValidationOutcome.Invalid })
            {
                return result;
            }

            ValidationResult? constraints = declaration is { Constraints.Count: > 0 } ? RunConstraints(element, declaration) : null;
            return constraints ?? result;
        }

        public ValidationResult ValidateSimple(SimpleTypeDefinition type, string text, INamespaceResolver namespaces) => _simple.Validate(type, text, namespaces);

        public AtomicValue[]? TypedValueFor(SimpleTypeDefinition type, string text, INamespaceResolver namespaces) => TypedValueOf(type, text, namespaces);

        /// <summary>The tree of the validated document with its type annotations; call it after <see cref="Validate"/> returned valid.</summary>
        public NodeItem BuildAnnotatedTree(XDocument document, string? baseUri) =>
            AnnotatedTree.Build(document, _schema.TypeCodes.Registry, _annotatedElements, _annotatedAttributes, _annotatedNilled, this, baseUri);

        /// <inheritdoc />
        public AtomicValue[]? ForElement(XElement element, out bool elementOnly)
        {
            elementOnly = false;
            if (_annotatedNilled.Contains(element))
            {
                return Array.Empty<AtomicValue>();
            }

            if (_annotatedValueTypes.TryGetValue(element, out SimpleTypeDefinition? type))
            {
                return TypedValueOf(type, element.Value, new ElementNamespaces(element));
            }

            if (_annotatedContentKinds.TryGetValue(element, out ContentKind kind))
            {
                if (kind == ContentKind.Empty)
                {
                    return Array.Empty<AtomicValue>();
                }

                elementOnly = true;
            }

            return null;
        }

        /// <inheritdoc />
        public IReadOnlyList<DefaultedValue>? DefaultsOf(XElement element)
        {
            if (!_defaultedAttributes.TryGetValue(element, out List<DefaultedAttribute>? defaults))
            {
                return null;
            }

            var values = new DefaultedValue[defaults.Count];
            for (int i = 0; i < defaults.Count; i++)
            {
                DefaultedAttribute d = defaults[i];
                values[i] = new DefaultedValue(d.Name, d.Value, _schema.TypeCodes.For(d.Type).Code, TypedValueOf(d.Type, d.Value, new ElementNamespaces(element)));
            }

            return values;
        }

        /// <inheritdoc />
        public AtomicValue[]? ForAttribute(XAttribute attribute) =>
            _annotatedAttributeTypes.TryGetValue(attribute, out SimpleTypeDefinition? type) && attribute.Parent is { } owner
                ? TypedValueOf(type, attribute.Value, new ElementNamespaces(owner))
                : null;

        /// <summary>
        /// The typed value of <paramref name="text"/> for <paramref name="type"/>: the value the validator derives, annotated with the type (the member type
        /// for a union), or the items of a list. Null for xs:anySimpleType, whose typed value is the untyped text, and where the validator gives no value.
        /// A default the schema would supply for empty content is not applied.
        /// </summary>
        private AtomicValue[]? TypedValueOf(SimpleTypeDefinition type, string text, INamespaceResolver namespaces)
        {
            if (type.Variety == TypeVariety.AnySimple)
            {
                return null;
            }

            ValidationResult result = _simple.Validate(type, text, namespaces);
            if (result.Outcome != ValidationOutcome.Valid)
            {
                return null;
            }

            if (result.Items is { } items)
            {
                // A union may have chosen a list member, whose item type it is that the atoms have.
                SimpleTypeDefinition? itemType = result.Member ?? type;
                while (itemType is not null && itemType.Variety == TypeVariety.List && itemType.ItemType is null)
                {
                    itemType = itemType.BaseType;
                }

                itemType = itemType?.ItemType;

                // An item of a union type has the member type that validates it, the first in order (XDM 1.0 §3.3.1.2), found again from its token.
                string[]? tokens = itemType?.Variety == TypeVariety.Union ? Whitespace.Normalize(text, WhitespaceFacet.Collapse).Split(' ') : null;
                var values = new AtomicValue[items.Count];
                for (int i = 0; i < values.Length; i++)
                {
                    SimpleTypeDefinition? atomType = tokens is null ? itemType : _simple.Validate(itemType!, tokens[i], namespaces).Member ?? itemType;
                    values[i] = atomType is null ? items[i] : Annotate(items[i], atomType);
                }

                return values;
            }

            return result.Value is null ? null : new[] { Annotate(result.Value, result.Member ?? type) };
        }

        private AtomicValue Annotate(AtomicValue value, SimpleTypeDefinition type) =>
            type.Variety == TypeVariety.Atomic && _schema.TypeCodes.For(type) is AtomicType atomic ? value.WithType(atomic) : value;

        private readonly HashSet<XElement> _annotatedNilled = new();

        private ValidationResult? EnterTyped(XElement element, ElementDeclaration? declaration, SimpleTypeDefinition? simple, ComplexTypeDefinition? complex)
        {
            if (_annotate)
            {
                // The type of an element is its complex type, or its simple type when it has none (XDM 1.0 §3.3.1.1).
                SchemaType? type = complex is not null ? _schema.TypeCodes.For(complex) : simple is not null ? _schema.TypeCodes.For(simple) : null;
                if (type is not null)
                {
                    _annotatedElements[element] = type.Code;
                }

                SimpleTypeDefinition? contentType = simple ?? (complex is { Content: ContentKind.Simple } ? complex.SimpleContent : null);
                if (contentType is not null)
                {
                    _annotatedValueTypes[element] = contentType;
                }
                else if (complex is { Content: ContentKind.ElementOnly or ContentKind.Empty })
                {
                    _annotatedContentKinds[element] = complex.Content;
                }

                if (element.Attribute(Xsi + "nil") is { } nil && nil.Value.Trim() is "true" or "1")
                {
                    _annotatedNilled.Add(element);
                }
            }

            if (Track)
            {
                _assessed.Add(element);
                SimpleTypeDefinition? valueType = simple ?? (complex is { Content: ContentKind.Simple } ? complex.SimpleContent : null);
                if (valueType is not null)
                {
                    _elementTypes[element] = valueType;
                }
                else if (complex is not null)
                {
                    _complexElements[element] = complex;
                }

                if (element.Attribute(Xsi + "nil") is { } nilValue && nilValue.Value.Trim() is "true" or "1")
                {
                    _nilled.Add(element);
                }
            }

            int depth = _frames.Count;
            ValidationResult? failure = EnterTypedCore(element, declaration, simple, complex);
            if (failure is null && _frames.Count == depth)
            {
                // A leaf element is complete as soon as it is entered; an element with children completes when its frame ends.
                return CompleteElement(element, declaration, complex);
            }

            return failure;
        }

        private ValidationResult? EnterTypedCore(XElement element, ElementDeclaration? declaration, SimpleTypeDefinition? simple, ComplexTypeDefinition? complex)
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
                if (declaration is null)
                {
                    // Only an element declaration makes an element nillable, so xsi:nil on an element that is validated by xsi:type alone has no effect.
                    nil = false;
                }
                else if (!declaration.Nillable)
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

            if (declaration?.Fixed is { } mixedFixed && type.Content == ContentKind.Mixed)
            {
                // A fixed value on an element of mixed type: the element has no element children and its text is empty or the fixed value
                // (XSD 1.1 Part 1 §3.3.4 cvc-elt.5.2.2; msData ctZ013c, ctZ013d, ctZ013e).
                var text = new StringBuilder();
                for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
                {
                    if (n is XElement)
                    {
                        return ValidationResult.Invalid("The element " + element.Name.LocalName + " has a fixed value and element children.");
                    }

                    if (n is XText t)
                    {
                        text.Append(t.Value);
                    }
                }

                if (text.Length > 0 && text.ToString() != mixedFixed)
                {
                    return ValidationResult.Invalid("The content of " + element.Name.LocalName + " differs from its fixed value '" + mixedFixed + "'.");
                }
            }

            switch (type.Content)
            {
                case ContentKind.Empty when type.Open is null:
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
                    _frames.Push(new Frame(element, type, StartModel(element, type)) { Declaration = declaration });
                    return null;
            }
        }

        private readonly Dictionary<ComplexTypeDefinition, int> _largestMax = new();

        /// <summary>
        /// The content model an element starts from. A bound larger than the element's number of children cannot be reached, so it is treated as
        /// unbounded: that keeps an ambiguous model with huge counters from spawning one state per count (MS particlesZ035_a).
        /// </summary>
        private ContentModelNode StartModel(XElement element, ComplexTypeDefinition type)
        {
            ContentModelNode model = type.Model ??= ContentModel.Build(type.Particle);
            if (!_largestMax.TryGetValue(type, out int largest))
            {
                _largestMax[type] = largest = ContentModel.LargestFiniteMax(model);
            }

            if (largest <= 1)
            {
                return model;
            }

            int children = 0;
            for (XNode? n = element.FirstNode; n is not null; n = n.NextNode)
            {
                if (n is XElement)
                {
                    children++;
                }
            }

            return largest > children ? ContentModel.CapBounds(model, children) : model;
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

        /// <summary>
        /// Validates a child that a wildcard of <paramref name="frame"/>'s content model matched. In XSD 1.1 the type that governs it must be
        /// the type of an element declared with the same name in that content model, or validly derived from it, if there is one: the "dynamic EDC" constraint
        /// (XSD 1.1 Part 1 §3.4.4 Element Locally Valid (Complex Type), clause 5; saxon Wild wild061 to wild076).
        /// </summary>
        private ValidationResult? EnterWildcardIn(Frame frame, XElement child, Wildcard wildcard)
        {
            if (_version != XsdVersion.Xsd10 && wildcard.ProcessContents != ProcessContents.Skip)
            {
                // The declared type may come from the type's own model or from a base type's (saxon wild068); the nearest one wins.
                ElementDeclaration? local = null;
                int depth = 0;
                for (ComplexTypeDefinition? level = frame.Type; local is null && level is not null && depth < 64; level = level.Base, depth++)
                {
                    local = level.Particle is { } model ? FindLocalElement(model, child.Name.NamespaceName, child.Name.LocalName) : null;
                }

                if (local is not null)
                {
                    SimpleTypeDefinition? simple = null;
                    ComplexTypeDefinition? complex = null;
                    bool governed = false;
                    if (child.Attribute(Xsi + "type") is { } xsiType)
                    {
                        governed = ResolveXsiType(child, xsiType.Value, out simple, out complex) is null;
                    }
                    else if (_schema.FindElement(child.Name.NamespaceName, child.Name.LocalName) is { } global)
                    {
                        simple = global.SimpleType;
                        complex = global.ComplexType;
                        governed = true;
                    }

                    if (governed && (simple is not null || complex is not null)
                        && TypeDerivation.Check(local.SimpleType, local.ComplexType, simple, complex, null, useTypeBlock: false) is not null)
                    {
                        return ValidationResult.Invalid("The wildcard validates " + child.Name.LocalName + " with a type other than the one the content model declares for it.");
                    }
                }
            }

            return EnterWildcard(child, wildcard);
        }

        private static ElementDeclaration? FindLocalElement(Particle particle, string ns, string local)
        {
            switch (particle.Term)
            {
                case ElementDeclaration declaration:
                    return declaration.Name == local && (declaration.TargetNamespace ?? string.Empty) == ns ? declaration : null;
                case ModelGroup group:
                    foreach (Particle inner in group.Particles)
                    {
                        if (FindLocalElement(inner, ns, local) is { } found)
                        {
                            return found;
                        }
                    }

                    return null;
                default:
                    return null;
            }
        }

        /// <summary>Validates an element a wildcard matched, as its {process contents} says (XSD 1.1 Part 1 §3.10.4).</summary>
        private ValidationResult? EnterWildcard(XElement element, Wildcard wildcard)
        {
            if (wildcard.ProcessContents == ProcessContents.Skip)
            {
                if (Track)
                {
                    _skipped.Add(element);
                }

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

            // Lax without a declaration: xsi:type names the type if there is one, and otherwise the element is assessed against xs:anyType, whose
            // lax wildcard in turn assesses any descendant a declaration exists for (suntest idc006.nogen).
            return element.Attribute(Xsi + "type") is { } laxType ? EnterByXsiType(element, laxType.Value) : EnterTyped(element, null, null, ComplexTypeDefinition.AnyType);
        }

        /// <summary>The most alternatives an ambiguous content model may hold while an instance is validated; past it the verdict is left undecided.</summary>
        private const int MaxFollowedAlternatives = 1024;

        private ValidationResult? Advance(Frame frame)
        {
            XNode? node = frame.Next;
            if (node is null)
            {
                _frames.Pop();
                if (!ContentModel.IsNullable(frame.State))
                {
                    return ValidationResult.Invalid("The element " + frame.Element.Name.LocalName + " is missing required content.");
                }

                return CompleteElement(frame.Element, frame.Declaration, frame.Type);
            }

            frame.Next = node.NextNode;
            if (node is XElement child)
            {
                CmParticle? match = frame.InSuffix ? null : ContentModel.FindFirst(frame.State, child.Name.NamespaceName, child.Name.LocalName);
                if (match is null && frame.Type.Open is { } open && ContentModel.EffectiveOpenWildcard(frame.Type).Allows(child.Name.NamespaceName, child.Name.LocalName))
                {
                    if (open.Mode == OpenContentMode.Suffix)
                    {
                        if (!ContentModel.IsNullable(frame.State))
                        {
                            return ValidationResult.Invalid("The element " + child.Name.LocalName + " is open content, but the content before it is incomplete.");
                        }

                        frame.InSuffix = true;
                    }

                    return EnterWildcardIn(frame, child, ContentModel.EffectiveOpenWildcard(frame.Type));
                }

                if (match is null)
                {
                    return ValidationResult.Invalid("The element " + child.Name.LocalName + " is not expected in " + frame.Element.Name.LocalName + ".");
                }

                frame.State = ContentModel.StepByName(frame.State, child.Name.NamespaceName, child.Name.LocalName);
                if (frame.State is CmChoice { Items.Length: > MaxFollowedAlternatives })
                {
                    // An ambiguous content model has outgrown the exploration bound (a UPA-violating or pathological model).
                    return Unknown("The content model of " + frame.Element.Name.LocalName + " is too ambiguous to follow.");
                }

                if (match is CmElement declared)
                {
                    ElementDeclaration actual = declared.Declaration;
                    if (actual.Name != child.Name.LocalName || actual.TargetNamespace != child.Name.NamespaceName)
                    {
                        // A member of the substitution group stands in for the declared head.
                        actual = _schema.FindElement(child.Name.NamespaceName, child.Name.LocalName) ?? actual;
                    }

                    return Enter(child, actual);
                }

                return EnterWildcardIn(frame, child, ((CmWildcard)match).Wildcard);
            }

            if (node is XText text && (frame.Type.Content == ContentKind.ElementOnly || (frame.Type.Content == ContentKind.Empty && frame.Type.Open is not null)) && !IsWhitespace(text.Value))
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
                // The default or fixed value stands for the empty content, so it must be valid for the type in use, which an xsi:type can
                // make a different type from the declared one (sunData ElemDecl valueconstraint00501m3, 01101m2), and an ID or IDREF in
                // it counts (msData idIDREF s3_3_4v11).
                return CheckValue(type, defaultValue ?? fixedValue!, namespaces, null, element.Parent ?? _noOwner);
            }

            // In XSD 1.1 an ID in the content of an element belongs to the parent element, so it may repeat what that parent's
            // other IDs hold; the parent is inferred from the suites (elemZ016, id003, idConstrDefs00301m), not read from the specification.
            return CheckValue(type, value, namespaces, fixedValue, element.Parent ?? _noOwner);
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

        private static bool InvolvesEntity(SimpleTypeDefinition type)
        {
            if (type.Variety == TypeVariety.List)
            {
                return type.ItemType is { } item && InvolvesEntity(item);
            }

            if (type.Variety == TypeVariety.Union)
            {
                foreach (SimpleTypeDefinition member in type.MemberTypes ?? new List<SimpleTypeDefinition>())
                {
                    if (InvolvesEntity(member))
                    {
                        return true;
                    }
                }

                return false;
            }

            return type.NearestBuiltIn?.BuiltIn?.Code == TypeCodes.ENTITY;
        }

        private void RecordIdentity(SimpleTypeDefinition type, string value, XElement owner)
        {
            if (type.Variety == TypeVariety.List && type.ItemType is { } item)
            {
                // Every item of a list is an ID or IDREF of its own (XSD 1.1 Part 1 §3.17.5.2, "lists of ID"; msData idIDREF s3_3_4v10).
                foreach (string token in value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    RecordIdentity(item, token, owner);
                }

                return;
            }

            if (type.Variety == TypeVariety.Union)
            {
                // The value counts as an ID or IDREF when the member type that validates it, the first in order, is one.
                foreach (SimpleTypeDefinition member in type.MemberTypes)
                {
                    if (_simple.Validate(member, value, null).Outcome == ValidationOutcome.Valid)
                    {
                        RecordIdentity(member, value, owner);
                        return;
                    }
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

        private bool DocumentHasLocationHints(XElement element)
        {
            if (_schema.HintsFollowed)
            {
                return false;
            }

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
                if (Track)
                {
                    _untypedAttributes.Add(attribute);
                }

                return null;
            }

            AttributeDeclaration? declaration = _schema.FindAttribute(attribute.Name.NamespaceName, attribute.Name.LocalName);
            if (declaration is not null)
            {
                ValidationResult? failure = CheckValue(declaration.Type, attribute.Value, new ElementNamespaces(element), declaration.Fixed, element)
                    ?? CountIdAttribute(declaration.Type);
                if (failure is null && Track)
                {
                    _attributeTypes[attribute] = declaration.Type;
                }

                if (failure is null && _annotate)
                {
                    _annotatedAttributes[attribute] = _schema.TypeCodes.For(declaration.Type).Code;
                    _annotatedAttributeTypes[attribute] = declaration.Type;
                }

                return failure;
            }

            if (wildcard.ProcessContents != ProcessContents.Strict)
            {
                if (Track)
                {
                    _untypedAttributes.Add(attribute);
                }

                return null;
            }

            // A schema named by xsi:schemaLocation may declare it; hints are not followed yet.
            return DocumentHasLocationHints(element)
                ? Unknown("The attribute may be declared by a schema named in xsi:schemaLocation.")
                : ValidationResult.Invalid("The attribute " + attribute.Name + " has no declaration, which a strict wildcard needs.");
        }

        private int _idAttributes;

        /// <summary>
        /// XSD 1.0 allows at most one validated attribute of type ID on an element, declared or matched by a wildcard
        /// (XSD 1.0 Part 1 §3.4.4 cvc-complex-type.5); XSD 1.1 lifts the limit (msData attZ014a, attZ014b).
        /// </summary>
        private ValidationResult? CountIdAttribute(SimpleTypeDefinition type)
        {
            if (!_multipleIds && IdKindOf(type) == TypeCodes.ID && ++_idAttributes > 1)
            {
                return ValidationResult.Invalid("An element has more than one attribute of type ID.");
            }

            return null;
        }

        private ValidationResult? CheckAttributes(XElement element, ComplexTypeDefinition? type)
        {
            _idAttributes = 0;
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
                    // The xsi attributes are validated where the element is entered, but a schema may require one (ref="xsi:type" use="required").
                    if (uses is not null)
                    {
                        foreach (AttributeUse u in uses)
                        {
                            if (u.Kind == AttributeUseKind.Required && u.Declaration.TargetNamespace == Xsi.NamespaceName && u.Declaration.Name == a.Name.LocalName)
                            {
                                seenRequired++;
                                break;
                            }
                        }
                    }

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

                if (use is null && type?.AttributeWildcard is { } attributeWildcard && attributeWildcard.Allows(a.Name.NamespaceName, a.Name.LocalName))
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

                if (Track)
                {
                    _attributeTypes[a] = use.Declaration.Type;
                }

                if (_annotate)
                {
                    _annotatedAttributes[a] = _schema.TypeCodes.For(use.Declaration.Type).Code;
                    _annotatedAttributeTypes[a] = use.Declaration.Type;
                }

                ValidationResult? failure = CheckValue(use.Declaration.Type, a.Value, new ElementNamespaces(element), use.Fixed, element)
                    ?? CountIdAttribute(use.Declaration.Type);
                if (failure is not null)
                {
                    return failure;
                }
            }

            if (uses is not null)
            {
                // A default or fixed value supplied for an absent attribute is an ID or IDREF like a written one (msData idIDREF s3_3_4v26).
                foreach (AttributeUse u in uses)
                {
                    string? supplied = u.Fixed ?? u.Default;
                    if (supplied is not null && u.Kind != AttributeUseKind.Prohibited && element.Attribute(XName.Get(u.Declaration.Name, u.Declaration.TargetNamespace ?? string.Empty)) is null)
                    {
                        // The schema checked the default already, but an ENTITY needs this document's unparsed entities (saxon id017, id018).
                        // Only a type that involves ENTITY is checked again: a QName default is resolved in the schema's scope, not this element's.
                        ValidationResult? supplyCheck = InvolvesEntity(u.Declaration.Type) ? _simple.Validate(u.Declaration.Type, supplied, new ElementNamespaces(element)) : null;
                        if (supplyCheck is { Outcome: ValidationOutcome.Invalid })
                        {
                            return supplyCheck;
                        }

                        RecordIdentity(u.Declaration.Type, supplied, element);
                    }
                }
            }

            if ((Track || _annotate) && uses is not null)
            {
                foreach (AttributeUse u in uses)
                {
                    string? value = u.Fixed ?? u.Default;
                    if (value is null || u.Kind == AttributeUseKind.Prohibited || element.Attribute(XName.Get(u.Declaration.Name, u.Declaration.TargetNamespace ?? string.Empty)) is not null)
                    {
                        continue;
                    }

                    if (!_defaultedAttributes.TryGetValue(element, out List<DefaultedAttribute>? list))
                    {
                        _defaultedAttributes[element] = list = new List<DefaultedAttribute>();
                    }

                    list.Add(new DefaultedAttribute(XName.Get(u.Declaration.Name, u.Declaration.TargetNamespace ?? string.Empty), u.Declaration.Type, value));
                }
            }

            if (_schema.HasInheritable)
            {
                RecordInheritable(element, uses);
            }

            if (_duplicateId is not null && _checkIdrefs)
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

        // The prefix xmlns is never bound to a namespace, so a QName that uses it is not valid (suite QName009).
        public string? LookupNamespace(string prefix) =>
            prefix.Length == 0 ? _scope.GetDefaultNamespace().NamespaceName
            : prefix == "xmlns" ? null
            : _scope.GetNamespaceOfPrefix(prefix)?.NamespaceName;
    }
}
