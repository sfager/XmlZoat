using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Platform;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Functions;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Xslt.Runtime;

/// <summary>The characters and strings that <c>format-number</c> uses for one <c>xsl:decimal-format</c> (XSLT 2.0 §16.4.1).</summary>
internal sealed class DecimalFormat
{
    /// <summary>The properties of the default decimal format, which a declaration changes.</summary>
    public DecimalFormat()
    {
    }

    public char DecimalSeparator { get; set; } = '.';

    public char GroupingSeparator { get; set; } = ',';

    public string Infinity { get; set; } = "Infinity";

    public char MinusSign { get; set; } = '-';

    public string NaN { get; set; } = "NaN";

    public char Percent { get; set; } = '%';

    public char PerMille { get; set; } = '‰';

    public char ZeroDigit { get; set; } = '0';

    public char Digit { get; set; } = '#';

    public char PatternSeparator { get; set; } = ';';

    /// <summary>Whether <paramref name="c"/> is one of the ten digits that start at <see cref="ZeroDigit"/>.</summary>
    public bool IsZeroDigitFamily(char c) => c >= ZeroDigit && c <= ZeroDigit + 9;
}

/// <summary>The decimal formats of a stylesheet, by name; the default format has the empty name (XSLT 2.0 §16.4.1).</summary>
internal sealed class DecimalFormatTable
{
    private readonly Dictionary<string, DecimalFormat> _formats = new(StringComparer.Ordinal) { [string.Empty] = new DecimalFormat() };

    public void Set(string name, DecimalFormat format) => _formats[name] = format;

    public bool TryGet(string name, out DecimalFormat? format) => _formats.TryGetValue(name, out format);
}

