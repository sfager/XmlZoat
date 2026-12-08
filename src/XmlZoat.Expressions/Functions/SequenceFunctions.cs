using System;
using System.Collections.Generic;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterSequenceFunctions(Registrar r)
    {
        // fn:empty (§15.1.3) and fn:exists (§15.1.2): read at most one item.
        r.Add("empty", Sig.Boolean, new FunctionBody { Boolean = (c, a) => !a[0].Iterate(c).MoveNext() }, Dependencies.None, Sig.AnyItems);
        r.Add("exists", Sig.Boolean, new FunctionBody { Boolean = (c, a) => a[0].Iterate(c).MoveNext() }, Dependencies.None, Sig.AnyItems);

        // fn:count (§15.4.1).
        r.Add("count", Sig.Integer, new FunctionBody { Scalar = (c, a) => IntegerValue.Of(Count(a[0].Iterate(c))) }, Dependencies.None, Sig.AnyItems);

        // fn:reverse (§15.1.6).
        r.Add("reverse", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => ReverseIterator.Of(a[0].Iterate(c)) }, Dependencies.None, Sig.AnyItems);

        // fn:unordered (§15.1.5): any order is allowed, and the given order is the cheapest.
        r.Add("unordered", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => a[0].Iterate(c) }, Dependencies.None, Sig.AnyItems);

        // fn:subsequence (§15.1.10).
        r.Add("subsequence", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => Subsequence(a[0].Iterate(c), Dbl(a[1], c), null) }, Dependencies.None, Sig.AnyItems, Sig.Double);
        r.Add("subsequence", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => Subsequence(a[0].Iterate(c), Dbl(a[1], c), Dbl(a[2], c)) }, Dependencies.None, Sig.AnyItems, Sig.Double, Sig.Double);

        // fn:remove (§15.1.9) and fn:insert-before (§15.1.8).
        r.Add("remove", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => Remove(a[0].Iterate(c), Int(a[1], c)) }, Dependencies.None, Sig.AnyItems, Sig.Integer);
        r.Add("insert-before", Sig.AnyItems, new FunctionBody { Sequence = (c, a) => InsertBefore(a[0].Iterate(c), Int(a[1], c), a[2].Iterate(c)) }, Dependencies.None, Sig.AnyItems, Sig.Integer, Sig.AnyItems);


        // fn:zero-or-one (§15.2.1), fn:one-or-more (§15.2.2), fn:exactly-one (§15.2.3).
        r.Add("zero-or-one", new SequenceType(ItemType.AnyItem, true, false), new FunctionBody { Sequence = (c, a) => Cardinality(a[0].Iterate(c), 0, 1, ErrorCodes.FORG0003, "fn:zero-or-one") }, Dependencies.None, Sig.AnyItems);
        r.Add("one-or-more", new SequenceType(ItemType.AnyItem, false, true), new FunctionBody { Sequence = (c, a) => Cardinality(a[0].Iterate(c), 1, int.MaxValue, ErrorCodes.FORG0004, "fn:one-or-more") }, Dependencies.None, Sig.AnyItems);
        r.Add("exactly-one", SequenceType.OneItem, new FunctionBody { Sequence = (c, a) => Cardinality(a[0].Iterate(c), 1, 1, ErrorCodes.FORG0005, "fn:exactly-one") }, Dependencies.None, Sig.AnyItems);
    }

    private static double Dbl(Expression e, DynamicContext c) => ((NumericValue)e.EvaluateItem(c)!).ToDouble();

    private static long Int(Expression e, DynamicContext c)
    {
        var i = (IntegerValue)e.EvaluateItem(c)!;
        return i.TryGetInt64(out long v) ? v : i.Sign < 0 ? long.MinValue : long.MaxValue;
    }

    private static long Count(SequenceIterator it)
    {
        if (it.KnownLength >= 0)
        {
            return it.KnownLength;
        }

        long n = 0;
        while (it.MoveNext())
        {
            n++;
        }

        return n;
    }

    /// <summary>fn:round as XPath 2.0 defines it: the nearest integer, halves toward positive infinity.</summary>
    internal static double XRound(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x))
        {
            return x;
        }

        double f = Math.Floor(x);
        double r = x - f >= 0.5 ? f + 1 : f;
        return r == 0d && (x < 0d || (x == 0d && 1d / x < 0d)) ? -0d : r;
    }

    private static SequenceIterator Subsequence(SequenceIterator source, double start, double? length)
    {
        if (double.IsNaN(start) || (length.HasValue && double.IsNaN(length.Value)))
        {
            return SequenceIterator.Empty;
        }

        double first = XRound(start);
        double end = length.HasValue ? first + XRound(length.Value) : double.PositiveInfinity;
        return new SubsequenceIterator(source, first, double.IsNaN(end) ? double.NegativeInfinity : end);
    }

    private sealed class SubsequenceIterator : SequenceIterator
    {
        private readonly SequenceIterator _source;
        private readonly double _first;
        private readonly double _end;
        private double _position;

        public SubsequenceIterator(SequenceIterator source, double first, double end)
        {
            _source = source;
            _first = first;
            _end = end;
        }

        public override bool MoveNext()
        {
            while (_position + 1 < _end && _source.MoveNext())
            {
                _position++;
                if (_position >= _first)
                {
                    Current = _source.Current;
                    return true;
                }
            }

            return false;
        }
    }

    private static SequenceIterator Remove(SequenceIterator source, long position)
    {
        Item[] items = source.ToArray();
        if (position < 1 || position > items.Length)
        {
            return SequenceIterator.Of(items);
        }

        var result = new Item[items.Length - 1];
        Array.Copy(items, 0, result, 0, (int)position - 1);
        Array.Copy(items, (int)position, result, (int)position - 1, items.Length - (int)position);
        return SequenceIterator.Of(result);
    }

    private static SequenceIterator InsertBefore(SequenceIterator target, long position, SequenceIterator inserts)
    {
        Item[] items = target.ToArray();
        Item[] extra = inserts.ToArray();
        int at = position < 1 ? 0 : position > items.Length ? items.Length : (int)position - 1;
        var result = new Item[items.Length + extra.Length];
        Array.Copy(items, 0, result, 0, at);
        Array.Copy(extra, 0, result, at, extra.Length);
        Array.Copy(items, at, result, at + extra.Length, items.Length - at);
        return SequenceIterator.Of(result);
    }

    private static SequenceIterator IndexOf(DynamicContext c, Expression sequence, AtomicValue search, ICollation collation)
    {
        var cc = new ComparisonContext(collation, c.ImplicitTimezoneMinutes);
        AtomicValue needle = AsComparable(search);
        var positions = new List<Item>();
        SequenceIterator it = sequence.Iterate(c);
        long position = 0;
        while (it.MoveNext())
        {
            position++;
            AtomicValue v = AsComparable(Sequences.Atomize(it.Current));
            if (ValueComparer.AreComparable(v, needle, equalityOnly: true) && ValueComparer.Compare(v, ComparisonOperator.Eq, needle, cc))
            {
                positions.Add(IntegerValue.Of(position));
            }
        }

        return SequenceIterator.Of(positions.ToArray());
    }

    /// <summary>untypedAtomic compares as a string in these functions (F&amp;O 1.0 §15.1.4).</summary>
    private static AtomicValue AsComparable(AtomicValue v) =>
        v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic) ? StringValue.Of(v.GetStringValue()) : v;

    private static SequenceIterator Cardinality(SequenceIterator source, int min, int max, XdmQName code, string function)
    {
        Item[] items = source.ToArray();
        if (items.Length < min || items.Length > max)
        {
            throw ErrorCodes.CreateException(code, function + " was called with a sequence of " + items.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " items.");
        }

        return SequenceIterator.Of(items);
    }

    private static void RegisterAggregates(Registrar r)
    {
        // fn:sum (§15.4.2), fn:avg (§15.4.3), fn:min (§15.4.4), fn:max (§15.4.5).
        r.Add("sum", Sig.AtomicOpt, new FunctionBody { Scalar = (c, a) => Sum(c, a[0], IntegerValue.Zero) }, Dependencies.None, Sig.AtomicStar);
        r.Add("sum", Sig.AtomicOpt, new FunctionBody { Scalar = (c, a) => Sum(c, a[0], Atom(a[1], c)) }, Dependencies.None, Sig.AtomicStar, Sig.AtomicOpt);
        r.Add("avg", Sig.AtomicOpt, new FunctionBody { Scalar = Average }, Dependencies.None, Sig.AtomicStar);
    }

    private static AtomicValue ToSummable(AtomicValue v, string function)
    {
        if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
        {
            return AtomicCaster.Cast(v, BuiltInTypes.Double, CastContext.Default);
        }

        if (v is NumericValue)
        {
            return v;
        }

        if (v is DurationValue d && (d.Type.IsSameOrDerivedFrom(BuiltInTypes.YearMonthDuration) || d.Type.IsSameOrDerivedFrom(BuiltInTypes.DayTimeDuration)))
        {
            return v;
        }

        throw ErrorCodes.CreateException(ErrorCodes.FORG0006, function + " cannot be applied to a value of type " + v.Type.DisplayName + ".");
    }

    private static AtomicValue? Sum(DynamicContext c, Expression sequence, AtomicValue? zero)
    {
        SequenceIterator it = Sequences.Atomize(sequence.Iterate(c));
        if (!it.MoveNext())
        {
            return zero;
        }

        AtomicValue total = ToSummable((AtomicValue)it.Current, "fn:sum");
        while (it.MoveNext())
        {
            total = Add(total, ToSummable((AtomicValue)it.Current, "fn:sum"), c, "fn:sum");
        }

        return total;
    }

    private static AtomicValue Add(AtomicValue a, AtomicValue b, DynamicContext c, string function)
    {
        try
        {
            return Arithmetic.Evaluate(ArithmeticOperator.Add, a, b, c.ImplicitTimezoneMinutes);
        }
        catch (XmlZoatTypeException)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FORG0006, function + " cannot add " + a.Type.DisplayName + " and " + b.Type.DisplayName + ".");
        }
    }

    private static AtomicValue? Average(DynamicContext c, Expression[] a)
    {
        SequenceIterator it = Sequences.Atomize(a[0].Iterate(c));
        if (!it.MoveNext())
        {
            return null;
        }

        AtomicValue total = ToSummable((AtomicValue)it.Current, "fn:avg");
        long count = 1;
        while (it.MoveNext())
        {
            total = Add(total, ToSummable((AtomicValue)it.Current, "fn:avg"), c, "fn:avg");
            count++;
        }

        return Arithmetic.Evaluate(ArithmeticOperator.Divide, total, IntegerValue.Of(count), c.ImplicitTimezoneMinutes);
    }

    private static AtomicValue? Extreme(DynamicContext c, Expression sequence, bool max, ICollation collation)
    {
        SequenceIterator it = Sequences.Atomize(sequence.Iterate(c));
        var cc = new ComparisonContext(collation, c.ImplicitTimezoneMinutes);
        AtomicValue? best = null;
        AtomicValue? bestOriginal = null;
        bool allUri = true;
        NumericKind top = NumericKind.Integer;
        bool numeric = false;
        bool nan = false;
        while (it.MoveNext())
        {
            AtomicValue original = (AtomicValue)it.Current;
            AtomicValue v = original;
            allUri &= original.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI);
            if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.UntypedAtomic))
            {
                v = AtomicCaster.Cast(v, BuiltInTypes.Double, CastContext.Default);
            }
            else if (v.Type.IsSameOrDerivedFrom(BuiltInTypes.AnyURI))
            {
                v = StringValue.Of(v.GetStringValue());
            }

            if (v is NumericValue n)
            {
                numeric = true;
                top = n.NumericKind > top ? n.NumericKind : top;
                if (n.IsNaN)
                {
                    nan = true;
                    continue;
                }
            }

            // A value must have an order, even when it is the only one (F&O 1.0 §15.4.4, §15.4.5).
            if (!ValueComparer.AreComparable(v, v, equalityOnly: false))
            {
                throw ErrorCodes.CreateException(ErrorCodes.FORG0006, "fn:" + (max ? "max" : "min") + " is not defined for values of type " + v.Type.DisplayName + ".");
            }

            if (best is null)
            {
                best = v;
                bestOriginal = original;
                continue;
            }

            if (!ValueComparer.AreComparable(v, best, equalityOnly: false))
            {
                throw ErrorCodes.CreateException(ErrorCodes.FORG0006, "fn:" + (max ? "max" : "min") + " cannot compare " + v.Type.DisplayName + " with " + best.Type.DisplayName + ".");
            }

            int? order = ValueComparer.CompareOrder(v, best, cc);
            if (order is int o && (max ? o > 0 : o < 0))
            {
                best = v;
                bestOriginal = original;
            }
        }

        if (nan)
        {
            return top == NumericKind.Float ? FloatValue.Of(float.NaN) : DoubleValue.NaN;
        }

        if (best is NumericValue && numeric)
        {
            return PromoteTo(best, top);
        }

        // xs:anyURI values are compared as strings; the result is an xs:anyURI only if every value was one.
        return allUri && bestOriginal is not null ? bestOriginal : best;
    }

    private static AtomicValue PromoteTo(AtomicValue v, NumericKind kind)
    {
        var n = (NumericValue)v;
        return kind switch
        {
            NumericKind.Double => n.NumericKind == NumericKind.Double ? n : DoubleValue.Of(n.ToDouble()),
            NumericKind.Float => n.NumericKind == NumericKind.Float ? n : FloatValue.Of(n.ToFloat()),
            NumericKind.Decimal => n is IntegerValue ? AtomicCaster.Cast(n, BuiltInTypes.Decimal, CastContext.Default) : n,
            _ => n,
        };
    }
}
