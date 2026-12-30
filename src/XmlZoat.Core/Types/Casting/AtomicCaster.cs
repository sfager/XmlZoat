using System;
using System.Globalization;
using System.Numerics;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;

namespace XmlZoat.Core.Types.Casting;

/// <summary>
/// Casting between atomic types: <c>cast as</c>, <c>castable as</c> and constructor functions
/// (F&amp;O 1.0 §17; XPath 2.0 §3.10.2).
/// </summary>
internal static class AtomicCaster
{
    // Rows and columns in the order of the F&O 1.0 §17.1 table:
    // uA str flt dbl dec int dur yMD dTD dT tim dat gYM gYr gMD gDay gMon bool b64 hxB aURI QN NOT
    private static readonly int[] TableOrder =
    {
        TypeCodes.UntypedAtomic, TypeCodes.String, TypeCodes.Float, TypeCodes.Double, TypeCodes.Decimal, TypeCodes.Integer,
        TypeCodes.Duration, TypeCodes.YearMonthDuration, TypeCodes.DayTimeDuration, TypeCodes.DateTime, TypeCodes.Time,
        TypeCodes.Date, TypeCodes.GYearMonth, TypeCodes.GYear, TypeCodes.GMonthDay, TypeCodes.GDay, TypeCodes.GMonth,
        TypeCodes.Boolean, TypeCodes.Base64Binary, TypeCodes.HexBinary, TypeCodes.AnyURI, TypeCodes.QName, TypeCodes.Notation,
    };

    // F&O 1.0 §17.1, transcribed row by row. Y and M both mean "permitted" here; whether an M
    // conversion succeeds is decided by the value.
    private static readonly string[] TableRows =
    {
        /* uA   */ "YYMMMMMMMMMMMMMMMMMMMNN",
        /* str  */ "YYMMMMMMMMMMMMMMMMMMMMM",
        /* flt  */ "YYYYMMNNNNNNNNNNNYNNNNN",
        /* dbl  */ "YYYYMMNNNNNNNNNNNYNNNNN",
        /* dec  */ "YYYYYYNNNNNNNNNNNYNNNNN",
        /* int  */ "YYYYYYNNNNNNNNNNNYNNNNN",
        /* dur  */ "YYNNNNYYYNNNNNNNNNNNNNN",
        /* yMD  */ "YYNNNNYYYNNNNNNNNNNNNNN",
        /* dTD  */ "YYNNNNYYYNNNNNNNNNNNNNN",
        /* dT   */ "YYNNNNNNNYYYYYYYYNNNNNN",
        /* tim  */ "YYNNNNNNNNYNNNNNNNNNNNN",
        /* dat  */ "YYNNNNNNNYNYYYYYYNNNNNN",
        /* gYM  */ "YYNNNNNNNNNNYNNNNNNNNNN",
        /* gYr  */ "YYNNNNNNNNNNNYNNNNNNNNN",
        /* gMD  */ "YYNNNNNNNNNNNNYNNNNNNNN",
        /* gDay */ "YYNNNNNNNNNNNNNYNNNNNNN",
        /* gMon */ "YYNNNNNNNNNNNNNNYNNNNNN",
        /* bool */ "YYYYYYNNNNNNNNNNNYNNNNN",
        /* b64  */ "YYNNNNNNNNNNNNNNNNYYNNN",
        /* hxB  */ "YYNNNNNNNNNNNNNNNNYYNNN",
        /* aURI */ "YYNNNNNNNNNNNNNNNNNNYNN",
        /* QN   */ "YYNNNNNNNNNNNNNNNNNNNYN",
        /* NOT  */ "YYNNNNNNNNNNNNNNNNNNNNM",
    };

    private static readonly int[] IndexByCode = BuildIndex();
    private static readonly bool[,] Permitted = BuildTable();

    /// <summary>
    /// Whether the F&amp;O 1.0 §17.1 table permits casting from <paramref name="source"/> to
    /// <paramref name="target"/> for some values. Both are compared by <see cref="AtomicType.CastPrimitive"/>.
    /// </summary>
    public static bool IsCastPermitted(AtomicType source, AtomicType target)
    {
        int s = IndexByCode[source.CastPrimitiveCode];
        int t = IndexByCode[target.CastPrimitiveCode];
        return s >= 0 && t >= 0 && Permitted[s, t];
    }

    /// <summary>Casts <paramref name="value"/> to <paramref name="target"/>, throwing the specified error on failure.</summary>
    public static AtomicValue Cast(AtomicValue value, AtomicType target, in CastContext context)
    {
        if (!TryCast(value, target, context, out AtomicValue? result, out CastFailure failure))
        {
            throw failure.ToException();
        }

        return result!;
    }

