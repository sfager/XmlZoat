using System;
using System.Collections.Generic;
using System.Xml.Linq;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Schema.Components;

/// <summary>
/// An XPath 2.0 expression of a schema (an assertion's or a type alternative's <c>test</c>), compiled once against the
/// namespaces of the schema document (XSD 1.1 Part 1 §3.13.4.1, §3.12.4). It is immutable; each evaluation uses its own context.
/// </summary>
internal sealed class SchemaXPath
{
    private readonly CompiledExpression _compiled;
    private readonly int _valueSlot;

    /// <summary>The default collection of a schema XPath context is empty; no other collection exists.</summary>
    private sealed class EmptyDefaultCollection : ICollectionResolver
    {
        public static readonly EmptyDefaultCollection Instance = new();

        public IReadOnlyList<string>? ResolveCollection(string? collectionUri) => collectionUri is null ? Array.Empty<string>() : null;
    }

    /// <summary>The source text, trimmed; two type tables are alike only when their tests have the same text.</summary>
    public string Text { get; }

    /// <summary>Whether the expression refers to <c>$value</c>, so it needs the typed value of the element.</summary>
    public bool UsesValue => _valueSlot >= 0;

    private SchemaXPath(CompiledExpression compiled, int valueSlot, string text)
    {
        _compiled = compiled;
        _valueSlot = valueSlot;
        Text = text;
    }

