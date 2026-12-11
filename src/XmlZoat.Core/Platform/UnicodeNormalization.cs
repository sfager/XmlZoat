using System;
using System.Text;

namespace XmlZoat.Core.Platform;

/// <summary>
/// Unicode normalization that accepts noncharacters.
/// </summary>
/// <remarks>
/// <see cref="string.Normalize(NormalizationForm)"/> on .NET Framework throws <see cref="ArgumentException"/>
/// for noncharacters (U+FDD0 to U+FDEF and the last two code points of each plane) as well as for unpaired
/// surrogates; .NET 8 accepts them. Noncharacters have combining class 0 and neither decompose nor compose, so
/// normalizing the text between them separately gives the same result. This shim does that on every target and
/// still throws <see cref="ArgumentException"/> for an unpaired surrogate.
/// </remarks>
internal static class UnicodeNormalization
{
    /// <summary>Normalizes <paramref name="value"/> to <paramref name="form"/>.</summary>
    /// <exception cref="ArgumentException">The string contains an unpaired surrogate.</exception>
    public static string Normalize(string value, NormalizationForm form)
    {
        try
        {
            return value.Normalize(form);
        }
        catch (ArgumentException)
        {
            return NormalizeAroundNoncharacters(value, form);
        }
    }

    private static string NormalizeAroundNoncharacters(string value, NormalizationForm form)
    {
        var sb = new StringBuilder(value.Length);
        int start = 0;
        int i = 0;
        while (i < value.Length)
        {
            int length = 1;
            int codePoint = value[i];
            if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                codePoint = char.ConvertToUtf32(value[i], value[i + 1]);
                length = 2;
            }

            if (IsNoncharacter(codePoint))
            {
                sb.Append(value.Substring(start, i - start).Normalize(form));
                sb.Append(value, i, length);
                start = i + length;
            }

            i += length;
        }

        sb.Append(value.Substring(start).Normalize(form));
        return sb.ToString();
    }

    private static bool IsNoncharacter(int codePoint) =>
        (codePoint >= 0xFDD0 && codePoint <= 0xFDEF) || (codePoint & 0xFFFE) == 0xFFFE;
}