    /// <summary>Casts a string, with the semantics of casting an <c>xs:string</c> value (F&amp;O 1.0 §17.1.1).</summary>
    public static AtomicValue CastString(string value, AtomicType target, in CastContext context)
    {
        if (!TryCastString(value, target, fromUntyped: false, context, out AtomicValue? result, out CastFailure failure))
        {
            throw failure.ToException();
        }

        return result!;
    }

    /// <summary>
    /// Casts <paramref name="value"/> to <paramref name="target"/> without throwing
    /// (F&amp;O 1.0 §17.1-17.5). On failure, <paramref name="failure"/> holds the error to raise.
    /// </summary>
    public static bool TryCast(AtomicValue value, AtomicType target, in CastContext context, out AtomicValue? result, out CastFailure failure)
    {
        result = null;
        failure = default;
        if (target.IsAbstract)
        {
            failure = new CastFailure(ErrorCodes.XPST0080, "Cannot cast to the abstract type " + target.DisplayName + ".");
            return false;
        }

        AtomicType source = value.Type;
        if (ReferenceEquals(source, target))
        {
            result = value;
            return true;
        }

        int sourceCode = source.CastPrimitiveCode;
        if (sourceCode == TypeCodes.String || sourceCode == TypeCodes.UntypedAtomic)
        {
            return TryCastString(value.GetStringValue(), target, sourceCode == TypeCodes.UntypedAtomic, context, out result, out failure);
        }

        AtomicType targetPrimitive = target.CastPrimitive;
        if (!IsCastPermitted(source, target))
        {
            failure = new CastFailure(ErrorCodes.XPTY0004, "Casting from " + source.DisplayName + " to " + target.DisplayName + " is not permitted.");
            return false;
        }

        // Between two types of one primitive the value stays as it is and only the facets and the type change (F&O 1.0 §17.3 to §17.5).
        XdmQName? error = null;
        AtomicValue? converted = value;
        if (sourceCode != targetPrimitive.Code)
        {
            error = ConvertPrimitive(value, targetPrimitive, out converted);
        }

        if (error is not null)
        {
            failure = new CastFailure(error, "Cannot cast " + source.DisplayName + " value '" + value.GetStringValue() + "' to " + target.DisplayName + ".");
            return false;
        }

        return Restrict(converted!, target, out result, out failure);
    }

    /// <summary>
    /// Casts a string to <paramref name="target"/>: whitespace normalisation by the target's
    /// <c>whiteSpace</c> facet, then the lexical mapping (F&amp;O 1.0 §17.1.1).
    /// </summary>
    public static bool TryCastString(string text, AtomicType target, bool fromUntyped, in CastContext context, out AtomicValue? result, out CastFailure failure)
    {
        result = null;
        failure = default;
        if (target.IsAbstract)
        {
            failure = new CastFailure(ErrorCodes.XPST0080, "Cannot cast to the abstract type " + target.DisplayName + ".");
            return false;
        }

        AtomicType primitive = target.CastPrimitive;
        string s = Whitespace.Normalize(text, target.Whitespace);
        XdmQName? error = null;
        AtomicValue? parsed = null;
        switch (primitive.Code)
        {
            case TypeCodes.String:
            case TypeCodes.UntypedAtomic:
            case TypeCodes.AnyURI:
                // The extent of xs:anyURI validation is implementation-dependent (F&O 1.0 §17.1.1);
                // XmlZoat accepts every string, as XSD 1.1 does.
                parsed = new StringValue(s, primitive);
                break;
            case TypeCodes.Boolean:
                if (LexicalParser.TryParseBoolean(s, out bool b))
                {
                    parsed = BooleanValue.Of(b);
                }

                break;
            case TypeCodes.Decimal:
                error = LexicalParser.ParseDecimal(s, out decimal d);
                if (error is null)
                {
                    parsed = DecimalValue.Of(d);
                }

                break;
            case TypeCodes.Integer:
                if (LexicalParser.TryParseInteger(s, out long small, out BigInteger big, out bool isBig))
                {
                    parsed = isBig ? IntegerValue.Of(big, BuiltInTypes.Integer) : IntegerValue.Of(small);
                }

                break;
            case TypeCodes.Double:
                if (LexicalParser.TryParseDouble(s, context.XsdVersion, out double dbl))
                {
                    parsed = DoubleValue.Of(dbl);
                }

                break;
            case TypeCodes.Float:
                if (LexicalParser.TryParseFloat(s, context.XsdVersion, out float flt))
                {
                    parsed = FloatValue.Of(flt);
                }

                break;
            case TypeCodes.Duration:
            case TypeCodes.YearMonthDuration:
            case TypeCodes.DayTimeDuration:
                error = LexicalParser.ParseDuration(s, primitive.Code, out int months, out decimal seconds);
                if (error is null)
                {
                    parsed = new DurationValue(months, seconds, primitive);
                }

                break;
            case TypeCodes.DateTime:
            case TypeCodes.Date:
            case TypeCodes.Time:
            case TypeCodes.GYearMonth:
            case TypeCodes.GYear:
            case TypeCodes.GMonthDay:
            case TypeCodes.GDay:
            case TypeCodes.GMonth:
                error = LexicalParser.ParseDateTime(s, primitive.Code, context.XsdVersion, out XsDateTime dt);
                if (error is null)
                {
                    parsed = new DateTimeValue(dt, primitive);
                }

                break;
            case TypeCodes.HexBinary:
                if (LexicalParser.TryParseHexBinary(s, out byte[] hex))
                {
                    parsed = new BinaryValue(hex, primitive);
                }

                break;
            case TypeCodes.Base64Binary:
                if (LexicalParser.TryParseBase64Binary(s, out byte[] b64))
                {
                    parsed = new BinaryValue(b64, primitive);
                }

                break;
            case TypeCodes.QName:
            case TypeCodes.Notation:
                if (fromUntyped)
                {
                    // F&O 1.0 §17.1.1: only xs:string (literals) may be cast to xs:QName or xs:NOTATION subtypes.
                    failure = new CastFailure(ErrorCodes.XPTY0004, "Cannot cast xs:untypedAtomic to " + target.DisplayName + ".");
                    return false;
                }

                error = ParseQName(s, primitive, context.Namespaces, out parsed);
                break;
            default:
                failure = new CastFailure(ErrorCodes.XPTY0004, "Cannot cast to " + target.DisplayName + ".");
                return false;
        }

        if (parsed is null)
        {
            error ??= ErrorCodes.FORG0001;
            failure = new CastFailure(error, "'" + text + "' is not a valid value of " + target.DisplayName + ".");
            return false;
        }

        return Restrict(parsed, target, out result, out failure);
    }