/// <summary>A number in exact decimal form: <c>Unscaled × 10^-Scale</c>, with <c>Scale ≥ 0</c>.</summary>
internal readonly struct ExactDecimal
{
    public ExactDecimal(BigInteger unscaled, int scale)
    {
        Unscaled = unscaled;
        Scale = scale;
    }

    public BigInteger Unscaled { get; }

    public int Scale { get; }

    /// <summary>The decimal value that the shortest string which reads back as <paramref name="value"/> denotes (so 1E25 is 10 followed by 24 zeros, not the nearest binary fraction); <paramref name="value"/> is finite.</summary>
    public static ExactDecimal FromDouble(double value)
    {
        string text = FloatingPoint.ToShortestRoundTrip(value);
        bool negative = text.StartsWith("-", StringComparison.Ordinal);
        if (negative)
        {
            text = text.Substring(1);
        }

        int exponent = 0;
        int e = text.IndexOfAny(new[] { (char)69, (char)101 });
        if (e >= 0)
        {
            exponent = int.Parse(text.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text.Substring(0, e);
        }

        int point = text.IndexOf((char)46);
        int scale = 0;
        if (point >= 0)
        {
            scale = text.Length - point - 1;
            text = text.Remove(point, 1);
        }

        BigInteger unscaled = BigInteger.Parse(text, CultureInfo.InvariantCulture);
        scale -= exponent;
        if (scale < 0)
        {
            unscaled *= BigInteger.Pow(10, -scale);
            scale = 0;
        }

        return new ExactDecimal(negative ? -unscaled : unscaled, scale);
    }

    public static ExactDecimal FromDecimal(decimal value)
    {
        int[] bits = decimal.GetBits(value);
        var unscaled = new BigInteger((uint)bits[0]) + (new BigInteger((uint)bits[1]) << 32) + (new BigInteger((uint)bits[2]) << 64);
        return new ExactDecimal((bits[3] & int.MinValue) != 0 ? -unscaled : unscaled, (bits[3] >> 16) & 0xFF);
    }

    /// <summary>The value multiplied by <paramref name="factor"/>.</summary>
    public ExactDecimal Times(int factor) => new(Unscaled * factor, Scale);

    /// <summary>The value rounded to <paramref name="digits"/> fraction digits, to the even digit if it is half way between two (the rounding of <c>fn:round-half-to-even</c>).</summary>
    public ExactDecimal RoundHalfEven(int digits)
    {
        if (Scale <= digits)
        {
            return this;
        }

        BigInteger divisor = BigInteger.Pow(10, Scale - digits);
        BigInteger quotient = BigInteger.DivRem(BigInteger.Abs(Unscaled), divisor, out BigInteger remainder);
        BigInteger twice = remainder * 2;
        int compare = twice.CompareTo(divisor);
        if (compare > 0 || (compare == 0 && !quotient.IsEven))
        {
            quotient += 1;
        }

        return new ExactDecimal(Unscaled.Sign < 0 ? -quotient : quotient, digits);
    }
}

/// <summary>One sub-picture of a <c>format-number</c> picture string, taken apart (XSLT 2.0 §16.4.2).</summary>
internal sealed class SubPicture
{
    private SubPicture(string prefix, string suffix, int minInteger, int minFraction, int maxFraction, int[] groupPositions, int multiplier)
    {
        Prefix = prefix;
        Suffix = suffix;
        MinInteger = minInteger;
        MinFraction = minFraction;
        MaxFraction = maxFraction;
        GroupPositions = groupPositions;
        IsRegular = true;
        for (int i = 0; i < groupPositions.Length; i++)
        {
            if (groupPositions[i] != (i + 1) * groupPositions[0])
            {
                IsRegular = false;
            }
        }
        Multiplier = multiplier;
    }

    public string Prefix { get; }

    public string Suffix { get; }

    public int MinInteger { get; }

    public int MinFraction { get; }

    public int MaxFraction { get; }

    /// <summary>The number of digits to the right of each grouping separator of the picture, smallest first.</summary>
    public int[] GroupPositions { get; }

    /// <summary>True if the separators are at multiples of the first position, in which case they repeat for as many digits as there are (XSLT 2.0 §16.4.2).</summary>
    public bool IsRegular { get; }

    /// <summary>100 for a percent sign, 1000 for a per-mille sign, else 1.</summary>
    public int Multiplier { get; }

    /// <summary>Takes a sub-picture apart, or raises XTDE1310 if it is not valid (XSLT 2.0 §16.4.2).</summary>
    public static SubPicture Parse(string picture, DecimalFormat format)
    {
        int percents = 0;
        int perMilles = 0;
        int first = -1;
        int last = -1;
        for (int i = 0; i < picture.Length; i++)
        {
            char c = picture[i];
            if (c == format.Percent)
            {
                percents++;
            }
            else if (c == format.PerMille)
            {
                perMilles++;
            }
            else if (IsActive(c, format))
            {
                if (first < 0)
                {
                    first = i;
                }

                last = i;
            }
        }

        if (percents + perMilles > 1)
        {
            throw Invalid(picture, "it has more than one percent or per-mille character");
        }

        if (first < 0)
        {
            throw Invalid(picture, "it has no digit or zero-digit character");
        }

        string active = picture.Substring(first, last - first + 1);
        int decimalAt = -1;
        int minInteger = 0;
        int minFraction = 0;
        int maxFraction = 0;
        var digitsBefore = new List<int>();
        int integerDigits = 0;
        int digitCount = 0;
        bool previousGrouping = false;
        bool zeroSeen = false;
        bool digitSeenInFraction = false;
        for (int i = 0; i < active.Length; i++)
        {
            char c = active[i];
            if (c == format.Percent || c == format.PerMille)
            {
                throw Invalid(picture, "a percent or per-mille character is among the digits");
            }

            if (c == format.DecimalSeparator)
            {
                if (decimalAt >= 0)
                {
                    throw Invalid(picture, "it has more than one decimal separator");
                }

                if (previousGrouping)
                {
                    throw Invalid(picture, "a grouping separator is next to the decimal separator");
                }

                decimalAt = i;
                zeroSeen = false;
                continue;
            }

            if (c == format.GroupingSeparator)
            {
                if (decimalAt >= 0)
                {
                    throw Invalid(picture, "it has a grouping separator in the fractional part");
                }

                if (previousGrouping || i == 0)
                {
                    throw Invalid(picture, "it has adjacent grouping separators or starts with one");
                }

                digitsBefore.Add(integerDigits);
                previousGrouping = true;
                continue;
            }

            previousGrouping = false;
            bool zero = format.IsZeroDigitFamily(c);
            if (decimalAt < 0)
            {
                if (zero)
                {
                    zeroSeen = true;
                    minInteger++;
                }
                else if (zeroSeen)
                {
                    throw Invalid(picture, "a digit character follows a zero-digit character in the integer part");
                }

                integerDigits++;
                digitCount++;
            }
            else
            {
                digitCount++;
                if (zero)
                {
                    if (digitSeenInFraction)
                    {
                        throw Invalid(picture, "a zero-digit character follows a digit character in the fractional part");
                    }

                    minFraction++;
                }
                else
                {
                    digitSeenInFraction = true;
                }

                maxFraction++;
            }
        }

        if (previousGrouping)
        {
            throw Invalid(picture, "the integer part ends with a grouping separator");
        }

        if (digitCount == 0)
        {
            throw Invalid(picture, "it has no digit or zero-digit character");
        }

        var positions = new int[digitsBefore.Count];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = integerDigits - digitsBefore[positions.Length - 1 - i];
        }

        for (int i = first; i <= last; i++)
        {
            char c = picture[i];
            if (!IsActive(c, format))
            {
                throw Invalid(picture, "a passive character is among the digits");
            }
        }

        int multiplier = percents == 1 ? 100 : perMilles == 1 ? 1000 : 1;
        return new SubPicture(picture.Substring(0, first), picture.Substring(last + 1), minInteger, minFraction, maxFraction, positions, multiplier);
    }

    private static bool IsActive(char c, DecimalFormat format) =>
        c == format.Digit || format.IsZeroDigitFamily(c) || c == format.DecimalSeparator || c == format.GroupingSeparator;

    private static XmlZoatException Invalid(string picture, string reason) =>
        XsltErrors.Error("XTDE1310", "The picture string '" + picture + "' is not valid: " + reason + ".");

    private bool IsGroupBoundary(int digitsToTheRight)
    {
        if (GroupPositions.Length == 0)
        {
            return false;
        }

        if (IsRegular)
        {
            return digitsToTheRight % GroupPositions[0] == 0;
        }

        return Array.IndexOf(GroupPositions, digitsToTheRight) >= 0;
    }

    /// <summary>The digits and separators of the absolute value, without prefix and suffix.</summary>
    public string FormatMagnitude(ExactDecimal value, DecimalFormat format)
    {
        ExactDecimal scaled = Multiplier == 1 ? value : value.Times(Multiplier);
        ExactDecimal rounded = scaled.RoundHalfEven(MaxFraction);
        string digits = BigInteger.Abs(rounded.Unscaled).ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= rounded.Scale)
        {
            digits = new string('0', rounded.Scale - digits.Length + 1) + digits;
        }

        string integer = digits.Substring(0, digits.Length - rounded.Scale).TrimStart('0');
        string fraction = digits.Substring(digits.Length - rounded.Scale).TrimEnd('0');
        if (fraction.Length < MinFraction)
        {
            fraction = fraction.PadRight(MinFraction, '0');
        }

        if (integer.Length < MinInteger)
        {
            integer = integer.PadLeft(MinInteger, '0');
        }

        if (integer.Length == 0 && fraction.Length == 0)
        {
            integer = "0";
        }

        var sb = new StringBuilder();
        for (int i = 0; i < integer.Length; i++)
        {
            if (i > 0 && IsGroupBoundary(integer.Length - i))
            {
                sb.Append(format.GroupingSeparator);
            }

            sb.Append((char)(format.ZeroDigit + (integer[i] - '0')));
        }

        if (fraction.Length > 0)
        {
            sb.Append(format.DecimalSeparator);
            foreach (char c in fraction)
            {
                sb.Append((char)(format.ZeroDigit + (c - '0')));
            }
        }

        return sb.ToString();
    }
}

