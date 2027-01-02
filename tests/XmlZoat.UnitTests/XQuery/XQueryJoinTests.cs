using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using XmlZoat.Core.Items;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>
/// An equality between a <c>for</c> variable and another value is looked up in an index of the source. The result is what the loop
/// gives (XQuery 1.0 §3.8, XPath 2.0 §3.5.2). Writing the condition as <c>(A = B) or false()</c> keeps a query on the loop, so each
/// query is compared with that form of itself.
/// </summary>
[TestFixture]
public class XQueryJoinTests
{
    private static string Source => "<db>" +
        string.Concat(Enumerable.Range(0, 12).Select(i => "<p id='p" + i + "' n='" + i + "'/>")) +
        "<p id='twice'/><p id='twice'/><p/>" +
        string.Concat(Enumerable.Range(0, 30).Select(i => "<t n='" + i + "' who='p" + (i * 7 % 10) + "'" + (i % 5 == 0 ? " also='p" + (i % 3) + "'" : "") + "/>")) +
        "<t who='twice'/><t/>" +
        string.Concat(Enumerable.Range(0, 3).Select(g => "<g>" + string.Concat(Enumerable.Range(0, 10).Select(i => "<t n='" + g + "." + i + "' who='p" + ((i + g) % (g + 3)) + "'/>")) + "</g>")) +
        "</db>";

    private static string Run(string query, string source, out int lookups)
    {
        XQueryExecutable executable = XQueryExecutable.Compile(query);
        var context = executable.Compiled.CreateDynamicContext();
        context.SetFocus(XdmDocument.Parse(source).Item!, 1, 1);
        Item[] result = executable.Compiled.Evaluate(context);
        lookups = context.JoinLookups;
        return string.Join("|", result.Select(i => i.GetStringValue()));
    }

    /// <summary>Runs <paramref name="query"/> with <c>{A = B}</c> as written and as a loop, and checks the two agree.</summary>
    private static void AssertSameAsTheLoop(string query, string condition, bool indexed = true)
    {
        string joined = Run(query.Replace("{C}", condition), Source, out int lookups);
        string looped = Run(query.Replace("{C}", "(" + condition + ") or false()"), Source, out int none);

        Assert.Multiple(() =>
        {
            Assert.That(joined, Is.EqualTo(looped));
            Assert.That(none, Is.Zero);
            Assert.That(lookups, indexed ? Is.GreaterThan(0) : Is.Zero);
        });
    }

    private const string Nested = "for $p in /db/p return concat('(', string-join(for $t in /db/t where {C} return string($t/@n), ','), ')')";

    [TestCase("$t/@who = $p/@id")]
    [TestCase("$p/@id = $t/@who")]
    [TestCase("$t/@* = $p/@id")]
    [TestCase("$t/@who = $p/@*")]
    public void Keys_MatchAsTheLoopDoes(string condition) => AssertSameAsTheLoop(Nested, condition);

    [TestCase("for $p in /db/p return for $t at $i in /db/t where {C} return concat($i, ':', $t/@n)", "$t/@who = $p/@id")]
    [TestCase("for $p in /db/p, $t in /db/t where {C} return concat($p/@id, $t/@n)", "$t/@who = $p/@id")]
    [TestCase("for $p in /db/p for $t in /db/t where {C} order by $t/@n descending return concat($p/@id, $t/@n)", "$t/@who = $p/@id")]
    [TestCase("for $p in /db/p let $a := for $t in /db/t where {C} return for $q in /db/p where ($t/@who = $q/@id) or false() return $q return count($a)", "$t/@who = $p/@id")]
    [TestCase("for $d in (1, 2), $p in /db/p return count(for $t in /db/t where {C} return $t)", "$t/@who = $p/@id")]
    [TestCase("for $s in (/db, /db) for $p in /db/p return count(for $t in $s/t where {C} return $t)", "$t/@who = $p/@id")]
    [TestCase("for $g in /db/g, $p in /db/p return count(for $t in $g/t where {C} return $t)", "$t/@who = $p/@id")]
    [TestCase("/db/g/(for $p in /db/p return count(for $t in t where {C} return $t))", "$t/@who = $p/@id")]
    [TestCase("for $p in /db/p return count(for $t in /db/t where {C} return $t)", "$t/@who = $p/@id and $t/@n > 10")]
    [TestCase("declare variable $db := /db; declare function local:f($d as xs:integer, $id as xs:string) { if ($d = 0) then () else (count(for $t in $db/t where {C} return $t), local:f($d - 1, $id)) }; local:f(4, 'p3')", "$t/@who = $id")]
    public void EveryShape_MatchesTheLoop(string query, string condition) => AssertSameAsTheLoop(query, condition);

