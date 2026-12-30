using System;
using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    /// <summary>The collation for a call: the optional collation argument at <paramref name="index"/>, else the default.</summary>
    private static ICollation Coll(DynamicContext c, Expression[] a, int index) =>
        index < a.Length ? c.ResolveCollation(Str(a[index], c)) : c.DefaultCollation;

    /// <summary>Registers the function with its collation-free arity and with an extra trailing <c>xs:string</c> collation argument.</summary>
    private static void AddCollated(Registrar r, string name, SequenceType returnType, FunctionBody body, params SequenceType[] parameters)
    {
        r.Add(name, returnType, body, Dependencies.None, parameters);
        var withCollation = new SequenceType[parameters.Length + 1];
        parameters.CopyTo(withCollation, 0);
        withCollation[parameters.Length] = Sig.String;
        r.Add(name, returnType, body, Dependencies.None, withCollation);
    }

    private static void RegisterCollated(Registrar r)
    {
        // fn:compare (F&O 1.0 §7.3.2).
        AddCollated(r, "compare", Sig.IntegerOpt, new FunctionBody { Scalar = Compare }, Sig.StringOpt, Sig.StringOpt);

        // fn:contains, fn:starts-with, fn:ends-with (§7.5.1–7.5.3), fn:substring-before, fn:substring-after (§7.5.4–7.5.5).
        AddCollated(r, "contains", Sig.Boolean, new FunctionBody { Boolean = (c, a) => Coll(c, a, 2).IndexOf(Str(a[0], c), Str(a[1], c), 0, out _) >= 0 }, Sig.StringOpt, Sig.StringOpt);
        AddCollated(r, "starts-with", Sig.Boolean, new FunctionBody { Boolean = (c, a) => StartsWith(Coll(c, a, 2), Str(a[0], c), Str(a[1], c)) }, Sig.StringOpt, Sig.StringOpt);
        AddCollated(r, "ends-with", Sig.Boolean, new FunctionBody { Boolean = (c, a) => EndsWith(Coll(c, a, 2), Str(a[0], c), Str(a[1], c)) }, Sig.StringOpt, Sig.StringOpt);
        AddCollated(r, "substring-before", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(SubstringBefore(Coll(c, a, 2), Str(a[0], c), Str(a[1], c))) }, Sig.StringOpt, Sig.StringOpt);
        AddCollated(r, "substring-after", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(SubstringAfter(Coll(c, a, 2), Str(a[0], c), Str(a[1], c))) }, Sig.StringOpt, Sig.StringOpt);

        // fn:index-of (§15.1.4), fn:min (§15.4.4), fn:max (§15.4.5).
        AddCollated(r, "index-of", Sig.IntegerStar, new FunctionBody { Sequence = (c, a) => IndexOf(c, a[0], Atom(a[1], c)!, Coll(c, a, 2)) }, Sig.AtomicStar, Sig.AtomicOne);
        AddCollated(r, "min", Sig.AtomicOpt, new FunctionBody { Scalar = (c, a) => Extreme(c, a[0], max: false, Coll(c, a, 1)) }, Sig.AtomicStar);
        AddCollated(r, "max", Sig.AtomicOpt, new FunctionBody { Scalar = (c, a) => Extreme(c, a[0], max: true, Coll(c, a, 1)) }, Sig.AtomicStar);

        // fn:distinct-values (§15.1.6) and fn:deep-equal (§15.3.1).
        AddCollated(r, "distinct-values", Sig.AtomicStar, new FunctionBody { Sequence = (c, a) => DistinctValues(c, a[0], Coll(c, a, 1)) }, Sig.AtomicStar);
        AddCollated(r, "deep-equal", Sig.Boolean, new FunctionBody { Boolean = (c, a) => DeepEqual(c, a[0].Iterate(c).ToArray(), a[1].Iterate(c).ToArray(), Coll(c, a, 2)) }, Sig.AnyItems, Sig.AnyItems);

        // fn:default-collation (F&O 1.0 §15.5.3).
        r.Add("default-collation", Sig.String, new FunctionBody { Scalar = (c, _) => StringValue.Of(c.DefaultCollation.Uri) });
    }

    private static Int64Value? Compare(DynamicContext c, Expression[] a)
    {
        Item? x = a[0].EvaluateItem(c);
        Item? y = a[1].EvaluateItem(c);
        if (x is null || y is null)
        {
            return null;
        }

        int order = Coll(c, a, 2).Compare(x.GetStringValue(), y.GetStringValue());
        return IntegerValue.Of(order < 0 ? -1 : order > 0 ? 1 : 0);
    }

    private static bool StartsWith(ICollation collation, string s, string t) =>
        t.Length == 0 || collation.IndexOf(s, t, 0, out _) == 0;

    private static bool EndsWith(ICollation collation, string s, string t)
    {
        if (t.Length == 0)
        {
            return true;
        }

        for (int i = collation.IndexOf(s, t, 0, out int length); i >= 0; i = collation.IndexOf(s, t, i + 1, out length))
        {
            if (i + length == s.Length)
            {
                return true;
            }
        }

        return false;
    }

    private static string SubstringBefore(ICollation collation, string s, string t)
    {
        if (t.Length == 0)
        {
            return string.Empty;
        }

        int i = collation.IndexOf(s, t, 0, out _);
        return i < 0 ? string.Empty : s.Substring(0, i);
    }

    private static string SubstringAfter(ICollation collation, string s, string t)
    {
        if (t.Length == 0)
        {
            return s;
        }

        int i = collation.IndexOf(s, t, 0, out int length);
        return i < 0 ? string.Empty : s.Substring(i + length);
    }

    /// <summary>
    /// Whether two atomic values are "the same" for <c>fn:distinct-values</c> and <c>fn:deep-equal</c>: equal under
    /// <c>eq</c>, with untypedAtomic compared as a string, NaN equal to NaN, and incomparable values simply different
    /// (F&amp;O 1.0 §15.1.6, §15.3.1).
    /// </summary>
    private static bool SameValue(AtomicValue a, AtomicValue b, in ComparisonContext cc)
    {
        if (a.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            a = StringValue.Of(a.GetStringValue());
        }

        if (b.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            b = StringValue.Of(b.GetStringValue());
        }

        if (a is NumericValue { IsNaN: true } && b is NumericValue { IsNaN: true })
        {
            return true;
        }

        return ValueComparer.AreComparable(a, b, equalityOnly: true) && ValueComparer.Compare(a, ComparisonOperator.Eq, b, cc);
    }

    private static bool IsStringLike(AtomicValue v) =>
        v.Type.IsSameOrDerivedFrom(BuiltInTypes.String) || v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) || v.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI);

    private static SequenceIterator DistinctValues(DynamicContext c, Expression sequence, ICollation collation)
    {
        var cc = new ComparisonContext(collation, c.ImplicitTimezoneMinutes);
        var kept = new List<AtomicValue>();
        var strings = collation is CodepointCollation ? new HashSet<string>(StringComparer.Ordinal) : null;
        var others = new List<AtomicValue>();
        SequenceIterator it = Sequences.Atomize(sequence.Iterate(c));
        while (it.MoveNext())
        {
            var v = (AtomicValue)it.Current;
            if (strings is not null && IsStringLike(v))
            {
                // Under the codepoint collation, string-like values are equal exactly when their text is, so a hash set decides.
                if (strings.Add(v.GetStringValue()))
                {
                    kept.Add(v);
                }

                continue;
            }

            bool duplicate = false;
            foreach (AtomicValue seen in strings is null ? kept : others)
            {
                if (SameValue(v, seen, cc))
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
            {
                kept.Add(v);
                others.Add(v);
            }
        }

        return SequenceIterator.Of(kept.ToArray());
    }

    private static bool DeepEqual(DynamicContext c, Item[] x, Item[] y, ICollation collation)
    {
        if (x.Length != y.Length)
        {
            return false;
        }

        var cc = new ComparisonContext(collation, c.ImplicitTimezoneMinutes);

        // Nodes are compared with an explicit stack of pairs so that a deeply nested document cannot overflow the call stack.
        var pending = new Stack<KeyValuePair<NodeItem, NodeItem>>();
        for (int i = 0; i < x.Length; i++)
        {
            if (x[i] is NodeItem nx && y[i] is NodeItem ny)
            {
                pending.Push(new KeyValuePair<NodeItem, NodeItem>(nx, ny));
            }
            else if (x[i] is AtomicValue ax && y[i] is AtomicValue ay)
            {
                if (!SameValue(ax, ay, cc))
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        while (pending.Count > 0)
        {
            KeyValuePair<NodeItem, NodeItem> pair = pending.Pop();
            if (!NodesMatch(pair.Key, pair.Value, collation, cc, pending))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares two nodes' own properties, queuing their children for comparison (F&amp;O 1.0 §15.3.1).</summary>
    private static bool NodesMatch(NodeItem a, NodeItem b, ICollation collation, in ComparisonContext cc, Stack<KeyValuePair<NodeItem, NodeItem>> pending)
    {
        if (a.NodeKind != b.NodeKind)
        {
            return false;
        }

        switch (a.NodeKind)
        {
            case NodeKind.Text:
            case NodeKind.Comment:
                return collation.AreEqual(a.GetStringValue(), b.GetStringValue());
            case NodeKind.ProcessingInstruction:
            case NodeKind.Namespace:
                return a.NameCode == b.NameCode && collation.AreEqual(a.GetStringValue(), b.GetStringValue());
            case NodeKind.Attribute:
                return a.NameCode == b.NameCode && SameTypedValue(a, b, cc);
            case NodeKind.Element:
                if (a.NameCode != b.NameCode || !AttributesMatch(a, b, cc))
                {
                    return false;
                }

                break;
        }

        // Elements also need the same kind of content, which decides what is compared. A complex type with simple content counts as simple content.
        ComplexContent kind = ComplexContent.Mixed;
        if (a.NodeKind == NodeKind.Element)
        {
            kind = ContentOf(a);
            if (kind != ContentOf(b))
            {
                return false;
            }

            if (kind == ComplexContent.Simple)
            {
                return SameTypedValue(a, b, cc);
            }

            if (kind == ComplexContent.Empty)
            {
                return true;
            }
        }

        // Children count for comparison unless they are comments or processing instructions, or, with element-only content, text.
        var ca = new List<NodeItem>();
        var cb = new List<NodeItem>();
        foreach (NodeItem n in NodeAxes.Select(a, Axis.Child))
        {
            if (Counts(n, kind))
            {
                ca.Add(n);
            }
        }

        foreach (NodeItem n in NodeAxes.Select(b, Axis.Child))
        {
            if (Counts(n, kind))
            {
                cb.Add(n);
            }
        }

        if (ca.Count != cb.Count)
        {
            return false;
        }

        for (int i = ca.Count - 1; i >= 0; i--)
        {
            pending.Push(new KeyValuePair<NodeItem, NodeItem>(ca[i], cb[i]));
        }

        return true;
    }

    private static bool Counts(NodeItem child, ComplexContent parent) =>
        child.NodeKind == NodeKind.Element || (child.NodeKind == NodeKind.Text && parent != ComplexContent.ElementOnly);

    /// <summary>The kind of content of an element's type annotation; a simple type is simple content.</summary>
    private static ComplexContent ContentOf(NodeItem element)
    {
        int code = element.Tree.TypeCode(element.Index);
        SchemaType? type = code < TypeCodes.BuiltInCount ? BuiltInTypes.Get(code) : element.Tree.Types?.Get(code);
        return type switch
        {
            ComplexSchemaType complex => complex.Content,
            null => ComplexContent.Mixed,
            _ => ComplexContent.Simple,
        };
    }

    private static bool SameTypedValue(NodeItem a, NodeItem b, in ComparisonContext cc)
    {
        AtomicValue[] x = Sequences.ValidatedValue(a) ?? new[] { Sequences.Atomize(a) };
        AtomicValue[] y = Sequences.ValidatedValue(b) ?? new[] { Sequences.Atomize(b) };
        if (x.Length != y.Length)
        {
            return false;
        }

        for (int i = 0; i < x.Length; i++)
        {
            if (!SameValue(x[i], y[i], cc))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AttributesMatch(NodeItem a, NodeItem b, in ComparisonContext cc)
    {
        var mine = new List<NodeItem>(NodeAxes.Select(a, Axis.Attribute));
        var theirs = new List<NodeItem>(NodeAxes.Select(b, Axis.Attribute));
        if (mine.Count != theirs.Count)
        {
            return false;
        }

        foreach (NodeItem attribute in mine)
        {
            bool found = false;
            foreach (NodeItem other in theirs)
            {
                if (attribute.NameCode == other.NameCode)
                {
                    found = SameTypedValue(attribute, other, cc);
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }
}
