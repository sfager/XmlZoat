using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>One <c>xsl:attribute-set</c> declaration (XSLT 2.0 §10.2): the attributes it makes and the sets it uses.</summary>
internal sealed class AttributeSetDeclaration
{
    public AttributeSetDeclaration(Expression body, int slotCount, string[] uses, int precedence, int order)
    {
        Body = body;
        SlotCount = slotCount;
        Uses = uses;
        Precedence = precedence;
        Order = order;
    }

    /// <summary>The <c>xsl:attribute</c> instructions, which yield attribute nodes.</summary>
    public Expression Body { get; }

    public int SlotCount { get; }

    /// <summary>The <c>use-attribute-sets</c> of the declaration, as Clark names.</summary>
    public string[] Uses { get; }

    public int Precedence { get; }

    public int Order { get; }
}

/// <summary>The attribute sets of a stylesheet by name; declarations that share a name are merged (XSLT 2.0 §10.2).</summary>
internal sealed class AttributeSetTable
{
    private readonly Dictionary<string, List<AttributeSetDeclaration>> _sets = new(StringComparer.Ordinal);

    public bool Contains(string name) => _sets.ContainsKey(name);

    public IEnumerable<KeyValuePair<string, List<AttributeSetDeclaration>>> All => _sets;

    public void Add(string name, AttributeSetDeclaration declaration)
    {
        if (!_sets.TryGetValue(name, out List<AttributeSetDeclaration>? list))
        {
            _sets[name] = list = new List<AttributeSetDeclaration>();
        }

        list.Add(declaration);
    }

    /// <summary>Orders each set's declarations so that a higher import precedence, and a later one at the same precedence, comes last and so wins.</summary>
    public void Freeze()
    {
        foreach (List<AttributeSetDeclaration> list in _sets.Values)
        {
            list.Sort((a, b) =>
            {
                int c = a.Precedence.CompareTo(b.Precedence);
                return c != 0 ? c : a.Order.CompareTo(b.Order);
            });
        }
    }

    /// <summary>Adds the attributes of the named set to <paramref name="results"/>, those of the sets it uses first.</summary>
    public void Expand(string name, DynamicContext context, List<Item> results)
    {
        if (!_sets.TryGetValue(name, out List<AttributeSetDeclaration>? list))
        {
            return;
        }

        using (context.EnterDepth())
        {
            foreach (AttributeSetDeclaration declaration in list)
            {
                foreach (string used in declaration.Uses)
                {
                    Expand(used, context, results);
                }

                // The attributes are evaluated with the focus of the instruction that uses the set, and see global variables only.
                DynamicContext frame = context.CreateFrame(declaration.SlotCount);
                if (context.HasFocus)
                {
                    frame.RestoreFocus(context.SaveFocus());
                }

                SequenceIterator attributes = declaration.Body.Iterate(frame);
                while (attributes.MoveNext())
                {
                    results.Add(attributes.Current);
                }
            }
        }
    }
}

/// <summary><c>use-attribute-sets</c> (XSLT 2.0 §10.2): the attributes of the named sets, to be added before the other attributes of the element.</summary>
internal sealed class UseAttributeSetsExpression : Expression
{
    private readonly string[] _names;
    private readonly AttributeSetTable _table;

    public UseAttributeSetsExpression(string[] names, AttributeSetTable table)
    {
        _names = names;
        _table = table;
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        var results = new List<Item>();
        foreach (string name in _names)
        {
            _table.Expand(name, context, results);
        }

        return SequenceIterator.Of(results.ToArray());
    }
}

/// <summary>Evaluates its operand only when the context item is an element, as <c>use-attribute-sets</c> on <c>xsl:copy</c> does (XSLT 2.0 §11.9.1).</summary>
internal sealed class WhenElementExpression : Expression
{
    private readonly Expression _inner;

    public WhenElementExpression(Expression inner) => _inner = inner;

    public override Expression[] Children => new[] { _inner };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context) =>
        context.HasFocus && context.ContextItem is NodeItem { NodeKind: XmlZoat.Core.Trees.NodeKind.Element, IsAttribute: false, IsNamespace: false }
            ? _inner.Iterate(context)
            : SequenceIterator.Empty;
}