    [TestCase("for $p in /db/p return count(for $t in /db/t where {C} return $t)", "$t/@n = $p/@n cast as xs:integer?", false)]
    [TestCase("for $p in (1, 2, 3) return count(for $t in /db/t where {C} return $t)", "$t/@n = $p", false)]
    public void NumericComparison_IsLeftToTheLoop(string query, string condition, bool indexed) => AssertSameAsTheLoop(query, condition, indexed);

    [Test]
    public void KeyWrittenAsASequence_IsLeftToTheLoop() => AssertSameAsTheLoop(Nested, "$t/(@who, @also) = $p/@id", indexed: false);

    [Test]
    public void UntypedValue_AgainstANumber_ComparesAsNumbers() =>
        Assert.That(
            Run("for $v in (1, 2) return count(for $i in /d/i where $i/@n = $v return $i)", "<d><i n='01'/><i n='1.0'/><i n='2'/><i/><i/><i/><i/><i/><i/></d>", out _),
            Is.EqualTo("2|1"));

    [Test]
    public void ItemThatRaisesAnErrorAsItIsIndexed_RaisesItOnlyWhereTheLoopWould()
    {
        const string query = "let $s := (/d/i, 5) return for $v in ('a', 'a', 'a') return exists((for $i in $s where $i/@n = $v return $i)[1])";

        string result = Run(query, "<d><i n='a'/><i/><i/><i/><i/><i/><i/><i/></d>", out int lookups);

        Assert.That(result, Is.EqualTo("true|true|true"));
        Assert.That(lookups, Is.Zero);
    }

    [TestCase("for $v in (1, 'a') return count(for $i in /db/t where $i/@who = $v cast as xs:string return $i)", "0|0")]
    public void CastInTheProbe_IsLeftToTheLoop(string query, string expected) => Assert.That(Run(query, Source, out _), Is.EqualTo(expected));

    [Test]
    public void StringAgainstANumber_StillRaisesATypeError()
    {
        const string query = "let $s := ('a', 'b', 'c', 'd', 'e', 'f', 'g', 'h') return for $v in ('a', 'a', 5) return count(for $t in $s where $t = $v return $t)";

        XmlZoatException error = Assert.Catch<XmlZoatException>(() => Run(query, Source, out _))!;

        Assert.That(error.ErrorCode.LocalName, Is.EqualTo("XPTY0004"));
    }

    [Test]
    public void CodepointCollationDeclaredByName_IsIndexed()
    {
        Run(
            "declare default collation 'http://www.w3.org/2005/xpath-functions/collation/codepoint'; for $p in /db/p return count(for $t in /db/t where $t/@who = $p/@id return $t)",
            Source, out int lookups);

        Assert.That(lookups, Is.GreaterThan(0));
    }

    [Test]
    public void OtherCollation_IsLeftToTheLoop()
    {
        const string query =
            "declare default collation 'http://www.w3.org/2005/xpath-functions/collation/html-ascii-case-insensitive'; " +
            "for $v in ('a', 'a', 'a') return count(for $i in /d/i where $i/@n = $v return $i)";

        string result = Run(query, "<d><i n='a'/><i n='A'/><i/><i/><i/><i/><i/><i/></d>", out int lookups);

        Assert.That(result, Is.EqualTo("2|2|2"));
        Assert.That(lookups, Is.Zero);
    }

    [Test]
    public void SourceThatConstructsNodes_MakesNewOnesEachTime()
    {
        const string query = "let $r := for $v in ('a', 'a', 'a') return (for $e in (<x k='a'/>, <x/>, <x/>, <x/>, <x/>, <x/>, <x/>, <x/>, <x/>) where $e/@k = $v return $e) return count($r/.)";

        Assert.That(Run(query, Source, out int lookups), Is.EqualTo("3"));
        Assert.That(lookups, Is.Zero);
    }

    [Test]
    public void OneExecutable_IndexesEachRunsOwnDocument()
    {
        XQueryExecutable executable = XQueryExecutable.Compile("for $p in /d/p return count(for $t in /d/t where $t/@w = $p/@id return $t)");

        Parallel.For(1, 30, size =>
        {
            string source = "<d><p id='a'/><p id='a'/><p id='a'/>" + string.Concat(Enumerable.Repeat("<t w='a'/>", size)) + "</d>";

            string result = executable.CreateEvaluator().WithContextItem(XdmDocument.Parse(source)).SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

            Assert.That(result, Is.EqualTo(string.Join(" ", Enumerable.Repeat(size, 3))));
        });
    }
}
