using BenchmarkDotNet.Attributes;
using XmlZoat.Benchmarks.Documents;
using XmlZoat.XQuery;

namespace XmlZoat.Benchmarks.XQuery;

/// <summary>
/// XMark-style queries over <see cref="AuctionDocument"/>: the numbers name the XMark query whose shape each one follows.
/// Q8, Q9 and Q11 are joins. "self-join" is the shape of the QT3 <c>app-Demos/itunes</c> query, which filters one variable by a
/// function of each item once for every distinct value. XmlZoat only, to track them across builds.
/// </summary>
[MemoryDiagnoser]
public class XMarkBenchmarks
{
    private XQueryExecutable _executable = null!;
    private XdmNode _source = null!;

    [Params(1_000, 4_000)]
    public int Size { get; set; }

    [Params("Q1", "Q2", "Q5", "Q6", "Q8", "Q9", "Q11", "Q14", "Q17", "Q20", "self-join")]
    public string Query { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        _executable = XQueryExecutable.Compile(Text(Query));
        _source = XdmDocument.Parse(AuctionDocument.Generate(Size));
    }

    [Benchmark(Description = "XmlZoat XQuery")]
    public string Evaluate() => _executable.CreateEvaluator().WithContextItem(_source).SerializeToString();

    private static string Text(string query) => query switch
    {
        "Q1" => "for $p in /site/people/person[@id = 'person0'] return string($p/name)",
        "Q2" => "for $a in /site/closed_auctions/closed_auction return <first>{ string($a/buyer[1]/@person) }</first>",
        "Q5" => "count(for $a in /site/closed_auctions/closed_auction where $a/price >= 40 return $a/price)",
        "Q6" => "for $s in /site/items return count($s//item)",
        "Q8" => @"for $p in /site/people/person
let $a := for $t in /site/closed_auctions/closed_auction where $t/buyer/@person = $p/@id return $t
return <bought person=""{ $p/name }"">{ count($a) }</bought>",
        "Q9" => @"for $p in /site/people/person
let $a := for $t in /site/closed_auctions/closed_auction
          where $p/@id = $t/buyer/@person
          return (for $i in /site/items/item where $t/itemref/@item = $i/@id return <item>{ string($i/name) }</item>)
return <person name=""{ $p/name }"">{ $a }</person>",
        "Q11" => @"for $p in /site/people/person
let $l := for $t in /site/closed_auctions/closed_auction where $p/profile/@income > 5000 * xs:decimal($t/price) return $t
return <items name=""{ $p/name }"">{ count($l) }</items>",
        "Q14" => "for $i in /site//item where contains(string($i/description), 'gold') return string($i/name)",
        "Q17" => "for $p in /site/people/person where empty($p/homepage/text()) return <person name=\"{ $p/name }\"/>",
        "Q20" => @"<result>
  <preferred>{ count(/site/people/person/profile[@income >= 100000]) }</preferred>
  <standard>{ count(/site/people/person/profile[@income < 100000 and @income >= 30000]) }</standard>
  <challenge>{ count(/site/people/person/profile[@income < 30000]) }</challenge>
  <na>{ count(for $p in /site/people/person where empty($p/profile/@income) return $p) }</na>
</result>",
        _ => @"declare variable $auctions := /site/closed_auctions/closed_auction;
declare function local:buyer($a as element()) as xs:string { string($a/buyer/@person) };
for $b in distinct-values($auctions/local:buyer(.))
return <buyer id=""{ $b }"">{ count($auctions[local:buyer(.) = $b]) }</buyer>",
    };
}
