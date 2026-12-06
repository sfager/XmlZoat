using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using static XmlZoat.UnitTests.TestHelpers;

namespace XmlZoat.UnitTests.Core;

/// <summary>Casting tests against F&amp;O 1.0 §17.</summary>
[TestFixture]
public class CastingTests
{
    // F&O 1.0 §17.1.1 (lexical mapping) and §17.1.2 (canonical string).
    [TestCase("1.0", "decimal", "1")]
    [TestCase("-0.50", "decimal", "-0.5")]
    [TestCase("+12.30", "decimal", "12.3")]
    [TestCase("0.0", "decimal", "0")]
    [TestCase(".5", "decimal", "0.5")]
    [TestCase("1.", "decimal", "1")]
    [TestCase(" 42 ", "integer", "42")]
    [TestCase("-0", "integer", "0")]
    [TestCase("+0007", "integer", "7")]
    [TestCase("123456789012345678901234567890", "integer", "123456789012345678901234567890")]
    [TestCase("-9223372036854775808", "integer", "-9223372036854775808")]
    [TestCase("1e6", "double", "1.0E6")]
    [TestCase("1000000", "double", "1.0E6")]
    [TestCase("999999", "double", "999999")]
    [TestCase("0.000001", "double", "0.000001")]
    [TestCase("0.0000001", "double", "1.0E-7")]
    [TestCase("1.5E2", "double", "150")]
    [TestCase("-0", "double", "-0")]
    [TestCase("0", "double", "0")]
    [TestCase("INF", "double", "INF")]
    [TestCase("-INF", "double", "-INF")]
    [TestCase("NaN", "double", "NaN")]
    [TestCase("+INF", "double", "INF")]
    [TestCase("0.1", "double", "0.1")]
    [TestCase("12345678.9", "double", "1.23456789E7")]
    [TestCase("1.7976931348623157E308", "double", "1.7976931348623157E308")]
    [TestCase("1e400", "double", "INF")]
    [TestCase("-1.5e-10", "double", "-1.5E-10")]
    [TestCase("0.1", "float", "0.1")]
    [TestCase("16777217", "float", "1.6777216E7")]
    [TestCase("3.4028235E38", "float", "3.4028235E38")]
    [TestCase("1", "boolean", "true")]
    [TestCase(" false ", "boolean", "false")]
    [TestCase("P1Y2M3DT10H30M", "duration", "P1Y2M3DT10H30M")]
    [TestCase("P0Y", "duration", "PT0S")]
    [TestCase("P1DT0H", "duration", "P1D")]
    [TestCase("P13M", "duration", "P1Y1M")]
    [TestCase("-PT90M", "duration", "-PT1H30M")]
    [TestCase("-P14M", "yearMonthDuration", "-P1Y2M")]
    [TestCase("P0Y", "yearMonthDuration", "P0M")]
    [TestCase("PT36H", "dayTimeDuration", "P1DT12H")]
    [TestCase("PT0.50S", "dayTimeDuration", "PT0.5S")]
    [TestCase("P0D", "dayTimeDuration", "PT0S")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "2002-10-10T12:00:00-05:00")]
    [TestCase("2002-10-10T12:00:00.500Z", "dateTime", "2002-10-10T12:00:00.5Z")]
    [TestCase("2002-10-10T12:00:00+00:00", "dateTime", "2002-10-10T12:00:00Z")]
    [TestCase("2002-10-10T24:00:00", "dateTime", "2002-10-11T00:00:00")]
    [TestCase("1999-12-31T24:00:00", "dateTime", "2000-01-01T00:00:00")]
    [TestCase("2002-10-10T01:02:03.000", "dateTime", "2002-10-10T01:02:03")]
    [TestCase("24:00:00", "time", "00:00:00")]
    [TestCase("13:20:00.0+14:00", "time", "13:20:00+14:00")]
    [TestCase("2004-02-29", "date", "2004-02-29")]
    [TestCase("2000-02-29Z", "date", "2000-02-29Z")]
    [TestCase("12345", "gYear", "12345")]
    [TestCase("-0001", "gYear", "-0001")]
    [TestCase("0000", "gYear", "0000")]
    [TestCase("2001-12-05:00", "gYearMonth", "2001-12-05:00")]
    [TestCase("--05", "gMonth", "--05")]
    [TestCase("--02-29", "gMonthDay", "--02-29")]
    [TestCase("---31Z", "gDay", "---31Z")]
    [TestCase("0fb7", "hexBinary", "0FB7")]
    [TestCase("", "hexBinary", "")]
    [TestCase("AQID", "base64Binary", "AQID")]
    [TestCase("AQ ID", "base64Binary", "AQID")]
    [TestCase("QQ==", "base64Binary", "QQ==")]
    [TestCase(" a  b ", "token", "a b")]
    [TestCase("a\tb", "normalizedString", "a b")]
    [TestCase(" a ", "string", " a ")]
    [TestCase("abc", "NCName", "abc")]
    [TestCase("en-US", "language", "en-US")]
    [TestCase("127", "byte", "127")]
    [TestCase("255", "unsignedByte", "255")]
    [TestCase("18446744073709551615", "unsignedLong", "18446744073709551615")]
    [TestCase("http://example.com/a b", "anyURI", "http://example.com/a b")]
    [TestCase("2002-10-10T12:00:00Z", "dateTimeStamp", "2002-10-10T12:00:00Z")]
    public void CastString_ValidLexical_GivesCanonicalString(string lexical, string type, string expected)
    {
        // Act
        AtomicValue value = Value(lexical, type);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(value.GetStringValue(), Is.EqualTo(expected));
            Assert.That(value.Type, Is.SameAs(Xs(type)));
        });
    }

    [TestCase("1.0", "integer", "FORG0001")]
    [TestCase("abc", "decimal", "FORG0001")]
    [TestCase("1e5", "decimal", "FORG0001")]
    [TestCase(".", "decimal", "FORG0001")]
    [TestCase("128", "byte", "FORG0001")]
    [TestCase("-1", "unsignedInt", "FORG0001")]
    [TestCase("0", "positiveInteger", "FORG0001")]
    [TestCase("1:a", "NCName", "FORG0001")]
    [TestCase("en_US", "language", "FORG0001")]
    [TestCase("toolongtag", "language", "FORG0001")]
    [TestCase("2001-02-29", "date", "FORG0001")]
    [TestCase("1999-1-01", "date", "FORG0001")]
    [TestCase("02002-01-01", "date", "FORG0001")]
    [TestCase("2002-10-10T24:00:01", "dateTime", "FORG0001")]
    [TestCase("2002-10-10T12:60:00", "dateTime", "FORG0001")]
    [TestCase("2002-10-10", "dateTime", "FORG0001")]
    [TestCase("10:00:00+15:00", "time", "FORG0001")]
    [TestCase("10:00:00+14:30", "time", "FORG0001")]
    [TestCase("10:00", "time", "FORG0001")]
    [TestCase("--13", "gMonth", "FORG0001")]
    [TestCase("--02-30", "gMonthDay", "FORG0001")]
    [TestCase("2002-10-10Z", "dateTimeStamp", "FORG0001")]
    [TestCase("2002-10-10T00:00:00", "dateTimeStamp", "FORG0001")]
    [TestCase("P", "duration", "FORG0001")]
    [TestCase("PT", "duration", "FORG0001")]
    [TestCase("P1D2Y", "duration", "FORG0001")]
    [TestCase("P1.5Y", "duration", "FORG0001")]
    [TestCase("P1DT", "duration", "FORG0001")]
    [TestCase("1D", "duration", "FORG0001")]
    [TestCase("P1D", "yearMonthDuration", "FORG0001")]
    [TestCase("P1Y", "dayTimeDuration", "FORG0001")]
    [TestCase("P1M", "dayTimeDuration", "FORG0001")]
    [TestCase("P99999999999Y", "yearMonthDuration", "FODT0002")]
    [TestCase("abc", "hexBinary", "FORG0001")]
    [TestCase("ABC", "hexBinary", "FORG0001")]
    [TestCase("QR==", "base64Binary", "FORG0001")]
    [TestCase("AQI", "base64Binary", "FORG0001")]
    [TestCase("2", "boolean", "FORG0001")]
    [TestCase("TRUE", "boolean", "FORG0001")]
    [TestCase("Infinity", "double", "FORG0001")]
    [TestCase("1e", "double", "FORG0001")]
    [TestCase("1,5", "double", "FORG0001")]
    [TestCase("99999999999999999999999999999999", "decimal", "FOAR0002")]
    public void CastString_InvalidLexical_RaisesError(string lexical, string type, string code)
    {
        var ex = Assert.Throws(Is.InstanceOf<XmlZoatException>(), () => Value(lexical, type)) as XmlZoatException;

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void CastString_Xsd10_RejectsYearZeroAndPlusInf()
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => Value("0000-01-01", "date", XsdVersion.Xsd10), Throws.InstanceOf<XmlZoatDynamicException>());
            Assert.That(() => Value("+INF", "double", XsdVersion.Xsd10), Throws.InstanceOf<XmlZoatDynamicException>());
        });
    }

    [Test]
    public void CastString_Xsd10_NegativeYearsSkipYearZero()
    {
        // Arrange: under XSD 1.0, -0001 is 1 BCE, which XSD 1.1 numbers as year 0000.
        AtomicValue v10 = Value("-0001-03-01", "date", XsdVersion.Xsd10);
        AtomicValue v11 = Value("0000-03-01", "date");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(((DateTimeValue)v10).Value.Year, Is.EqualTo(0));
            Assert.That(v10.GetStringValue(), Is.EqualTo("-0001-03-01"));
            Assert.That(((DateTimeValue)v11).Value.Year, Is.EqualTo(0));
        });
    }

    // F&O 1.0 §17.1.2-17.1.8 between non-string types.
    [TestCase("1.5e0", "double", "integer", "1")]
    [TestCase("-1.9e0", "double", "integer", "-1")]
    [TestCase("1e20", "double", "integer", "100000000000000000000")]
    [TestCase("3.7", "decimal", "integer", "3")]
    [TestCase("-3.7", "decimal", "integer", "-3")]
    [TestCase("0.1", "double", "decimal", "0.1")]
    [TestCase("1e10", "float", "decimal", "10000000000")]
    [TestCase("5", "integer", "double", "5")]
    [TestCase("0.1", "decimal", "double", "0.1")]
    [TestCase("123456789012345678901234567890", "integer", "double", "1.2345678901234568E29")]
    [TestCase("1234567890123456789012345678", "integer", "decimal", "1234567890123456789012345678")]
    [TestCase("16777219", "double", "float", "1.6777218E7")]
    [TestCase("1e39", "double", "float", "INF")]
    [TestCase("-1e39", "double", "float", "-INF")]
    [TestCase("0.1", "float", "double", "0.10000000149011612")]
    [TestCase("true", "boolean", "double", "1")]
    [TestCase("false", "boolean", "decimal", "0")]
    [TestCase("true", "boolean", "integer", "1")]
    [TestCase("0", "integer", "boolean", "false")]
    [TestCase("-0.0", "decimal", "boolean", "false")]
    [TestCase("NaN", "double", "boolean", "false")]
    [TestCase("2", "float", "boolean", "true")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "date", "2002-10-10-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "time", "12:00:00-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "gYear", "2002-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "gYearMonth", "2002-10-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "gMonthDay", "--10-10-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "gDay", "---10-05:00")]
    [TestCase("2002-10-10T12:00:00-05:00", "dateTime", "gMonth", "--10-05:00")]
    [TestCase("2002-10-10", "date", "dateTime", "2002-10-10T00:00:00")]
    [TestCase("2002-10-10Z", "date", "gMonthDay", "--10-10Z")]
    [TestCase("P1Y2M3D", "duration", "yearMonthDuration", "P1Y2M")]
    [TestCase("P1Y2M3D", "duration", "dayTimeDuration", "P3D")]
    [TestCase("P1Y", "yearMonthDuration", "dayTimeDuration", "PT0S")]
    [TestCase("P1D", "dayTimeDuration", "yearMonthDuration", "P0M")]
    [TestCase("P1Y", "yearMonthDuration", "duration", "P1Y")]
    [TestCase("0FB7", "hexBinary", "base64Binary", "D7c=")]
    [TestCase("D7c=", "base64Binary", "hexBinary", "0FB7")]
    [TestCase("12", "byte", "unsignedShort", "12")]
    [TestCase("12", "unsignedShort", "integer", "12")]
    [TestCase("12.5", "decimal", "string", "12.5")]
    [TestCase("1e6", "double", "untypedAtomic", "1.0E6")]
    [TestCase("abc", "NCName", "token", "abc")]
    [TestCase("12", "integer", "byte", "12")]
    [TestCase("1.0e0", "double", "short", "1")]
    public void Cast_BetweenTypes_GivesExpectedValue(string lexical, string sourceType, string targetType, string expected)
    {
        // Arrange
        AtomicValue source = Value(lexical, sourceType);

        // Act
        AtomicValue result = AtomicCaster.Cast(source, Xs(targetType), CastContext.Default);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.GetStringValue(), Is.EqualTo(expected));
            Assert.That(result.Type, Is.SameAs(Xs(targetType)));
        });
    }

    [TestCase("NaN", "double", "integer", "FOCA0002")]
    [TestCase("INF", "float", "integer", "FOCA0002")]
    [TestCase("INF", "double", "decimal", "FOCA0002")]
    [TestCase("1e30", "double", "decimal", "FOCA0001")]
    [TestCase("123456789012345678901234567890", "integer", "decimal", "FOCA0001")]
    [TestCase("-1", "byte", "unsignedShort", "FORG0001")]
    [TestCase("300", "integer", "byte", "FORG0001")]
    [TestCase("1e3", "double", "byte", "FORG0001")]
    [TestCase("true", "boolean", "date", "XPTY0004")]
    [TestCase("2002-10-10", "date", "time", "XPTY0004")]
    [TestCase("12:00:00", "time", "date", "XPTY0004")]
    [TestCase("--05", "gMonth", "gDay", "XPTY0004")]
    [TestCase("1", "integer", "duration", "XPTY0004")]
    [TestCase("P1D", "duration", "integer", "XPTY0004")]
    [TestCase("http://a", "anyURI", "QName", "XPTY0004")]
    [TestCase("0F", "hexBinary", "integer", "XPTY0004")]
    [TestCase("2002-10-10", "date", "dateTimeStamp", "FORG0001")]
    [TestCase("1", "integer", "anyAtomicType", "XPST0080")]
    [TestCase("1", "integer", "NOTATION", "XPST0080")]
    public void Cast_BetweenTypes_Invalid_RaisesError(string lexical, string sourceType, string targetType, string code)
    {
        // Arrange
        AtomicValue source = Value(lexical, sourceType);

        // Act
        var ex = Assert.Throws(Is.InstanceOf<XmlZoatException>(), () => AtomicCaster.Cast(source, Xs(targetType), CastContext.Default)) as XmlZoatException;

        // Assert
        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void Cast_ErrorCategories_MatchTheCode()
    {
        AtomicValue boolean = Value("true", "boolean");
        AtomicValue integer = Value("1", "integer");

        Assert.Multiple(() =>
        {
            Assert.That(() => AtomicCaster.Cast(boolean, Xs("date"), CastContext.Default), Throws.InstanceOf<XmlZoatTypeException>());
            Assert.That(() => AtomicCaster.Cast(integer, Xs("anyAtomicType"), CastContext.Default), Throws.InstanceOf<XmlZoatStaticException>());
            Assert.That(() => Value("x", "integer"), Throws.InstanceOf<XmlZoatDynamicException>());
        });
    }

    [Test]
    public void Cast_UntypedAtomicToQName_IsTypeError()
    {
        AtomicValue untyped = StringValue.Untyped("xs:integer");

        var ex = Assert.Throws<XmlZoatTypeException>(() => AtomicCaster.Cast(untyped, Xs("QName"), CastContext.Default));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPTY0004"));
    }

    [Test]
    public void CastString_ToQName_ResolvesPrefix()
    {
        // Arrange
        var namespaces = new DictionaryNamespaceResolver(new Dictionary<string, string> { ["xs"] = NamespaceUris.Xs });
        var context = new CastContext(XsdVersion.Xsd11, namespaces);

        // Act
        var qname = (QNameValue)AtomicCaster.CastString(" xs:integer ", Xs("QName"), context);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(qname.NamespaceUri, Is.EqualTo(NamespaceUris.Xs));
            Assert.That(qname.LocalName, Is.EqualTo("integer"));
            Assert.That(qname.GetStringValue(), Is.EqualTo("xs:integer"));
        });
    }

    [Test]
    public void CastString_ToQName_UndeclaredPrefix_RaisesFONS0004()
    {
        var context = new CastContext(XsdVersion.Xsd11, new DictionaryNamespaceResolver(new Dictionary<string, string>()));

        var ex = Assert.Throws<XmlZoatDynamicException>(() => AtomicCaster.CastString("foo:bar", Xs("QName"), context));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FONS0004"));
    }

    [Test]
    public void Cast_ToSupertype_KeepsValueAndRelabels()
    {
        // F&O 1.0 §17.3.
        AtomicValue source = Value("65535", "unsignedShort");

        AtomicValue result = AtomicCaster.Cast(source, Xs("integer"), CastContext.Default);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<IntegerValue>());
            Assert.That(result.Type, Is.SameAs(BuiltInTypes.Integer));
            Assert.That(result.GetStringValue(), Is.EqualTo("65535"));
        });
    }

    [Test]
    public void Cast_IdentityCast_ReturnsSameInstance()
    {
        AtomicValue source = Value("2002-10-10", "date");

        AtomicValue result = AtomicCaster.Cast(source, Xs("date"), CastContext.Default);

        Assert.That(result, Is.SameAs(source));
    }

    [Test]
    public void IsCastPermitted_FollowsTheTable()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AtomicCaster.IsCastPermitted(Xs("string"), Xs("QName")), Is.True);
            Assert.That(AtomicCaster.IsCastPermitted(Xs("untypedAtomic"), Xs("QName")), Is.False);
            Assert.That(AtomicCaster.IsCastPermitted(Xs("dateTime"), Xs("gDay")), Is.True);
            Assert.That(AtomicCaster.IsCastPermitted(Xs("time"), Xs("dateTime")), Is.False);
            Assert.That(AtomicCaster.IsCastPermitted(Xs("short"), Xs("boolean")), Is.True);
        });
    }
}