    /// <summary>
    /// Compiles <paramref name="xpath"/> with the namespaces in scope at <paramref name="scope"/>. A static error returns null
    /// with <paramref name="error"/> set; a failure that is not an XPath static error sets <paramref name="gap"/> instead.
    /// <paramref name="baseUri"/> is the static base URI: that of the schema document that holds the expression, or null if unknown.
    /// </summary>
    public static SchemaXPath? Compile(string xpath, XElement scope, string defaultElementNamespace, bool declareValue, string? baseUri, out string? error, out bool gap)
    {
        error = null;
        gap = false;
        var context = new StaticContext { Level = LanguageLevel.XPath20, DefaultElementNamespace = defaultElementNamespace, BaseUri = baseUri };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (XElement? e = scope; e is not null; e = e.Parent)
        {
            foreach (XAttribute a in e.Attributes())
            {
                if (a.IsNamespaceDeclaration && a.Name.LocalName != "xmlns" && seen.Add(a.Name.LocalName))
                {
                    context.DeclareNamespace(a.Name.LocalName, a.Value);
                }
            }
        }

        int slot = -1;
        try
        {
            if (declareValue)
            {
                slot = context.DeclareVariable(new XdmQName(string.Empty, "value"));
            }

            return new SchemaXPath(XPathCompiler.Compile(xpath, context), slot, xpath.Trim());
        }
        catch (XmlZoatStaticException ex)
        {
            error = ex.ErrorCode.LocalName + ": " + ex.Message;
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            gap = true;
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Evaluates the expression as a boolean over <paramref name="context"/> (null for no context item). An XPath dynamic error is false,
    /// as the specification says; any other exception sets <paramref name="gap"/>.
    /// </summary>
    public bool Test(NodeItem? context, Item[]? value, out bool gap)
    {
        gap = false;
        try
        {
            DynamicContext dynamicContext = _compiled.CreateDynamicContext();
            dynamicContext.EnsureSlots(_compiled.SlotCount);
            dynamicContext.CollectionResolver = EmptyDefaultCollection.Instance;
            if (context is not null)
            {
                dynamicContext.SetFocus(context, 1, 1);
            }

            if (_valueSlot >= 0)
            {
                dynamicContext.Variables[_valueSlot] = new SequenceValue(value ?? Array.Empty<Item>());
            }

            return Sequences.EffectiveBooleanValue(_compiled.Root.Iterate(dynamicContext));
        }
        catch (XmlZoatException)
        {
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            gap = true;
            return false;
        }
    }

    /// <summary>
    /// The element with all its content as a parentless tree: the context of an <c>xs:assert</c> (XSD 1.1 Part 1 §3.13.4.1). The delegates give the
    /// type code of an element or attribute, or a negative number for a type the tree cannot annotate, which makes the result null.
    /// </summary>
    public static NodeItem? FullTree(XElement root, Func<XElement, int> elementCode, Func<XAttribute, int> attributeCode)
    {
        var builder = new TreeBuilder(fragment: true, baseUri: string.IsNullOrEmpty(root.BaseUri) ? null : root.BaseUri);
        XElement current = root;
        XNode? next = root.FirstNode;
        if (!StartElement(builder, root, root, elementCode, attributeCode))
        {
            return null;
        }

        while (true)
        {
            if (next is null)
            {
                builder.EndElement();
                if (ReferenceEquals(current, root))
                {
                    break;
                }

                next = current.NextNode;
                current = current.Parent!;
                continue;
            }

            if (next is XElement child)
            {
                if (!StartElement(builder, child, root, elementCode, attributeCode))
                {
                    return null;
                }

                current = child;
                next = child.FirstNode;
            }
            else
            {
                if (next is XText text)
                {
                    builder.Text(text.Value.AsSpan());
                }

                next = next.NextNode;
            }
        }

        return NodeItem.Root(builder.Build());
    }

    private static bool StartElement(TreeBuilder builder, XElement element, XElement root, Func<XElement, int> elementCode, Func<XAttribute, int> attributeCode)
    {
        int code = elementCode(element);
        if (code < 0)
        {
            return false;
        }

        string prefix = element.GetPrefixOfNamespace(element.Name.Namespace) ?? string.Empty;
        builder.StartElement(NamePool.Shared.Allocate(element.Name.NamespaceName, element.Name.LocalName), prefix, code);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        for (XElement? e = element; e is not null; e = ReferenceEquals(e, root) ? null : e.Parent)
        {
            foreach (XAttribute a in e.Attributes())
            {
                if (a.IsNamespaceDeclaration && declared.Add(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName))
                {
                    builder.Namespace(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName, a.Value);
                }
            }
        }

        if (ReferenceEquals(element, root))
        {
            for (XElement? e = root.Parent; e is not null; e = e.Parent)
            {
                foreach (XAttribute a in e.Attributes())
                {
                    if (a.IsNamespaceDeclaration && declared.Add(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName))
                    {
                        builder.Namespace(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName, a.Value);
                    }
                }
            }
        }

        foreach (XAttribute a in element.Attributes())
        {
            if (a.IsNamespaceDeclaration)
            {
                continue;
            }

            int attributeType = attributeCode(a);
            if (attributeType < 0)
            {
                return false;
            }

            string attributePrefix = a.Name.Namespace == XNamespace.None ? string.Empty : element.GetPrefixOfNamespace(a.Name.Namespace) ?? string.Empty;
            builder.Attribute(NamePool.Shared.Allocate(a.Name.NamespaceName, a.Name.LocalName), attributePrefix, a.Value, attributeType);
        }

        return true;
    }

    /// <summary>
    /// The tree a type alternative's test sees: the element and its attributes, without children (XSD 1.1 Part 1 §3.12.4),
    /// as a parentless element.
    /// </summary>
    public static NodeItem ShallowTree(XElement element, IReadOnlyList<XAttribute>? inherited = null)
    {
        var builder = new TreeBuilder(fragment: true, baseUri: string.IsNullOrEmpty(element.BaseUri) ? null : element.BaseUri);
        string prefix = element.GetPrefixOfNamespace(element.Name.Namespace) ?? string.Empty;
        builder.StartElement(NamePool.Shared.Allocate(element.Name.NamespaceName, element.Name.LocalName), prefix, TypeCodes.Untyped);
        var declared = new HashSet<string>(StringComparer.Ordinal);
        for (XElement? e = element; e is not null; e = e.Parent)
        {
            foreach (XAttribute a in e.Attributes())
            {
                if (a.IsNamespaceDeclaration && declared.Add(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName))
                {
                    builder.Namespace(a.Name.LocalName == "xmlns" ? string.Empty : a.Name.LocalName, a.Value);
                }
            }
        }

        foreach (XAttribute a in element.Attributes())
        {
            if (!a.IsNamespaceDeclaration)
            {
                string attributePrefix = a.Name.Namespace == XNamespace.None ? string.Empty : element.GetPrefixOfNamespace(a.Name.Namespace) ?? string.Empty;
                builder.Attribute(NamePool.Shared.Allocate(a.Name.NamespaceName, a.Name.LocalName), attributePrefix, a.Value, TypeCodes.UntypedAtomic);
            }
        }

        if (inherited is not null)
        {
            foreach (XAttribute a in inherited)
            {
                if (element.Attribute(a.Name) is null)
                {
                    string attributePrefix = a.Name.Namespace == XNamespace.None ? string.Empty : a.Parent?.GetPrefixOfNamespace(a.Name.Namespace) ?? string.Empty;
                    builder.Attribute(NamePool.Shared.Allocate(a.Name.NamespaceName, a.Name.LocalName), attributePrefix, a.Value, TypeCodes.UntypedAtomic);
                }
            }
        }

        builder.EndElement();
        return NodeItem.Root(builder.Build());
    }
}

/// <summary>One entry of an element declaration's type table: a test and the type chosen when it holds (XSD 1.1 Part 1 §3.12).</summary>
internal sealed class TypeAlternative
{
    public TypeAlternative(SchemaXPath? test, SimpleTypeDefinition? simple, ComplexTypeDefinition? complex)
    {
        Test = test;
        SimpleType = simple;
        ComplexType = complex;
    }

    /// <summary>The test, or null for the default alternative.</summary>
    public SchemaXPath? Test { get; }

    public SimpleTypeDefinition? SimpleType { get; }

    public ComplexTypeDefinition? ComplexType { get; }
}
