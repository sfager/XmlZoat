using System;
using System.Globalization;
using System.Numerics;
using XmlZoat.Core.Platform;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Items;

/// <summary>The numeric representations, in type-promotion order (XPath 2.0 §B.1).</summary>
internal enum NumericKind : byte
{
    /// <summary><c>xs:integer</c> and subtypes.</summary>
    Integer,

    /// <summary><c>xs:decimal</c>.</summary>
    Decimal,

    /// <summary><c>xs:float</c>.</summary>
    Float,

    /// <summary><c>xs:double</c>.</summary>
    Double,
}

/// <summary>A value of <c>xs:integer</c>, <c>xs:decimal</c>, <c>xs:float</c> or <c>xs:double</c>, or a subtype.</summary>
internal abstract class NumericValue : AtomicValue
{
    protected NumericValue(AtomicType type)
        : base(type)
    {
    }

    /// <summary>Which representation this is.</summary>
    public abstract NumericKind NumericKind { get; }

    /// <summary>Whether the value is NaN.</summary>
    public virtual bool IsNaN => false;

    /// <summary>Whether the value is zero (positive or negative).</summary>
    public abstract bool IsZero { get; }

    /// <summary>
    /// The value as a double, as if cast to <c>xs:double</c> (F&amp;O 1.0 §17.1.3.2): exact for float,
    /// correctly rounded for integer and decimal.
    /// </summary>
    public abstract double ToDouble();

    /// <summary>The value as a float, as if cast to <c>xs:float</c> (F&amp;O 1.0 §17.1.3.1).</summary>
    public abstract float ToFloat();
}

/// <summary>An <c>xs:integer</c> or subtype. <see cref="Int64Value"/> is the fast path; <see cref="BigIntegerValue"/> holds values outside the range of <see cref="long"/>.</summary>
internal abstract class IntegerValue : NumericValue
{
    private const int CacheMin = -128;
    private const int CacheMax = 1024;
    private static readonly Int64Value[] Cache = CreateCache();

    protected IntegerValue(AtomicType type)
        : base(type)
    {
    }

    /// <summary>The <c>xs:integer</c> zero.</summary>
    public static Int64Value Zero => Cache[-CacheMin];

    /// <summary>The <c>xs:integer</c> one.</summary>
    public static Int64Value One => Cache[1 - CacheMin];

    /// <inheritdoc />
    public override NumericKind NumericKind => NumericKind.Integer;

    /// <summary>The value as a <see cref="BigInteger"/>.</summary>
    public abstract BigInteger ToBigInteger();

    /// <summary>Returns the value as a <see cref="long"/> if it fits.</summary>
    public abstract bool TryGetInt64(out long value);

    /// <summary>The sign: -1, 0 or 1.</summary>
    public abstract int Sign { get; }

    /// <summary>Creates an <c>xs:integer</c>, using a cached instance for small values.</summary>
    public static Int64Value Of(long value) =>
        value >= CacheMin && value <= CacheMax ? Cache[value - CacheMin] : new Int64Value(value, BuiltInTypes.Integer);

    /// <summary>Creates a value of <paramref name="type"/> (an integer type) from a <see cref="BigInteger"/>.</summary>
    public static IntegerValue Of(BigInteger value, AtomicType type)
    {
        if (value >= long.MinValue && value <= long.MaxValue)
        {
            long l = (long)value;
            return ReferenceEquals(type, BuiltInTypes.Integer) ? Of(l) : new Int64Value(l, type);
        }

        return new BigIntegerValue(value, type);
    }

    /// <summary>Creates a value of <paramref name="type"/> (an integer type).</summary>
    public static IntegerValue Of(long value, AtomicType type) =>
        ReferenceEquals(type, BuiltInTypes.Integer) ? Of(value) : new Int64Value(value, type);

    private static Int64Value[] CreateCache()
    {
        var cache = new Int64Value[CacheMax - CacheMin + 1];
        for (int i = 0; i < cache.Length; i++)
        {
            cache[i] = new Int64Value(i + CacheMin, BuiltInTypes.Integer);
        }

        return cache;
    }
}

