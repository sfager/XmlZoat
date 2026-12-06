using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using static XmlZoat.UnitTests.TestHelpers;

namespace XmlZoat.UnitTests.Core;

/// <summary>Value comparison against XPath 2.0 §3.5.1 and §B.2.</summary>
[TestFixture]
public class ComparisonTests
{
    [TestCase("1", "integer", "eq", "1.0", "decimal", true)]
    [TestCase("1", "integer", "eq", "1e0", "double", true)]
    [TestCase("1", "integer", "lt", "1.5", "decimal", true)]
    [TestCase("0.1", "decimal", "eq", "0.1", "double", true)]
    [TestCase("0.1", "float", "eq", "0.1", "double", false)]
    [TestCase("0.1", "float", "gt", "0.1", "double", true)]
    [TestCase("0.1", "float", "eq", "0.1", "decimal", true)]
    [TestCase("NaN", "double", "eq", "NaN", "double", false)]
    [TestCase("NaN", "double", "ne", "NaN", "double", true)]
    [TestCase("NaN", "double", "lt", "1", "integer", false)]
    [TestCase("NaN", "float", "ge", "1", "integer", false)]
    [TestCase("-0", "double", "eq", "0", "double", true)]
    [TestCase("12345678901234567890", "integer", "gt", "1", "integer", true)]
    [TestCase("12345678901234567890", "integer", "gt", "12345678901234567889.5", "decimal", true)]
    [TestCase("12345678901234567890", "integer", "lt", "12345678901234567890.5", "decimal", true)]
    [TestCase("-12345678901234567890", "integer", "lt", "-12345678901234567889.5", "decimal", true)]
    [TestCase("12345678901234567890", "integer", "eq", "12345678901234567890", "unsignedLong", true)]
    [TestCase("5", "byte", "eq", "5", "unsignedLong", true)]
    [TestCase("a", "string", "lt", "b", "string", true)]
    [TestCase("abc", "string", "eq", "abc", "untypedAtomic", true)]
    [TestCase("http://a", "anyURI", "eq", "http://a", "string", true)]
    [TestCase("abc", "token", "eq", "abc", "NCName", true)]
    [TestCase("false", "boolean", "lt", "true", "boolean", true)]
    [TestCase("P1Y", "yearMonthDuration", "gt", "P11M", "yearMonthDuration", true)]
    [TestCase("PT24H", "dayTimeDuration", "eq", "P1D", "dayTimeDuration", true)]
    [TestCase("P1Y", "duration", "eq", "P12M", "duration", true)]
    [TestCase("P1Y", "duration", "eq", "P365D", "duration", false)]
    [TestCase("P0M", "yearMonthDuration", "eq", "PT0S", "dayTimeDuration", true)]
    [TestCase("P1Y", "yearMonthDuration", "eq", "P12M", "duration", true)]
    [TestCase("2002-04-02T12:00:00-01:00", "dateTime", "eq", "2002-04-02T17:00:00+04:00", "dateTime", true)]
    [TestCase("2002-04-02T12:00:00Z", "dateTime", "lt", "2002-04-02T12:00:01Z", "dateTime", true)]
    [TestCase("2004-12-25Z", "date", "eq", "2004-12-26+01:00", "date", false)]
    [TestCase("08:00:00+09:00", "time", "eq", "17:00:00-06:00", "time", false)]
    [TestCase("21:30:00+10:30", "time", "eq", "06:00:00-05:00", "time", true)]
    [TestCase("---12-14:00", "gDay", "eq", "---12+10:00", "gDay", false)]
    [TestCase("--12-25-14:00", "gMonthDay", "eq", "--12-26+10:00", "gMonthDay", true)]
    [TestCase("0FB7", "hexBinary", "eq", "0fb7", "hexBinary", true)]
    [TestCase("0FB7", "hexBinary", "ne", "0FB8", "hexBinary", true)]
    public void Compare_ComparableValues(string a, string aType, string op, string b, string bType, bool expected)
    {
        // Arrange
        AtomicValue left = Value(a, aType);
        AtomicValue right = Value(b, bType);

        // Act
        bool result = ValueComparer.Compare(left, Op(op), right, ComparisonContext.Default);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("1", "untypedAtomic", "eq", "1", "integer")]
    [TestCase("1", "string", "eq", "1", "integer")]
    [TestCase("P1Y", "duration", "lt", "P2Y", "duration")]
    [TestCase("P1Y", "yearMonthDuration", "lt", "P1D", "dayTimeDuration")]
    [TestCase("---12", "gDay", "lt", "---13", "gDay")]
    [TestCase("2002-10-10", "date", "eq", "2002-10-10T00:00:00", "dateTime")]
    [TestCase("0F", "hexBinary", "eq", "Dw==", "base64Binary")]
    [TestCase("0F", "hexBinary", "lt", "10", "hexBinary")]
    [TestCase("true", "boolean", "eq", "1", "integer")]
    public void Compare_IncomparableValues_RaisesXPTY0004(string a, string aType, string op, string b, string bType)
    {
        AtomicValue left = Value(a, aType);
        AtomicValue right = Value(b, bType);

        var ex = Assert.Throws<XmlZoatTypeException>(() => ValueComparer.Compare(left, Op(op), right, ComparisonContext.Default));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPTY0004"));
    }

    [Test]
    public void Compare_UsesImplicitTimezoneForValuesWithoutOne()
    {
        // F&O 1.0 §10.4.6 example, with an implicit timezone of -05:00.
        AtomicValue left = Value("2002-04-02T12:00:00", "dateTime");
        AtomicValue right = Value("2002-04-02T23:00:00+06:00", "dateTime");
        var context = new ComparisonContext(CodepointCollation.Instance, -5 * 60);

        bool equal = ValueComparer.Compare(left, ComparisonOperator.Eq, right, context);

        Assert.That(equal, Is.True);
    }

    [Test]
    public void Compare_QNames_IgnoresPrefix()
    {
        int name = NamePool.Shared.Allocate("urn:q", "local");
        var a = new QNameValue("a", name, BuiltInTypes.QName);
        var b = new QNameValue("b", name, BuiltInTypes.QName);

        Assert.That(ValueComparer.Compare(a, ComparisonOperator.Eq, b, ComparisonContext.Default), Is.True);
    }

    [TestCase("￿", "\U00010000", -1)]
    [TestCase("", "퟿", 1)]
    [TestCase("abc", "abd", -1)]
    [TestCase("ab", "abc", -1)]
    [TestCase("abc", "abc", 0)]
    public void CodepointCollation_OrdersByCodePoint(string x, string y, int expectedSign)
    {
        int result = CodepointCollation.Instance.Compare(x, y);

        Assert.That(System.Math.Sign(result), Is.EqualTo(expectedSign));
    }

    private static ComparisonOperator Op(string op) => op switch
    {
        "eq" => ComparisonOperator.Eq,
        "ne" => ComparisonOperator.Ne,
        "lt" => ComparisonOperator.Lt,
        "le" => ComparisonOperator.Le,
        "gt" => ComparisonOperator.Gt,
        _ => ComparisonOperator.Ge,
    };
}
