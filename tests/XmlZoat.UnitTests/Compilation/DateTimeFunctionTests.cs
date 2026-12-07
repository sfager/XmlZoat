using System;
using System.Linq;
using XmlZoat.Core;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.Compilation;

[TestFixture]
public class DateTimeFunctionTests
{
    private static string Run(string expression, int implicitTimezoneMinutes = 0)
    {
        CompiledExpression compiled = XPathCompiler.Compile(expression, new StaticContext());
        var ctx = compiled.CreateDynamicContext();
        ctx.ImplicitTimezoneMinutes = implicitTimezoneMinutes;
        return string.Join("|", compiled.Evaluate(ctx).Select(i => i.GetStringValue()));
    }

    [TestCase("year-from-dateTime(xs:dateTime('1999-05-31T13:20:00-05:00'))", "1999")]
    [TestCase("month-from-dateTime(xs:dateTime('1999-12-31T19:20:00-05:00'))", "12")]
    [TestCase("day-from-dateTime(xs:dateTime('1999-05-31T13:20:00-05:00'))", "31")]
    [TestCase("hours-from-dateTime(xs:dateTime('1999-05-31T08:20:00-05:00'))", "8")]
    [TestCase("minutes-from-dateTime(xs:dateTime('1999-05-31T13:20:00-05:00'))", "20")]
    [TestCase("seconds-from-dateTime(xs:dateTime('1999-05-31T13:20:00-05:00'))", "0")]
    [TestCase("seconds-from-dateTime(xs:dateTime('1999-05-31T13:20:12.5Z'))", "12.5")]
    [TestCase("timezone-from-dateTime(xs:dateTime('1999-05-31T13:20:00-05:00'))", "-PT5H")]
    [TestCase("timezone-from-dateTime(xs:dateTime('1999-05-31T13:20:00Z'))", "PT0S")]
    [TestCase("count(timezone-from-dateTime(xs:dateTime('1999-05-31T13:20:00')))", "0")]
    [TestCase("year-from-date(xs:date('1999-05-31'))", "1999")]
    [TestCase("month-from-date(xs:date('1999-05-31'))", "5")]
    [TestCase("day-from-date(xs:date('1999-05-31-05:00'))", "31")]
    [TestCase("timezone-from-date(xs:date('1999-05-31-05:00'))", "-PT5H")]
    [TestCase("hours-from-time(xs:time('11:23:00'))", "11")]
    [TestCase("minutes-from-time(xs:time('11:23:00'))", "23")]
    [TestCase("seconds-from-time(xs:time('11:23:45.5'))", "45.5")]
    [TestCase("timezone-from-time(xs:time('13:20:00-05:00'))", "-PT5H")]
    [TestCase("count(year-from-date(()))", "0")]
    [TestCase("years-from-duration(xs:duration('P20Y15M'))", "21")]
    [TestCase("months-from-duration(xs:duration('P20Y15M'))", "3")]
    [TestCase("months-from-duration(xs:duration('-P20Y18M'))", "-6")]
    [TestCase("days-from-duration(xs:duration('P3DT10H'))", "3")]
    [TestCase("hours-from-duration(xs:duration('P3DT10H'))", "10")]
    [TestCase("hours-from-duration(xs:duration('P3DT12H32M12S'))", "12")]
    [TestCase("minutes-from-duration(xs:duration('-P5DT12H30M'))", "-30")]
    [TestCase("seconds-from-duration(xs:duration('P3DT10H12.5S'))", "12.5")]
    [TestCase("seconds-from-duration(xs:duration('-PT256S'))", "-16")]
    [TestCase("days-from-duration(xs:yearMonthDuration('P2Y'))", "0")]
    public void Components(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("dateTime(xs:date('1999-12-31'), xs:time('12:00:00'))", "1999-12-31T12:00:00")]
    [TestCase("dateTime(xs:date('1999-12-31'), xs:time('12:00:00Z'))", "1999-12-31T12:00:00Z")]
    [TestCase("dateTime(xs:date('1999-12-31Z'), xs:time('12:00:00'))", "1999-12-31T12:00:00Z")]
    [TestCase("count(dateTime((), xs:time('12:00:00')))", "0")]
    public void DateTimeConstruction(string expression, string expected) => Assert.That(Run(expression), Is.EqualTo(expected));

    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00-07:00'), xs:dayTimeDuration('-PT10H'))", "2002-03-07T07:00:00-10:00")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00'), xs:dayTimeDuration('-PT10H'))", "2002-03-07T10:00:00-10:00")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00-07:00'), ())", "2002-03-07T10:00:00")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00'))", "2002-03-07T10:00:00-05:00")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00-07:00'))", "2002-03-07T12:00:00-05:00")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T23:00:00-05:00'), xs:dayTimeDuration('PT5H'))", "2002-03-08T09:00:00+05:00")]
    [TestCase("adjust-date-to-timezone(xs:date('2002-03-07'), xs:dayTimeDuration('-PT10H'))", "2002-03-07-10:00")]
    [TestCase("adjust-date-to-timezone(xs:date('2002-03-07-07:00'), xs:dayTimeDuration('-PT10H'))", "2002-03-06-10:00")]
    [TestCase("adjust-date-to-timezone(xs:date('2002-03-07-07:00'), ())", "2002-03-07")]
    [TestCase("adjust-time-to-timezone(xs:time('10:00:00'), xs:dayTimeDuration('-PT10H'))", "10:00:00-10:00")]
    [TestCase("adjust-time-to-timezone(xs:time('10:00:00-07:00'), xs:dayTimeDuration('-PT10H'))", "07:00:00-10:00")]
    [TestCase("adjust-time-to-timezone(xs:time('10:00:00-07:00'), xs:dayTimeDuration('PT10H'))", "03:00:00+10:00")]
    [TestCase("count(adjust-time-to-timezone(()))", "0")]
    public void Adjust(string expression, string expected) => Assert.That(Run(expression, -300), Is.EqualTo(expected));

    [Test]
    public void ImplicitTimezone_ReportsTheContextValue()
    {
        Assert.That(Run("implicit-timezone()", -300), Is.EqualTo("-PT5H"));
    }

    [Test]
    public void CurrentFunctions_AreStableWithinOneEvaluation()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Run("current-dateTime() eq current-dateTime()"), Is.EqualTo("true"));
            Assert.That(Run("xs:date(current-dateTime()) eq current-date()"), Is.EqualTo("true"));
            Assert.That(Run("xs:time(current-dateTime()) eq current-time()"), Is.EqualTo("true"));
            Assert.That(Run("timezone-from-dateTime(current-dateTime())", 120), Is.EqualTo("PT2H"));
        });
    }

    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00'), xs:dayTimeDuration('PT15H'))", "FODT0003")]
    [TestCase("adjust-dateTime-to-timezone(xs:dateTime('2002-03-07T10:00:00'), xs:dayTimeDuration('PT30S'))", "FODT0003")]
    [TestCase("dateTime(xs:date('1999-12-31+01:00'), xs:time('12:00:00Z'))", "FORG0008")]
    public void Errors(string expression, string code)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(expression));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo(code));
    }
}
