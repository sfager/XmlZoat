using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

/// <summary>Substitution groups (XSD 1.1 Part 1 §3.3.2, §3.3.6).</summary>
internal sealed partial class SchemaDocumentChecker
{
    private readonly HashSet<ElementDeclaration> _elementsInProgress = new();

    /// <summary>Resolves the heads named by <c>substitutionGroup</c> (a list in XSD 1.1, one name in XSD 1.0) and fills them in first.</summary>
    private List<ElementDeclaration> ResolveHeads(ElementDeclaration decl, XElement element, string text)
    {
        var heads = new List<ElementDeclaration>();
        string[] names = Is11 ? text.Split(new[] { ' ', '\t', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries) : new[] { text };
        if (names.Length == 0)
        {
            Error(element, "s4s-att-invalid-value", "substitutionGroup is empty.");
        }

        foreach (string name in names)
        {
            if (!TryResolveName(element, name, out string ns, out string local))
            {
                decl.IsSupported = false;
                continue;
            }

            if (!_elementIndex.TryGetValue(CompiledSchema.Key(ns, local), out XElement? headElement))
            {
                if (IsUnloaded(ns))
                {
                    NotSupported("substitution group head that another document may declare (Phase 7, slice 6)");
                }
                else
                {
                    // A missing component is no error until it is used (saxon missing002). In XSD 1.0 the declaration then stands
                    // on its own, with its own type or xs:anyType; XSD 1.1 leaves it undecided.
                    decl.IsSupported &= !Is11;
                    continue;
                }

                decl.IsSupported = false;
                continue;
            }

            ElementDeclaration head = _elementDecls[headElement];
            if (ReferenceEquals(head, decl) || _elementsInProgress.Contains(head))
            {
                Error(element, "e-props-correct.3", "The substitution group of '" + decl.Name + "' is circular.");
                decl.IsSupported = false;
                continue;
            }

            FillElement(head, headElement, isTopLevel: true);
            if (!heads.Contains(head))
            {
                heads.Add(head);
            }
        }

        decl.Heads.AddRange(heads);
        return heads;
    }

    /// <summary>Checks each member's type against its head's and works out which elements may stand for each head.</summary>
    private void ComputeSubstitutionGroups()
    {
        var direct = new Dictionary<ElementDeclaration, List<ElementDeclaration>>();
        foreach (KeyValuePair<XElement, ElementDeclaration> entry in _elementDecls.ToList())
        {
            ElementDeclaration member = entry.Value;
            foreach (ElementDeclaration head in member.Heads)
            {
                if (!direct.TryGetValue(head, out List<ElementDeclaration>? members))
                {
                    direct[head] = members = new List<ElementDeclaration>();
                }

                members.Add(member);
                if (HasType(head) && HasType(member))
                {
                    string? reason = TypeDerivation.Check(head.SimpleType, head.ComplexType, member.SimpleType, member.ComplexType, head.Final, useTypeBlock: false);
                    if (reason is not null)
                    {
                        Error(entry.Key, "e-props-correct.4", "The type of '" + member.Name + "' does not derive from its head's: " + reason + ".");
                    }
                }
            }
        }

        foreach (KeyValuePair<ElementDeclaration, List<ElementDeclaration>> group in direct)
        {
            ElementDeclaration head = group.Key;
            if (head.Block.Contains("substitution"))
            {
                continue;
            }

            var seen = new HashSet<ElementDeclaration> { head };
            // Pushed last first, so that the members come out in the order they were declared: an XSD 1.0 restriction can depend on it.
            var stack = new Stack<ElementDeclaration>();
            for (int i = group.Value.Count - 1; i >= 0; i--)
            {
                stack.Push(group.Value[i]);
            }

            while (stack.Count > 0)
            {
                ElementDeclaration member = stack.Pop();
                if (!seen.Add(member))
                {
                    continue;
                }

                if (direct.TryGetValue(member, out List<ElementDeclaration>? further))
                {
                    for (int i = further.Count - 1; i >= 0; i--)
                    {
                        stack.Push(further[i]);
                    }
                }

                if (!HasType(head) || !HasType(member) || TypeDerivation.Check(head.SimpleType, head.ComplexType, member.SimpleType, member.ComplexType, head.Block, useTypeBlock: true) is null)
                {
                    head.Members.Add(member);
                }
            }
        }
    }

    private static bool HasType(ElementDeclaration declaration) => declaration.SimpleType is not null || declaration.ComplexType is not null;
}