/// <summary><c>format-number(value, picture, format-name?)</c> (XSLT 2.0 §16.4.2).</summary>
internal sealed class FormatNumberExpression : Expression
{
    private readonly Expression _value;
    private readonly Expression _picture;
    private readonly Expression? _formatName;
    private readonly DecimalFormatTable _formats;
    private readonly INamespaceResolver _namespaces;

    public FormatNumberExpression(Expression value, Expression picture, Expression? formatName, DecimalFormatTable formats, INamespaceResolver namespaces)
    {
        _value = value;
        _picture = picture;
        _formatName = formatName;
        _formats = formats;
        _namespaces = namespaces;
    }

    public override SequenceType StaticType => Sig.String;

    public override Expression[] Children => _formatName is null ? new[] { _value, _picture } : new[] { _value, _picture, _formatName };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        Item? valueItem = Sequences.ZeroOrOne(Sequences.Atomize(_value.Iterate(context)), "the first argument of format-number()");
        string picture = _picture.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string name = string.Empty;
        if (_formatName is not null)
        {
            name = QNames.Resolve(_formatName.EvaluateItem(context)?.GetStringValue() ?? string.Empty, _namespaces, string.Empty, "XTDE1280", "decimal format name");
        }

        if (!_formats.TryGet(name, out DecimalFormat? format))
        {
            throw XsltErrors.Error("XTDE1280", "There is no xsl:decimal-format named " + name + ".");
        }

