using System;
using System.Globalization;
using System.Text;
using XmlZoat.Core.Platform;

namespace XmlZoat.Core.Items;

/// <summary>Canonical string forms and exact conversions for numeric values (F&amp;O 1.0 §17.1.2, §17.1.3).</summary>
internal static class NumericFormat
{
    private static readonly char[] ExponentChars = { 'E', 'e' };

    private static readonly double[] PowersOfTen =
    {
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
        1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
    };

    /// <summary>
    /// F&amp;O 1.0 §17.1.2: an integral decimal is written as an integer; otherwise the canonical
    /// decimal form with no trailing zeros and no leading <c>+</c>.
    /// </summary>
    public static string FormatDecimal(decimal value)
    {
        if (value == 0m)
        {
            return "0";
        }

        string s = value.ToString(CultureInfo.InvariantCulture);
        int point = s.IndexOf('.');
        if (point < 0)
        {
            return s;
        }

        int end = s.Length;
        while (s[end - 1] == '0')
        {
            end--;
        }

        if (end - 1 == point)
        {
            end--;
        }

        return s.Substring(0, end);
    }

    /// <summary>F&amp;O 1.0 §17.1.2 rules for casting <c>xs:double</c> to <c>xs:string</c>.</summary>
    public static string FormatDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "INF" : "-INF";
        }

        if (value == 0d)
        {
            return IsNegativeZero(value) ? "-0" : "0";
        }

        double abs = Math.Abs(value);
        return FormatDigits(FloatingPoint.ToShortestRoundTrip(value), abs >= 1e-6 && abs < 1e6);
    }

    /// <summary>F&amp;O 1.0 §17.1.2 rules for casting <c>xs:float</c> to <c>xs:string</c>.</summary>
    public static string FormatFloat(float value)
    {
        if (float.IsNaN(value))
        {
            return "NaN";
        }

        if (float.IsInfinity(value))
        {
            return value > 0 ? "INF" : "-INF";
        }

        if (value == 0f)
        {
            return FloatingPoint.SingleToInt32Bits(value) < 0 ? "-0" : "0";
        }

        float abs = Math.Abs(value);
        return FormatDigits(FloatingPoint.ToShortestRoundTrip(value), abs >= 1e-6f && abs < 1e6f);
    }

    /// <summary>Whether <paramref name="value"/> is negative zero.</summary>
    public static bool IsNegativeZero(double value) => value == 0d && BitConverter.DoubleToInt64Bits(value) < 0;

    /// <summary>
    /// Converts a decimal to the nearest double, as <c>xs:double(SV cast as xs:string)</c> requires
    /// (F&amp;O 1.0 §17.1.3.2). Uses exact arithmetic when both the coefficient and the power of ten
    /// are exactly representable, and correctly rounded parsing otherwise.
    /// </summary>
    public static double DecimalToDouble(decimal value)
    {
        int[] bits = decimal.GetBits(value);
        int scale = (bits[3] >> 16) & 0xFF;
        if (bits[2] == 0 && (bits[1] & 0xFFE00000) == 0 && scale < PowersOfTen.Length)
        {
            // The 96-bit coefficient fits in 53 bits, so it and 10^scale are exact doubles and one
            // IEEE division is correctly rounded.
            double coefficient = ((long)(uint)bits[1] << 32) | (uint)bits[0];
            double result = coefficient / PowersOfTen[scale];
            return bits[3] < 0 ? -result : result;
        }

        return FloatingPoint.ParseDouble(FormatDecimal(value));
    }

    /// <summary>
    /// F&amp;O 1.0 §17.1.3.1: a double becomes a float by truncating its mantissa toward zero (not by
    /// rounding); an exponent above the float range gives infinity and below it gives zero.
    /// </summary>
    public static float DoubleToFloat(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0d)
        {
            return (float)value;
        }

        double abs = Math.Abs(value);
        if (abs >= 3.4028236692093846346e38)
        {
            // m x 2^e with a 24-bit m and e above 104: positive or negative infinity.
            return value > 0 ? float.PositiveInfinity : float.NegativeInfinity;
        }

        float nearest = (float)value;
        if (float.IsInfinity(nearest) || Math.Abs((double)nearest) > abs)
        {
            // Rounding to nearest moved away from zero; step back one unit in the last place.
            int bits = FloatingPoint.SingleToInt32Bits(float.IsInfinity(nearest) ? (value > 0 ? float.PositiveInfinity : float.NegativeInfinity) : nearest);
            nearest = FloatingPoint.Int32BitsToSingle(bits - 1);
        }

        return nearest;
    }

    /// <summary>
    /// Lays out the digits of a shortest round-trip string either as a decimal (no exponent) or in
    /// the canonical scientific form <c>d.dddEn</c> (F&amp;O 1.0 §17.1.2).
    /// </summary>
    private static string FormatDigits(string roundTrip, bool asDecimal)
    {
        bool negative = roundTrip[0] == '-';
        int start = negative ? 1 : 0;
        int e = roundTrip.IndexOfAny(ExponentChars);
        int exponent = 0;
        string mantissa = e < 0 ? roundTrip.Substring(start) : roundTrip.Substring(start, e - start);
        if (e >= 0)
        {
            exponent = int.Parse(roundTrip.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        int point = mantissa.IndexOf('.');
        string digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        int pointPosition = (point < 0 ? mantissa.Length : point) + exponent;

        int lead = 0;
        while (lead < digits.Length - 1 && digits[lead] == '0')
        {
            lead++;
        }

        digits = digits.Substring(lead);
        pointPosition -= lead;
        digits = digits.TrimEnd('0');

        var sb = new StringBuilder(digits.Length + 8);
        if (negative)
        {
            sb.Append('-');
        }

        if (asDecimal)
        {
            if (pointPosition <= 0)
            {
                sb.Append("0.").Append('0', -pointPosition).Append(digits);
            }
            else if (pointPosition >= digits.Length)
            {
                sb.Append(digits).Append('0', pointPosition - digits.Length);
            }
            else
            {
                sb.Append(digits, 0, pointPosition).Append('.').Append(digits, pointPosition, digits.Length - pointPosition);
            }
        }
        else
        {
            sb.Append(digits[0]).Append('.');
            if (digits.Length > 1)
            {
                sb.Append(digits, 1, digits.Length - 1);
            }
            else
            {
                sb.Append('0');
            }

            sb.Append('E').Append((pointPosition - 1).ToString(CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