    /// <summary>
    /// The last step of F&amp;O 1.0 §17.4-17.5: checks the facets of every type between
    /// <paramref name="target"/> and its cast primitive, then relabels the value.
    /// </summary>
    private static bool Restrict(AtomicValue value, AtomicType target, out AtomicValue? result, out CastFailure failure)
    {
        result = null;
        failure = default;
        for (AtomicType? t = target; t is not null && !ReferenceEquals(t, target.CastPrimitive); t = t.BaseType as AtomicType)
        {
            if (!SatisfiesBuiltInConstraint(value, t) || (t.Restriction is { } restriction && !restriction.Accepts(value)))
            {
                failure = new CastFailure(ErrorCodes.FORG0001, "'" + value.GetStringValue() + "' is not a valid value of " + target.DisplayName + ".");
                return false;
            }
        }

        result = ReferenceEquals(value.Type, target) ? value : value.WithType(target);
        return true;
    }

    private static bool SatisfiesBuiltInConstraint(AtomicValue value, AtomicType type)
    {
        switch (type.Constraint)
        {
            case BuiltInConstraint.None:
                return true;
            case BuiltInConstraint.Language:
                return IsLanguage(((StringValue)value).Value);
            case BuiltInConstraint.Nmtoken:
                return XmlChars.IsNmtoken(((StringValue)value).Value);
            case BuiltInConstraint.Name:
                return XmlChars.IsName(((StringValue)value).Value);
            case BuiltInConstraint.NCName:
                return XmlChars.IsNCName(((StringValue)value).Value);
            case BuiltInConstraint.IntegerRange:
                var integer = (IntegerValue)value;
                if (integer.TryGetInt64(out long l))
                {
                    return (type.MinInclusive is not { } min || l >= min) && (type.MaxInclusive is not { } max || l <= max);
                }

                BigInteger big = integer.ToBigInteger();
                return (type.MinInclusive is not { } bmin || big >= bmin) && (type.MaxInclusive is not { } bmax || big <= bmax);
            case BuiltInConstraint.TimezoneRequired:
                return ((DateTimeValue)value).Value.HasTimezone;
            default:
                return false;
        }
    }

