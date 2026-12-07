using System;
using System.Numerics;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterNumericFunctions(Registrar r)
    {
        // fn:abs (F&O 1.0 §6.4.2), fn:ceiling (§6.4.3), fn:floor (§6.4.4), fn:round (§6.4.5),
        // fn:round-half-to-even (§6.4.6). An empty argument gives the empty sequence.
        Unary(r, "abs", i => BigInteger.Abs(i), Math.Abs, Math.Abs);
        Unary(r, "ceiling", i => i, Math.Ceiling, CeilingDouble);
        Unary(r, "floor", i => i, Math.Floor, Math.Floor);
        Unary(r, "round", i => i, RoundDecimal, XRound);
        Unary(r, "round-half-to-even", i => i, d => Math.Round(d, MidpointRounding.ToEven), x => Math.Round(x, MidpointRounding.ToEven));
        r.Add(
            "round-half-to-even",
            Sig.NumericOpt,
            new FunctionBody { Scalar = (c, a) => RoundToPrecision((NumericValue?)a[0].EvaluateItem(c), (int)Math.Max(-400, Math.Min(400, Int(a[1], c)))) },
            Dependencies.None,
            Sig.NumericOpt,
            Sig.Integer);
    }

    private static void Unary(Registrar r, string name, Func<BigInteger, BigInteger> integer, Func<decimal, decimal> dec, Func<double, double> dbl)
    {
        r.Add(
            name,
            Sig.NumericOpt,
            new FunctionBody
            {
                Scalar = (c, a) => a[0].EvaluateItem(c) is NumericValue v ? Map(v, integer, dec, dbl) : null,
            },
            Dependencies.None,
            Sig.NumericOpt);
    }

    private static AtomicValue Map(NumericValue v, Func<BigInteger, BigInteger> integer, Func<decimal, decimal> dec, Func<double, double> dbl)
    {
        switch (v.NumericKind)
        {
            case NumericKind.Integer:
                return IntegerValue.Of(integer(((IntegerValue)v).ToBigInteger()), BuiltInTypes.Integer);
            case NumericKind.Decimal:
                return DecimalValue.Of(dec(((DecimalValue)v).Value));
            case NumericKind.Float:
                return FloatValue.Of((float)dbl(v.ToDouble()));
            default:
                return DoubleValue.Of(dbl(v.ToDouble()));
        }
    }

    /// <summary>fn:ceiling over doubles: values in (-1, -0] give negative zero (F&amp;O 1.0 §6.4.3), which .NET Framework's <c>Math.Ceiling</c> does not.</summary>
    private static double CeilingDouble(double x)
    {
        double r = Math.Ceiling(x);
        return r == 0d && (x < 0d || (x == 0d && 1d / x < 0d)) ? -0d : r;
    }

    private static decimal RoundDecimal(decimal d)
    {
        decimal f = Math.Floor(d);
        return d - f >= 0.5m ? f + 1 : f;
    }

    /// <summary>fn:round-half-to-even with a precision (F&amp;O 1.0 §6.4.6): rounds to <paramref name="precision"/> decimal places, which may be negative.</summary>
    private static AtomicValue? RoundToPrecision(NumericValue? v, int precision)
    {
        if (v is null)
        {
            return null;
        }

        switch (v.NumericKind)
        {
            case NumericKind.Integer:
                if (precision >= 0)
                {
                    return IntegerValue.Of(((IntegerValue)v).ToBigInteger(), BuiltInTypes.Integer);
                }

                BigInteger scale = BigInteger.Pow(10, -precision);
                BigInteger q = BigInteger.DivRem(((IntegerValue)v).ToBigInteger(), scale, out BigInteger rem);
                BigInteger twice = BigInteger.Abs(rem) * 2;
                if (twice > scale || (twice == scale && !q.IsEven))
                {
                    q += rem.Sign < 0 ? -1 : 1;
                }

                return IntegerValue.Of(q * scale, BuiltInTypes.Integer);
            case NumericKind.Decimal:
                return DecimalValue.Of(RoundDecimalPlaces(((DecimalValue)v).Value, precision));
            default:
                double x = v.ToDouble();
                if (double.IsNaN(x) || double.IsInfinity(x) || x == 0d)
                {
                    return v;
                }

                double rounded;
                try
                {
                    rounded = (double)RoundDecimalPlaces((decimal)x, precision);
                }
                catch (OverflowException)
                {
                    rounded = x;
                }

                return v.NumericKind == NumericKind.Float ? FloatValue.Of((float)rounded) : DoubleValue.Of(rounded);
        }
    }

    private static decimal RoundDecimalPlaces(decimal d, int precision)
    {
        if (precision >= 0)
        {
            return precision > 28 ? d : Math.Round(d, precision, MidpointRounding.ToEven);
        }

        if (-precision > 28)
        {
            return 0m;
        }

        decimal scale = 1m;
        for (int i = 0; i < -precision; i++)
        {
            scale *= 10m;
        }

        return Math.Round(d / scale, 0, MidpointRounding.ToEven) * scale;
    }
}
