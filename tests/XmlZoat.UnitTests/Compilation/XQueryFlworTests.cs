using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Compilation;

/// <summary>FLWOR expressions (XQuery 1.0 §3.8): for, let, where, order by and positional variables.</summary>
[TestFixture]
public class XQueryFlworTests
{
    private static string Run(string query)
    {
        var context = new StaticContext { Level = LanguageLevel.XQuery10 };
        CompiledExpression compiled = XPathCompiler.CompileModule(query, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static string ErrorOf(string query)
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run(query), query);
        return ex!.ErrorCode.LocalName;
    }

    [TestCase("for $x in (1,2,3) return $x * 2", "2|4|6")]
    [TestCase("let $x := (1,2,3) return count($x)", "3")]
    [TestCase("let $x := 1, $y := $x + 1 return $y", "2")]
    [TestCase("for $x in (1,2), $y in (10,20) return $x + $y", "11|21|12|22")]
    [TestCase("for $x in (1,2,3,4) where $x mod 2 = 0 return $x", "2|4")]
    [TestCase("for $x in ('a','b','c') for $y at $i in ('p','q') return concat($x, $y, $i)", "ap1|aq2|bp1|bq2|cp1|cq2")]
    [TestCase("for $x at $i in ('a','b','c') return $i", "1|2|3")]
    [TestCase("for $x in (3,1,2) order by $x return $x", "1|2|3")]
    [TestCase("for $x in (3,1,2) order by $x descending return $x", "3|2|1")]
    [TestCase("for $x in ('b','a','c') order by $x return $x", "a|b|c")]
    [TestCase("for $x in (1,2,3,4) stable order by $x mod 2 return $x", "2|4|1|3")]
    [TestCase("for $x in (1,2,3,4) order by $x mod 2 descending, $x descending return $x", "3|1|4|2")]
    [TestCase("for $x in (1,2,3) let $y := $x * $x where $y > 1 order by $y descending return $y", "9|4")]
    [TestCase("for $x in () return 1", "")]
    [TestCase("let $x := () return count($x)", "0")]
    [TestCase("for $x as xs:integer in (1,2) return $x", "1|2")]
    [TestCase("let $x as xs:integer* := (1,2) return sum($x)", "3")]
    [TestCase("for $x in (1,2) return for $y in (3,4) return $x * $y", "3|4|6|8")]
    [TestCase("declare default order empty greatest; for $x in (1, 2) order by (if ($x = 1) then () else $x) return $x", "2|1")]
    [TestCase("for $x in (1, 2) order by (if ($x = 1) then () else $x) empty greatest return $x", "2|1")]
    [TestCase("for $x in (1, 2) order by (if ($x = 1) then () else $x) empty least return $x", "1|2")]
    [TestCase("for $x in (1, 2) order by (if ($x = 1) then () else $x) descending empty least return $x", "2|1")]
    [TestCase("for $x in ('B','a') order by $x collation 'http://www.w3.org/2005/xpath-functions/collation/codepoint' return $x", "B|a")]
    [TestCase("for $x in (1,2,3) return let $y := $x return $y + 1", "2|3|4")]
    [TestCase("some $x as xs:integer in (1,2) satisfies $x = 2", "true")]
    [TestCase("every $x as xs:integer in (1,2) satisfies $x gt 0", "true")]
    public void Flwor_Evaluates(string query, string expected) => Assert.That(Run(query), Is.EqualTo(expected));

    [TestCase("for $x as xs:string in (1) return $x", "XPTY0004")]
    [TestCase("let $x as xs:integer := (1,2) return $x", "XPTY0004")]
    [TestCase("for $x in (1,2) order by ($x, $x) return $x", "XPTY0004")]
    [TestCase("for $x in (1, 'a') order by $x return $x", "XPTY0004")]
    [TestCase("some $x as xs:string in (1,2) satisfies true()", "XPTY0004")]
    [TestCase("for $x at $x in (1) return $x", "XQST0089")]
    [TestCase("for $x in (1) order by $x collation 'urn:none' return $x", "XQST0076")]
    [TestCase("for $x in (1) return $y", "XPST0008")]
    [TestCase("for $x in (1) order by $z return $x", "XPST0008")]
    [TestCase("for $x in (1) let $y := 1 for", "XPST0003")]
    public void Flwor_Errors(string query, string code) => Assert.That(ErrorOf(query), Is.EqualTo(code));
}
