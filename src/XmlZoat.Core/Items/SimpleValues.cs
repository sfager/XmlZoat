using System;
using System.Text;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;

namespace XmlZoat.Core.Items;

/// <summary>
/// A value of <c>xs:string</c> or a type derived from it, <c>xs:untypedAtomic</c>, or <c>xs:anyURI</c>
/// (whose values promote to strings, XPath 2.0 §B.1).
/// </summary>
internal sealed class StringValue : AtomicValue
{
    /// <summary>The zero-length <c>xs:string</c>.</summary>
    public static readonly StringValue Empty = new(string.Empty, BuiltInTypes.String);

    /// <summary>The zero-length <c>xs:untypedAtomic</c>.</summary>
    public static readonly StringValue EmptyUntyped = new(string.Empty, BuiltInTypes.UntypedAtomic);

    public StringValue(string value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The string.</summary>
    public string Value { get; }

    /// <summary>Creates an <c>xs:string</c>.</summary>
    public static StringValue Of(string value) => value.Length == 0 ? Empty : new StringValue(value, BuiltInTypes.String);

    /// <summary>Creates an <c>xs:untypedAtomic</c>.</summary>
    public static StringValue Untyped(string value) => value.Length == 0 ? EmptyUntyped : new StringValue(value, BuiltInTypes.UntypedAtomic);

    /// <inheritdoc />
    public override string GetStringValue() => Value;

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) => ReferenceEquals(type, Type) ? this : new StringValue(Value, type);
}

/// <summary>An <c>xs:boolean</c>. There are exactly two instances of the built-in type.</summary>
internal sealed class BooleanValue : AtomicValue
{
    /// <summary><c>true</c>.</summary>
    public static readonly BooleanValue True = new(true, BuiltInTypes.Boolean);

    /// <summary><c>false</c>.</summary>
    public static readonly BooleanValue False = new(false, BuiltInTypes.Boolean);

    private BooleanValue(bool value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The value.</summary>
    public bool Value { get; }

    /// <summary>Returns the cached instance.</summary>
    public static BooleanValue Of(bool value) => value ? True : False;

    /// <inheritdoc />
    public override string GetStringValue() => Value ? "true" : "false";

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) =>
        ReferenceEquals(type, Type) ? this : new BooleanValue(Value, type);
}

/// <summary>An <c>xs:QName</c>, or a value of a type derived from <c>xs:NOTATION</c>.</summary>
internal sealed class QNameValue : AtomicValue
{
    public QNameValue(string prefix, int nameCode, AtomicType type)
        : base(type)
    {
        Prefix = prefix;
        NameCode = nameCode;
    }

    /// <summary>The prefix, kept for the string value; empty for none.</summary>
    public string Prefix { get; }

    /// <summary>The <see cref="NamePool.Shared"/> code of the expanded name; equality compares this.</summary>
    public int NameCode { get; }

    /// <summary>The namespace URI.</summary>
    public string NamespaceUri => NamePool.Shared.GetNamespaceUri(NameCode);

    /// <summary>The local name.</summary>
    public string LocalName => NamePool.Shared.GetLocalName(NameCode);

    /// <summary>F&amp;O 1.0 §17.1.2: <c>prefix:local</c>, or <c>local</c> with no prefix.</summary>
    public override string GetStringValue() => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName;

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) =>
        ReferenceEquals(type, Type) ? this : new QNameValue(Prefix, NameCode, type);

    /// <summary>Converts to the public QName type.</summary>
    public XdmQName ToXdmQName() => new(Prefix, NamespaceUri, LocalName);
}

/// <summary>An <c>xs:hexBinary</c> or <c>xs:base64Binary</c>; the two types share a value space (F&amp;O 1.0 §17.1.7).</summary>
internal sealed class BinaryValue : AtomicValue
{
    private const string HexDigits = "0123456789ABCDEF";

    public BinaryValue(ReadOnlyMemory<byte> value, AtomicType type)
        : base(type)
    {
        Value = value;
    }

    /// <summary>The octets.</summary>
    public ReadOnlyMemory<byte> Value { get; }

    /// <summary>Canonical form: upper-case hex digits, or base64 with no whitespace (XSD 1.1 Part 2 §3.3.15-16).</summary>
    public override string GetStringValue()
    {
        ReadOnlySpan<byte> bytes = Value.Span;
        if (Type.PrimitiveType.Code == TypeCodes.Base64Binary)
        {
            return Convert.ToBase64String(bytes.ToArray());
        }

        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes)
        {
            sb.Append(HexDigits[b >> 4]).Append(HexDigits[b & 0xF]);
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public override AtomicValue WithType(AtomicType type) =>
        ReferenceEquals(type, Type) ? this : new BinaryValue(Value, type);

    /// <summary>Whether the two values hold the same octets.</summary>
    public bool OctetsEqual(BinaryValue other) => Value.Span.SequenceEqual(other.Value.Span);
}
