using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>One <c>xsl:sort</c> key (XSLT 2.0 §13.1). The attribute value templates are evaluated once, in the focus of the instruction that sorts.</summary>
internal sealed class SortKey
{
    public SortKey(Expression select, Expression? order, Expression? dataType, Expression? collation)
    {
        Select = select;
        Order = order;
        DataType = dataType;
        Collation = collation;
    }

    public Expression Select { get; }

    public Expression? Order { get; }

    public Expression? DataType { get; }

    public Expression? Collation { get; }
}

/// <summary>Sorts a sequence by the keys of <c>xsl:sort</c> elements; the sort is stable (XSLT 2.0 §13.1.1).</summary>
internal static class Sorter
{
    private enum KeyKind
    {
        Typed,
        Text,
        Number,
    }

    private sealed class Prepared
    {
        public bool Descending;
        public KeyKind Kind;
        public ICollation Collation = CodepointCollation.Instance;
        public AtomicValue?[] Values = Array.Empty<AtomicValue?>();
        public double[] Numbers = Array.Empty<double>();
    }

    /// <summary>Returns <paramref name="items"/> in the order the keys give.</summary>
    public static Item[] Sort(DynamicContext context, Item[] items, SortKey[] keys)
    {
        if (items.Length < 2)
        {
            return items;
        }

        int[] order = SortOrder(context, items, keys, null);
        var sorted = new Item[items.Length];
        for (int i = 0; i < sorted.Length; i++)
        {
            sorted[i] = items[order[i]];
        }

        return sorted;
    }

    /// <summary>The indexes of <paramref name="items"/> in the order the keys give; <paramref name="enter"/> runs before the keys of item <c>i</c> are evaluated.</summary>
    public static int[] SortOrder(DynamicContext context, Item[] items, SortKey[] keys, Action<int>? enter)
    {
        var prepared = new Prepared[keys.Length];
        for (int k = 0; k < keys.Length; k++)
        {
            prepared[k] = Prepare(context, keys[k], items, enter);
        }

        int[] order = new int[items.Length];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        var comparison = context.ImplicitTimezoneMinutes;
        try
        {
            Array.Sort(order, (x, y) =>
        {
            for (int k = 0; k < prepared.Length; k++)
            {
                int c = CompareKey(prepared[k], x, y, comparison);
                if (c != 0)
                {
                    return prepared[k].Descending ? -c : c;
                }
            }

            return x.CompareTo(y);
        });
        }
        catch (InvalidOperationException ex) when (ex.InnerException is XmlZoatException inner)
        {
            throw inner;
        }

        return order;
    }

    private static Prepared Prepare(DynamicContext context, SortKey key, Item[] items, Action<int>? enter)
    {
        var result = new Prepared();
        string? order = key.Order?.EvaluateItem(context)?.GetStringValue().Trim();
        if (order is not null && order != "ascending" && order != "descending")
        {
            throw XsltErrors.Error("XTDE0030", "The sort order '" + order + "' is not 'ascending' or 'descending'.");
        }

        result.Descending = order == "descending";
        string? dataType = key.DataType?.EvaluateItem(context)?.GetStringValue().Trim();
        result.Kind = dataType switch
        {
            null => KeyKind.Typed,
            "text" => KeyKind.Text,
            "number" => KeyKind.Number,
            _ => throw XsltErrors.Error("XTDE0030", "The sort data type '" + dataType + "' is not 'text' or 'number'."),
        };
        if (key.Collation?.EvaluateItem(context)?.GetStringValue().Trim() is { Length: > 0 } collation)
        {
            result.Collation = context.ResolveCollation(collation);
        }
        else
        {
            result.Collation = context.DefaultCollation;
        }

        result.Values = new AtomicValue?[items.Length];
        result.Numbers = new double[items.Length];
        DynamicContext.SavedFocus saved = context.SaveFocus();
        try
        {
            for (int i = 0; i < items.Length; i++)
            {
                context.SetFocus(items[i], i + 1, items.Length);
                enter?.Invoke(i);
                SequenceIterator atoms = Sequences.Atomize(key.Select.Iterate(context));
                AtomicValue? value = null;
                if (atoms.MoveNext())
                {
                    value = (AtomicValue)atoms.Current;
                    if (atoms.MoveNext())
                    {
                        throw XsltErrors.Error("XTTE1020", "A sort key evaluates to a sequence of more than one item.");
                    }
                }

                result.Values[i] = value;
                if (result.Kind == KeyKind.Number)
                {
                    result.Numbers[i] = value is null ? double.NaN : ToNumber(value.GetStringValue());
                }
            }
        }
        finally
        {
            context.RestoreFocus(saved);
        }

        return result;
    }

    private static double ToNumber(string text)
    {
        string trimmed = text.Trim();
        switch (trimmed)
        {
            case "INF" or "+INF":
                return double.PositiveInfinity;
            case "-INF":
                return double.NegativeInfinity;
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;
    }

    /// <summary>An empty key sorts before every other, and NaN sorts with it.</summary>
    private static int CompareKey(Prepared p, int x, int y, int timezone)
    {
        if (p.Kind == KeyKind.Number)
        {
            double a = p.Numbers[x];
            double b = p.Numbers[y];
            bool aNaN = double.IsNaN(a);
            bool bNaN = double.IsNaN(b);
            if (aNaN || bNaN)
            {
                return aNaN && bNaN ? 0 : aNaN ? -1 : 1;
            }

            return a.CompareTo(b);
        }

        AtomicValue? va = p.Values[x];
        AtomicValue? vb = p.Values[y];
        if (va is null || vb is null)
        {
            return va is null && vb is null ? 0 : va is null ? -1 : 1;
        }

        if (p.Kind == KeyKind.Text)
        {
            return p.Collation.Compare(va.GetStringValue(), vb.GetStringValue());
        }

        if (va is NumericValue na && na.IsNaN)
        {
            return vb is NumericValue nb && nb.IsNaN ? 0 : -1;
        }

        if (vb is NumericValue { IsNaN: true })
        {
            return 1;
        }

        int? c = ValueComparer.CompareOrder(va, vb, new ComparisonContext(p.Collation, timezone));
        if (c is null)
        {
            // Untyped values and strings compare as strings; anything else is a type error.
            if (IsStringLike(va) && IsStringLike(vb))
            {
                return p.Collation.Compare(va.GetStringValue(), vb.GetStringValue());
            }

            throw XsltErrors.Error("XTTE1020", "Two sort keys cannot be compared.");
        }

        return c.Value;
    }

    private static bool IsStringLike(AtomicValue value) => value is StringValue;
}