    /// <summary>XSD 1.1 Part 2 §3.4.3: pattern <c>[a-zA-Z]{1,8}(-[a-zA-Z0-9]{1,8})*</c>.</summary>
    private static bool IsLanguage(string s)
    {
        int i = 0;
        bool first = true;
        while (true)
        {
            int start = i;
            while (i < s.Length && i - start < 9 && (IsAsciiLetter(s[i]) || (!first && s[i] >= '0' && s[i] <= '9')))
            {
                i++;
            }

            int len = i - start;
            if (len < 1 || len > 8)
            {
                return false;
            }

            if (i == s.Length)
            {
                return true;
            }

            if (s[i] != '-')
            {
                return false;
            }

            i++;
            first = false;
        }

        static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    }

    /// <summary>F&amp;O 1.0 §5.3: a lexical QName, with its prefix resolved against the in-scope namespaces.</summary>
    private static XdmQName? ParseQName(string s, AtomicType type, INamespaceResolver? namespaces, out AtomicValue? value)
    {
        value = null;
        if (!XmlChars.IsQName(s, out int colon))
        {
            return ErrorCodes.FORG0001;
        }

        string prefix = colon < 0 ? string.Empty : s.Substring(0, colon);
        string local = colon < 0 ? s : s.Substring(colon + 1);
        string? uri = namespaces?.LookupNamespace(prefix) ?? (prefix.Length == 0 ? string.Empty : null);
        if (uri is null)
        {
            return ErrorCodes.FONS0004;
        }

        value = new QNameValue(prefix, NamePool.Shared.Allocate(uri, local), type);
        return null;
    }

    /// <summary>
    /// Converts between the cast primitives of a permitted table entry (F&amp;O 1.0 §17.1.2-17.1.8).
    /// The source is never <c>xs:string</c> or <c>xs:untypedAtomic</c>; those go through the lexical mapping.
    /// </summary>
    private static XdmQName? ConvertPrimitive(AtomicValue value, AtomicType target, out AtomicValue? result)
    {
        result = null;
        int source = value.Type.CastPrimitiveCode;
        switch (target.Code)
        {
            case TypeCodes.String:
            case TypeCodes.UntypedAtomic:
                result = new StringValue(value.GetStringValue(), target);
                return null;

            case TypeCodes.Float:
                if (value is BooleanValue fb)
                {
                    result = FloatValue.Of(fb.Value ? 1f : 0f);
                }
                else
                {
                    var n = (NumericValue)value;
                    result = n is FloatValue f && ReferenceEquals(f.Type, BuiltInTypes.Float) ? f : FloatValue.Of(n.ToFloat());
                }

                return null;

            case TypeCodes.Double:
                if (value is BooleanValue db)
                {
                    result = db.Value ? DoubleValue.One : DoubleValue.Zero;
                }
                else
                {
                    result = DoubleValue.Of(((NumericValue)value).ToDouble());
                }

                return null;

            case TypeCodes.Decimal:
                return ToDecimal(value, out result);

            case TypeCodes.Integer:
                return ToInteger(value, out result);

            case TypeCodes.Duration:
            case TypeCodes.YearMonthDuration:
            case TypeCodes.DayTimeDuration:
            {
                // F&O 1.0 §17.1.4.
                var dur = (DurationValue)value;
                int months = target.Code == TypeCodes.DayTimeDuration ? 0 : dur.Months;
                decimal seconds = target.Code == TypeCodes.YearMonthDuration ? 0m : dur.Seconds;
                result = new DurationValue(months, seconds, target);
                return null;
            }

            case TypeCodes.DateTime:
            case TypeCodes.Date:
            case TypeCodes.Time:
            case TypeCodes.GYearMonth:
            case TypeCodes.GYear:
            case TypeCodes.GMonthDay:
            case TypeCodes.GDay:
            case TypeCodes.GMonth:
                result = new DateTimeValue(ConvertDateTime(((DateTimeValue)value).Value, target.Code), target);
                return null;

            case TypeCodes.Boolean:
                // F&O 1.0 §17.1.6.
                var num = (NumericValue)value;
                result = BooleanValue.Of(!num.IsZero && !num.IsNaN);
                return null;

            case TypeCodes.HexBinary:
            case TypeCodes.Base64Binary:
                result = new BinaryValue(((BinaryValue)value).Value, target);
                return null;

            case TypeCodes.AnyURI:
            case TypeCodes.QName:
            case TypeCodes.Notation:
                // Only the identity conversions reach here (the table permits nothing else).
                result = source == target.Code ? value : null;
                return result is null ? ErrorCodes.XPTY0004 : null;

            default:
                return ErrorCodes.XPTY0004;
        }
    }

