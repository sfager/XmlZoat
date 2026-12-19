using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

/// <summary><c>xs:unique</c>, <c>xs:key</c> and <c>xs:keyref</c> (XSD 1.1 Part 1 §3.11).</summary>
internal sealed partial class SchemaDocumentChecker
{
    private readonly Dictionary<string, IdentityConstraint> _constraintsByName = new(StringComparer.Ordinal);
    private readonly List<KeyValuePair<IdentityConstraint, XElement>> _constraintElements = new();

    private void ParseIdentityConstraint(ElementDeclaration decl, XElement element)
    {
        string kindName = element.Name.LocalName;
        IdentityKind kind = kindName == "unique" ? IdentityKind.Unique : kindName == "key" ? IdentityKind.Key : IdentityKind.KeyRef;
        var allowed = new List<string> { "id", "name" };
        if (kind == IdentityKind.KeyRef)
        {
            allowed.Add("refer");
        }

        if (Is11)
        {
            allowed.Add("ref");
        }

        CheckAttributes(element, allowed);
        CheckId(element);
        if (element.Attribute("ref") is not null)
        {
            decl.IsSupported = false;
            NotSupported("xs:" + kindName + " ref (XSD 1.1, Phase 7)");
            return;
        }

        string? name = ((string?)element.Attribute("name"))?.Trim();
        if (name is null || !IsNCName(name))
        {
            Error(element, name is null ? "s4s-att-must-appear" : "s4s-att-invalid-value", "An identity constraint needs an NCName name.");
            return;
        }

        var constraint = new IdentityConstraint(name, Tns(element), kind);
        if (_constraintsByName.ContainsKey(CompiledSchema.Key(constraint.TargetNamespace, name)))
        {
            Error(element, "sch-props-correct.2", "Two identity constraints are named '" + name + "'.");
        }
        else
        {
            _constraintsByName[CompiledSchema.Key(constraint.TargetNamespace, name)] = constraint;
        }

        if (kind == IdentityKind.KeyRef && element.Attribute("refer") is null)
        {
            Error(element, "s4s-att-must-appear", "xs:keyref needs a refer.");
        }

        XElement? selector = null;
        var fields = new List<XElement>();
        bool first = true;
        foreach (XElement child in element.Elements())
        {
            if (child.Name == XsNs + "annotation" && first)
            {
                CheckAnnotation(child);
            }
            else if (child.Name == XsNs + "selector" && selector is null && fields.Count == 0)
            {
                selector = child;
            }
            else if (child.Name == XsNs + "field" && selector is not null)
            {
                fields.Add(child);
            }
            else
            {
                Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:" + kindName + ".");
            }

            first = false;
        }

        if (selector is null || fields.Count == 0)
        {
            Error(element, "s4s-elt-must-match", "xs:" + kindName + " needs a selector and at least one field.");
            return;
        }

        ParsePaths(selector, isField: false, constraint.Selector);
        foreach (XElement field in fields)
        {
            var alternatives = new List<IdentityPath>();
            ParsePaths(field, isField: true, alternatives);
            constraint.Fields.Add(alternatives);
        }

        decl.Constraints.Add(constraint);
        Schema.HasIdentityConstraints = true;
        _constraintElements.Add(new KeyValuePair<IdentityConstraint, XElement>(constraint, element));
    }

    private void ParsePaths(XElement holder, bool isField, List<IdentityPath> into)
    {
        var allowed = new List<string> { "id", "xpath" };
        if (Is11)
        {
            allowed.Add("xpathDefaultNamespace");
        }

        CheckAttributes(holder, allowed);
        CheckId(holder);
        CheckAnnotationOnly(holder);
        string? xpath = (string?)holder.Attribute("xpath");
        if (xpath is null)
        {
            Error(holder, "s4s-att-must-appear", "xs:" + holder.Name.LocalName + " needs an xpath.");
            return;
        }

        string defaultNamespace = string.Empty;
        string? setting = ((string?)holder.Attribute("xpathDefaultNamespace") ?? (string?)Ctx(holder).Root.Attribute("xpathDefaultNamespace"))?.Trim();
        if (setting is not null)
        {
            defaultNamespace = setting switch
            {
                "##local" => string.Empty,
                "##targetNamespace" => Tns(holder),
                "##defaultNamespace" => holder.GetDefaultNamespace().NamespaceName,
                _ => setting,
            };
        }

        List<IdentityPath>? paths = IdentityXPath.Parse(xpath, isField, prefix => holder.GetNamespaceOfPrefix(prefix)?.NamespaceName, defaultNamespace, out string? error);
        if (paths is null)
        {
            Error(holder, isField ? "c-fields-xpaths" : "c-selector-xpath", "The xpath is not in the subset identity constraints allow: " + error + ".");
            return;
        }

        into.AddRange(paths);
    }

    /// <summary>Resolves each keyref's <c>refer</c> to a key or unique constraint with as many fields (XSD 1.1 Part 1 §3.11.6).</summary>
    private void ResolveKeyRefs()
    {
        foreach (KeyValuePair<IdentityConstraint, XElement> entry in _constraintElements)
        {
            IdentityConstraint constraint = entry.Key;
            if (constraint.Kind != IdentityKind.KeyRef || entry.Value.Attribute("refer") is not { } refer)
            {
                continue;
            }

            if (!TryResolveName(entry.Value, refer.Value, out string ns, out string local))
            {
                constraint.IsSupported = false;
                continue;
            }

            if (!_constraintsByName.TryGetValue(CompiledSchema.Key(ns, local), out IdentityConstraint? target))
            {
                if (IsUnloaded(ns))
                {
                    NotSupported("keyref to a constraint another document may declare (Phase 7, slice 6)");
                }
                else
                {
                    Error(entry.Value, "src-resolve", "No key or unique constraint named '" + refer.Value.Trim() + "' is declared.");
                }

                constraint.IsSupported = false;
                continue;
            }

            if (target.Kind == IdentityKind.KeyRef)
            {
                Error(entry.Value, "c-props-correct.1", "A keyref must refer to a key or unique constraint, not to a keyref.");
                constraint.IsSupported = false;
            }
            else if (target.Fields.Count != constraint.Fields.Count)
            {
                Error(entry.Value, "c-props-correct.2", "A keyref and the constraint it refers to need the same number of fields.");
                constraint.IsSupported = false;
            }
            else
            {
                constraint.Refer = target;
            }
        }
    }
}