/// <summary>An integer that fits in a <see cref="long"/>.</summary>
internal sealed class Int64Value : IntegerValue
{
    public Int64Value(long value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public long Value { get; }

    /// <inheritdoc />
    public override bool IsZero => Value == 0;

    /// <inheritdoc />
    public override int Sign => Math.Sign(Value);

    /// <inheritdoc />
    public override BigInteger ToBigInteger() => Value;

    /// <inheritdoc />
    public override bool TryGetInt64(out long value)
    {
        value = Value;
        return true;
    }

    /// <inheritdoc />
    public override double ToDouble() => Value;

    /// <inheritdoc />
    public override float ToFloat() =>
        Value >= -(1L << 24) && Value <= 1L << 24 ? Value : FloatingPoint.ParseSingle(GetStringValue());

    /// <summary>F&amp;O 1.0 §17.1.2: the canonical lexical representation, with no decimal point.</summary>
    public override string GetStringValue() => Value.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : Of(Value, type);
}

/// <summary>An integer outside the range of <see cref="long"/>.</summary>
internal sealed class BigIntegerValue : IntegerValue
{
    public BigIntegerValue(BigInteger value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public BigInteger Value { get; }

    /// <inheritdoc />
    public override bool IsZero => false;

    /// <inheritdoc />
    public override int Sign => Value.Sign;

    /// <inheritdoc />
    public override BigInteger ToBigInteger() => Value;

    /// <inheritdoc />
    public override bool TryGetInt64(out long value)
    {
        value = 0;
        return false;
    }

    /// <inheritdoc />
    public override double ToDouble() => FloatingPoint.ParseDouble(GetStringValue());

    /// <inheritdoc />
    public override float ToFloat() => FloatingPoint.ParseSingle(GetStringValue());

    /// <inheritdoc />
    public override string GetStringValue() => Value.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new BigIntegerValue(Value, type);
}

/// <summary>An <c>xs:decimal</c>, held as a <see cref="decimal"/> (28-29 significant digits; F&amp;O 1.0 §17.1.1 lets the implementation round beyond that).</summary>
internal sealed class DecimalValue : NumericValue
{
    /// <summary>The <c>xs:decimal</c> zero.</summary>
    public static readonly DecimalValue Zero = new(0m, BuiltInTypes.Decimal);

    public DecimalValue(decimal value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public decimal Value { get; }

    /// <summary>Creates an <c>xs:decimal</c>.</summary>
    public static DecimalValue Of(decimal value) => value == 0m ? Zero : new DecimalValue(value, BuiltInTypes.Decimal);

    /// <inheritdoc />
    public override NumericKind NumericKind => NumericKind.Decimal;

    /// <inheritdoc />
    public override bool IsZero => Value == 0m;

    /// <inheritdoc />
    public override double ToDouble() => NumericFormat.DecimalToDouble(Value);

    /// <inheritdoc />
    public override float ToFloat() => FloatingPoint.ParseSingle(NumericFormat.FormatDecimal(Value));

    /// <summary>F&amp;O 1.0 §17.1.2: integral values have no decimal point; otherwise the canonical form with no trailing zeros.</summary>
    public override string GetStringValue() => NumericFormat.FormatDecimal(Value);

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new DecimalValue(Value, type);
}

/// <summary>An <c>xs:double</c>.</summary>
internal sealed class DoubleValue : NumericValue
{
    public static readonly DoubleValue Zero = new(0d, BuiltInTypes.Double);
    public static readonly DoubleValue One = new(1d, BuiltInTypes.Double);
    public static readonly DoubleValue NaN = new(double.NaN, BuiltInTypes.Double);

    public DoubleValue(double value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public double Value { get; }

    /// <summary>Creates an <c>xs:double</c>.</summary>
    public static DoubleValue Of(double value) => new(value, BuiltInTypes.Double);

    /// <inheritdoc />
    public override NumericKind NumericKind => NumericKind.Double;

    /// <inheritdoc />
    public override bool IsNaN => double.IsNaN(Value);

    /// <inheritdoc />
    public override bool IsZero => Value == 0d;

    /// <inheritdoc />
    public override double ToDouble() => Value;

    /// <inheritdoc />
    public override float ToFloat() => NumericFormat.DoubleToFloat(Value);

    /// <inheritdoc />
    public override string GetStringValue() => NumericFormat.FormatDouble(Value);

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new DoubleValue(Value, type);
}

/// <summary>An <c>xs:float</c>.</summary>
internal sealed class FloatValue : NumericValue
{
    public FloatValue(float value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public float Value { get; }

    /// <summary>Creates an <c>xs:float</c>.</summary>
    public static FloatValue Of(float value) => new(value, BuiltInTypes.Float);

    /// <inheritdoc />
    public override NumericKind NumericKind => NumericKind.Float;

    /// <inheritdoc />
    public override bool IsNaN => float.IsNaN(Value);

    /// <inheritdoc />
    public override bool IsZero => Value == 0f;

    /// <inheritdoc />
    public override double ToDouble() => Value;

    /// <inheritdoc />
    public override float ToFloat() => Value;

    /// <inheritdoc />
    public override string GetStringValue() => NumericFormat.FormatFloat(Value);

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new FloatValue(Value, type);
}