    /// <summary>F&amp;O 1.0 §17.1.3.3.</summary>
    private static XdmQName? ToDecimal(AtomicValue value, out AtomicValue? result)
    {
        result = null;
        switch (value)
        {
            case BooleanValue b:
                result = b.Value ? new DecimalValue(1m, BuiltInTypes.Decimal) : DecimalValue.Zero;
                return null;
            case Int64Value l:
                result = DecimalValue.Of(l.Value);
                return null;
            case BigIntegerValue big:
                if (big.Value > new BigInteger(decimal.MaxValue) || big.Value < new BigInteger(decimal.MinValue))
                {
                    return ErrorCodes.FOCA0001;
                }

                result = DecimalValue.Of((decimal)big.Value);
                return null;
            case DecimalValue d:
                result = ReferenceEquals(d.Type, BuiltInTypes.Decimal) ? d : DecimalValue.Of(d.Value);
                return null;
            case NumericValue n:
            {
                // xs:float and xs:double. XmlZoat takes the shortest decimal string that round-trips
                // (recorded in docs/conformance.md as an implementation-defined choice).
                double dv = n.ToDouble();
                if (double.IsNaN(dv) || double.IsInfinity(dv))
                {
                    return ErrorCodes.FOCA0002;
                }

                string digits = n.GetStringValue();
                try
                {
                    result = DecimalValue.Of(decimal.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture));
                    return null;
                }
                catch (OverflowException)
                {
                    return ErrorCodes.FOCA0001;
                }
            }

            default:
                return ErrorCodes.XPTY0004;
        }
    }

    /// <summary>F&amp;O 1.0 §17.1.3.4: the fractional part is discarded.</summary>
    private static XdmQName? ToInteger(AtomicValue value, out AtomicValue? result)
    {
        result = null;
        switch (value)
        {
            case BooleanValue b:
                result = b.Value ? IntegerValue.One : IntegerValue.Zero;
                return null;
            case IntegerValue i:
                result = ReferenceEquals(i.Type, BuiltInTypes.Integer) ? i : IntegerValue.Of(i.ToBigInteger(), BuiltInTypes.Integer);
                return null;
            case DecimalValue d:
                result = IntegerValue.Of(new BigInteger(decimal.Truncate(d.Value)), BuiltInTypes.Integer);
                return null;
            case NumericValue n:
            {
                double dv = n.ToDouble();
                if (double.IsNaN(dv) || double.IsInfinity(dv))
                {
                    return ErrorCodes.FOCA0002;
                }

                double t = Math.Truncate(dv);
                result = t >= -9.2233720368547758E18 && t < 9.2233720368547758E18
                    ? IntegerValue.Of((long)t)
                    : IntegerValue.Of(new BigInteger(t), BuiltInTypes.Integer);
                return null;
            }

            default:
                return ErrorCodes.XPTY0004;
        }
    }

    /// <summary>
    /// F&amp;O 1.0 §17.1.5: keeps the components the target type has, the timezone, and the
    /// §10.4 reference values for the rest.
    /// </summary>
    private static XsDateTime ConvertDateTime(XsDateTime v, int target)
    {
        short tz = v.TimezoneMinutes;
        bool era = v.Xsd10Years;
        return target switch
        {
            TypeCodes.DateTime => new XsDateTime(v.Year, v.Month, v.Day, v.Hour, v.Minute, v.Second, tz, era),
            TypeCodes.Date => new XsDateTime(v.Year, v.Month, v.Day, 0, 0, 0m, tz, era),
            TypeCodes.Time => new XsDateTime(1972, 12, 31, v.Hour, v.Minute, v.Second, tz, era),
            TypeCodes.GYearMonth => new XsDateTime(v.Year, v.Month, 1, 0, 0, 0m, tz, era),
            TypeCodes.GYear => new XsDateTime(v.Year, 1, 1, 0, 0, 0m, tz, era),
            TypeCodes.GMonthDay => new XsDateTime(1972, v.Month, v.Day, 0, 0, 0m, tz, era),
            TypeCodes.GDay => new XsDateTime(1972, 12, v.Day, 0, 0, 0m, tz, era),
            _ => new XsDateTime(1972, v.Month, 1, 0, 0, 0m, tz, era),
        };
    }

    private static int[] BuildIndex()
    {
        var index = new int[TypeCodes.BuiltInCount];
        for (int i = 0; i < index.Length; i++)
        {
            index[i] = -1;
        }

        for (int i = 0; i < TableOrder.Length; i++)
        {
            index[TableOrder[i]] = i;
        }

        return index;
    }

    private static bool[,] BuildTable()
    {
        var table = new bool[TableOrder.Length, TableOrder.Length];
        for (int s = 0; s < TableOrder.Length; s++)
        {
            for (int t = 0; t < TableOrder.Length; t++)
            {
                table[s, t] = TableRows[s][t] != 'N';
            }
        }

        return table;
    }
}