        return SequenceIterator.Of(new Item[] { StringValue.Of(Format(valueItem, picture, format!)) });
    }

    private static string Format(Item? valueItem, string picture, DecimalFormat format)
    {
        int separator = picture.IndexOf(format.PatternSeparator);
        if (separator >= 0 && picture.IndexOf(format.PatternSeparator, separator + 1) >= 0)
        {
            throw XsltErrors.Error("XTDE1310", "The picture string '" + picture + "' has more than one pattern separator.");
        }

        SubPicture positive = SubPicture.Parse(separator < 0 ? picture : picture.Substring(0, separator), format);
        SubPicture? negative = separator < 0 ? null : SubPicture.Parse(picture.Substring(separator + 1), format);

        if (valueItem is null)
        {
            return format.NaN;
        }

        if (valueItem is not NumericValue number)
        {
            AtomicValue converted = Sequences.Atomize(valueItem);
            // An untyped value, such as the text of a node, is converted to xs:double as for any numeric parameter (XPath 2.0 §3.1.5).
            if (converted is NumericValue numeric)
            {
                number = numeric;
            }
            else if (converted.Type.IsSameOrDerivedFrom(XmlZoat.Core.Types.BuiltInTypes.UntypedAtomic)
                && XmlZoat.Core.Types.Casting.LexicalParser.TryParseDouble(converted.GetStringValue().Trim(), XsdVersion.Xsd11, out double parsed))
            {
                number = DoubleValue.Of(parsed);
            }
            else
            {
                throw XsltErrors.Error("XTTE0000", "The first argument of format-number() is not a number.");
            }
        }

        if (number.IsNaN)
        {
            return format.NaN;
        }

        bool isNegative;
        ExactDecimal exact = default;
        bool infinite = false;
        switch (number)
        {
            case DecimalValue d:
                isNegative = d.Value < 0m;
                exact = ExactDecimal.FromDecimal(d.Value);
                break;
            case IntegerValue i:
                isNegative = i.GetStringValue().StartsWith("-", StringComparison.Ordinal);
                exact = new ExactDecimal(BigInteger.Parse(i.GetStringValue(), CultureInfo.InvariantCulture), 0);
                break;
            default:
                double v = number.ToDouble();
                infinite = double.IsInfinity(v);
                isNegative = v < 0 || (v == 0 && BitConverter.DoubleToInt64Bits(v) < 0);
                if (!infinite)
                {
                    exact = ExactDecimal.FromDouble(v);
                }

                break;
        }

        SubPicture used = isNegative && negative is not null ? negative : positive;
        string sign = isNegative && negative is null ? format.MinusSign.ToString() : string.Empty;
        string body = infinite ? format.Infinity : used.FormatMagnitude(exact, format);
        return sign + used.Prefix + body + used.Suffix;
    }
}
