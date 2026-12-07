using System;
using System.Linq;
using System.Numerics;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class ArithmeticTests
{
    private static string Run(string expression)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        return string.Join(" ", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    [TestCase("1 + 2", "3")]
    [TestCase("5 - 8", "-3")]
    [TestCase("6 * 7", "42")]
    [TestCase("7 idiv 2", "3")]
    [TestCase("-7 idiv 2", "-3")]
    [TestCase("7 idiv -2", "-3")]
    [TestCase("7 mod 3", "1")]
    [TestCase("-7 mod 3", "-1")]
    [TestCase("7 mod -3", "1")]
    [TestCase("6 div 4", "1.5")]
    [TestCase("6 div 3", "2")]
    [TestCase("1 div 3", "0.3333333333333333333333333333")]
    [TestCase("9223372036854775807 + 1", "9223372036854775808")]
    [TestCase("9223372036854775807 * 2", "18446744073709551614")]
    [TestCase("-9223372036854775808 - 1", "-9223372036854775809")]
    [TestCase("- -9223372036854775808", "9223372036854775808")]
    [TestCase("-9223372036854775808 idiv -1", "9223372036854775808")]
    [TestCase("-9223372036854775808 mod -1", "0")]
    [TestCase("0.1 + 0.2", "0.3")]
    [TestCase("5.5 mod 2", "1.5")]
    [TestCase("5.5 idiv 2", "2")]
    [TestCase("1.5 * 2", "3")]
    [TestCase("1e0 + 1", "2")]
    [TestCase("1e0 div 0", "INF")]
    [TestCase("-1e0 div 0", "-INF")]
    [TestCase("0e0 div 0", "NaN")]
    [TestCase("xs:double('NaN') + 1", "NaN")]
    [TestCase("5e0 mod 3", "2")]
    [TestCase("xs:double('INF') mod 3", "NaN")]
    [TestCase("3 mod xs:double('INF')", "3")]
    [TestCase("1 idiv xs:double('INF')", "0")]
    [TestCase("xs:untypedAtomic('3') + 1", "4")]
    [TestCase("1 + 2 * 3 - 4", "3")]
    [TestCase("10 - 2 - 3", "5")]
    [TestCase("2 * 3 mod 4", "2")]
    [TestCase("() + 1", "")]
    [TestCase("1 * ()", "")]
    public void Numeric(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("(1 + 2) instance of xs:integer", "true")]
    [TestCase("(1 div 2) instance of xs:decimal", "true")]
    [TestCase("(1 div 2) instance of xs:integer", "false")]
    [TestCase("(1 + 1.5) instance of xs:decimal", "true")]
    [TestCase("(1 + 1.5e0) instance of xs:double", "true")]
    [TestCase("(xs:float('1') + 1) instance of xs:float", "true")]
    [TestCase("(xs:float('1') + 1.5) instance of xs:float", "true")]
    [TestCase("(xs:float('1') + 1e0) instance of xs:double", "true")]
    [TestCase("(xs:int('1') + xs:short('2')) instance of xs:integer", "true")]
    [TestCase("(7.5 idiv 2) instance of xs:integer", "true")]
    [TestCase("(xs:untypedAtomic('1') + 1) instance of xs:double", "true")]
    public void ResultTypes(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("-(3)", "-3")]
    [TestCase("+3", "3")]
    [TestCase("-1.5", "-1.5")]
    [TestCase("- - 3", "3")]
    [TestCase("-xs:double('0')", "-0")]
    [TestCase("-xs:float('2.5')", "-2.5")]
    [TestCase("-()", "")]
    [TestCase("-xs:untypedAtomic('2')", "-2")]
    [TestCase("(+xs:int('5')) instance of xs:integer", "true")]
    public void Unary(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("xs:yearMonthDuration('P1Y') + xs:yearMonthDuration('P2M')", "P1Y2M")]
    [TestCase("xs:yearMonthDuration('P1Y') - xs:yearMonthDuration('P2M')", "P10M")]
    [TestCase("xs:dayTimeDuration('PT1H') - xs:dayTimeDuration('PT30M')", "PT30M")]
    [TestCase("xs:dayTimeDuration('PT1H') + xs:dayTimeDuration('P1D')", "P1DT1H")]
    [TestCase("xs:dayTimeDuration('PT1H') * 2", "PT2H")]
    [TestCase("2 * xs:dayTimeDuration('PT1H')", "PT2H")]
    [TestCase("xs:dayTimeDuration('PT1H') div 2", "PT30M")]
    [TestCase("xs:dayTimeDuration('PT1H') div xs:dayTimeDuration('PT30M')", "2")]
    [TestCase("xs:yearMonthDuration('P1Y') div xs:yearMonthDuration('P3M')", "4")]
    [TestCase("xs:yearMonthDuration('P1Y') * 1.5", "P1Y6M")]
    [TestCase("xs:yearMonthDuration('P1M') * 0.5", "P1M")]
    [TestCase("xs:yearMonthDuration('P2Y') div 2", "P1Y")]
    public void Durations(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("xs:date('2000-01-31') + xs:yearMonthDuration('P1M')", "2000-02-29")]
    [TestCase("xs:date('2001-01-31') + xs:yearMonthDuration('P1M')", "2001-02-28")]
    [TestCase("xs:date('2000-12-31') + xs:dayTimeDuration('P1D')", "2001-01-01")]
    [TestCase("xs:date('2000-01-01') - xs:dayTimeDuration('PT1H')", "1999-12-31")]
    [TestCase("xs:date('2000-01-01') - xs:dayTimeDuration('P366D')", "1998-12-31")]
    [TestCase("xs:date('2000-01-01Z') + xs:dayTimeDuration('P1D')", "2000-01-02Z")]
    [TestCase("xs:dateTime('2000-01-01T23:30:00') + xs:dayTimeDuration('PT45M')", "2000-01-02T00:15:00")]
    [TestCase("xs:dateTime('2000-03-01T00:00:00Z') - xs:dayTimeDuration('P1D')", "2000-02-29T00:00:00Z")]
    [TestCase("xs:dateTime('2000-01-31T10:00:00') + xs:yearMonthDuration('P1Y1M')", "2001-02-28T10:00:00")]
    [TestCase("xs:dateTime('2000-01-01T00:00:00') - xs:yearMonthDuration('P1M')", "1999-12-01T00:00:00")]
    [TestCase("xs:time('23:00:00') + xs:dayTimeDuration('PT2H')", "01:00:00")]
    [TestCase("xs:time('01:00:00') - xs:dayTimeDuration('PT2H')", "23:00:00")]
    [TestCase("xs:yearMonthDuration('P1Y') + xs:date('2000-01-01')", "2001-01-01")]
    [TestCase("xs:date('2000-03-01') - xs:date('2000-02-01')", "P29D")]
    [TestCase("xs:dateTime('2000-01-02T00:00:00Z') - xs:dateTime('2000-01-01T12:00:00Z')", "PT12H")]
    [TestCase("xs:time('10:00:00') - xs:time('09:30:00')", "PT30M")]
    [TestCase("xs:dateTime('2000-01-01T00:00:00+02:00') - xs:dateTime('2000-01-01T00:00:00Z')", "-PT2H")]
    public void DatesAndTimes(string expression, string expected)
    {
        Assert.That(Run(expression), Is.EqualTo(expected));
    }

    [TestCase("1 div 0", "FOAR0001")]
    [TestCase("1 idiv 0", "FOAR0001")]
    [TestCase("1 mod 0", "FOAR0001")]
    [TestCase("1.5 div 0", "FOAR0001")]
    [TestCase("1.5 mod 0", "FOAR0001")]
    [TestCase("1e0 idiv 0", "FOAR0001")]
    [TestCase("xs:double('NaN') idiv 1", "FOAR0002")]
    [TestCase("xs:double('INF') idiv 1", "FOAR0002")]
    [TestCase("79228162514264337593543950335 + 1.0", "FOAR0002")]
    [TestCase("'a' + 1", "XPTY0004")]
    [TestCase("(1, 2) + 1", "XPTY0004")]
    [TestCase("xs:boolean('true') + 1", "XPTY0004")]
    [TestCase("-'a'", "XPTY0004")]
    [TestCase("xs:untypedAtomic('x') + 1", "FORG0001")]
    [TestCase("xs:yearMonthDuration('P1Y') + xs:dayTimeDuration('PT1H')", "XPTY0004")]
    [TestCase("xs:dayTimeDuration('PT1H') * xs:dayTimeDuration('PT1H')", "XPTY0004")]
    [TestCase("xs:dayTimeDuration('PT1H') div 0", "FODT0002")]
    [TestCase("xs:dayTimeDuration('PT1H') * xs:double('NaN')", "FOCA0005")]
    [TestCase("xs:yearMonthDuration('P1Y') * xs:double('INF')", "FODT0002")]
    [TestCase("xs:date('2000-01-01') + xs:date('2000-01-01')", "XPTY0004")]
    [TestCase("xs:time('10:00:00') + xs:yearMonthDuration('P1M')", "XPTY0004")]
    [TestCase("xs:date('2000-01-01') - xs:dateTime('2000-01-01T00:00:00')", "XPTY0004")]
    [TestCase("xs:date('2000-01-01') * 2", "XPTY0004")]
    [TestCase("xs:duration('P1Y1D') + xs:duration('P1Y1D')", "XPTY0004")]
    [TestCase("xs:gYear('2000') + xs:yearMonthDuration('P1Y')", "XPTY0004")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void ErrorsAreDeferredToRunTime_NotRaisedByConstantFolding()
    {
        CompiledExpression compiled = XPathCompiler.Compile("if (1 = 2) then 1 div 0 else 'ok'", new StaticContext());

        Assert.That(compiled.Evaluate(compiled.CreateDynamicContext())[0].GetStringValue(), Is.EqualTo("ok"));
    }

    [Test]
    public void Integers_AgreeWithBigIntegerAcrossTheInt64Boundary()
    {
        long[] edges = { long.MinValue, long.MinValue + 1, -4294967296L, -3, -2, -1, 0, 1, 2, 3, 4294967296L, long.MaxValue - 1, long.MaxValue };
        foreach (long a in edges)
        {
            foreach (long b in edges)
            {
                AtomicValue x = IntegerValue.Of(a);
                AtomicValue y = IntegerValue.Of(b);
                Assert.Multiple(() =>
                {
                    Assert.That(Arithmetic.Evaluate(ArithmeticOperator.Add, x, y, 0).GetStringValue(), Is.EqualTo((new BigInteger(a) + b).ToString()), a + " + " + b);
                    Assert.That(Arithmetic.Evaluate(ArithmeticOperator.Subtract, x, y, 0).GetStringValue(), Is.EqualTo((new BigInteger(a) - b).ToString()), a + " - " + b);
                    Assert.That(Arithmetic.Evaluate(ArithmeticOperator.Multiply, x, y, 0).GetStringValue(), Is.EqualTo((new BigInteger(a) * b).ToString()), a + " * " + b);
                    if (b != 0)
                    {
                        Assert.That(Arithmetic.Evaluate(ArithmeticOperator.IntegerDivide, x, y, 0).GetStringValue(), Is.EqualTo(BigInteger.Divide(a, b).ToString()), a + " idiv " + b);
                        Assert.That(Arithmetic.Evaluate(ArithmeticOperator.Modulo, x, y, 0).GetStringValue(), Is.EqualTo(BigInteger.Remainder(a, b).ToString()), a + " mod " + b);
                    }
                });
            }
        }
    }
}
