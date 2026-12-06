using System;
using System.Globalization;

namespace XmlZoat.Core.Platform;

/// <summary>
/// Round-trip formatting and parsing of <see cref="double"/> and <see cref="float"/> values.
/// </summary>
/// <remarks>
/// <para>
/// .NET Core 3.0 and later format with the shortest round-trippable digit string ("R") and parse
/// with correct IEEE 754 rounding, returning infinity on overflow. .NET Framework (net462, and
/// netstandard2.0 when it runs on Framework) does neither reliably: "R" can fail to round-trip and
/// parsing a value out of range throws <see cref="OverflowException"/>. This shim gives callers the
/// .NET Core behaviour on every target. Framework parsing also drops the sign of negative zero,
/// which this shim restores.
/// </para>
/// <para>
/// Parsing on .NET Framework may still differ from correct rounding in the last bit for inputs with
/// more than 17 significant digits; that is a known platform limitation.
/// </para>
/// </remarks>
internal static class FloatingPoint
{
    private const NumberStyles ParseStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    /// <summary>Formats <paramref name="value"/> as the shortest string that parses back to the same double.</summary>
    /// <param name="value">A finite value.</param>
    public static string ToShortestRoundTrip(double value)
    {
#if NETCOREAPP3_0_OR_GREATER
        return value.ToString("R", CultureInfo.InvariantCulture);
#else
        for (int precision = 15; precision < 17; precision++)
        {
            string candidate = value.ToString("G" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (ParseDouble(candidate) == value)
            {
                return candidate;
            }
        }

        return value.ToString("G17", CultureInfo.InvariantCulture);
#endif
    }

    /// <summary>Formats <paramref name="value"/> as the shortest string that parses back to the same float.</summary>
    /// <param name="value">A finite value.</param>
    public static string ToShortestRoundTrip(float value)
    {
#if NETCOREAPP3_0_OR_GREATER
        return value.ToString("R", CultureInfo.InvariantCulture);
#else
        for (int precision = 6; precision < 9; precision++)
        {
            string candidate = value.ToString("G" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (ParseSingle(candidate) == value)
            {
                return candidate;
            }
        }

        return value.ToString("G9", CultureInfo.InvariantCulture);
#endif
    }

    /// <summary>
    /// Parses a string already validated as an unsigned or signed decimal or scientific number
    /// (no "INF" or "NaN"). Values too large return infinity; values too small return zero.
    /// </summary>
    public static double ParseDouble(string text)
    {
#if NETCOREAPP3_0_OR_GREATER
        return double.Parse(text, ParseStyles, CultureInfo.InvariantCulture);
#else
        bool negative = text.Length > 0 && text[0] == '-';
        try
        {
            double result = double.Parse(text, ParseStyles, CultureInfo.InvariantCulture);

            // .NET Framework loses the sign of negative zero.
            return result == 0d && negative ? -0d : result;
        }
        catch (OverflowException)
        {
            return negative ? double.NegativeInfinity : double.PositiveInfinity;
        }
#endif
    }

    /// <summary>Single-precision counterpart of <see cref="ParseDouble(string)"/>.</summary>
    public static float ParseSingle(string text)
    {
#if NETCOREAPP3_0_OR_GREATER
        return float.Parse(text, ParseStyles, CultureInfo.InvariantCulture);
#else
        bool negative = text.Length > 0 && text[0] == '-';
        try
        {
            float result = float.Parse(text, ParseStyles, CultureInfo.InvariantCulture);
            return result == 0f && negative ? -0f : result;
        }
        catch (OverflowException)
        {
            return negative ? float.NegativeInfinity : float.PositiveInfinity;
        }
#endif
    }

    /// <summary>Returns the raw IEEE 754 bits of <paramref name="value"/>.</summary>
    public static int SingleToInt32Bits(float value)
    {
#if NETCOREAPP2_0_OR_GREATER
        return BitConverter.SingleToInt32Bits(value);
#else
        return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
#endif
    }

    /// <summary>Returns the float whose IEEE 754 bits are <paramref name="bits"/>.</summary>
    public static float Int32BitsToSingle(int bits)
    {
#if NETCOREAPP2_0_OR_GREATER
        return BitConverter.Int32BitsToSingle(bits);
#else
        return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
#endif
    }
}
