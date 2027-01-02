# Benchmark baselines

Two records: the position at the start of Phase 9, and then the Phase 2 baseline required by `docs/design.md`
Section 15 (Phase 2 exit) and Section 13. The Phase 2 record shows how
XmlZoat performs at the end of Phase 2, what that shows, and the numeric targets later phases are held to.

Treat the **numbers** as a record of one machine on one day, not as a specification: compare ratios, not
absolute times. The **targets** at the end are proposals for the project owner to confirm.

## Phase 9 starting baseline (slice 123)

The Phase 2 figures further down are kept as a record. This section is the position at the start of Phase 9, on a
different machine, so **times cannot be compared between the two**. Compare ratios within one section.

| | |
| --- | --- |
| Date | January 2027 |
| Commit | `develop` at 764ab5d, plus the benchmarks added in this slice |
| Machine | Snapdragon X Elite (X1E80100, 12 cores, Arm64), 32 GB, Windows 11 |
| Runtimes | .NET 8.0.34 (`net8.0`) and .NET Framework 4.8 (`net48`), both Arm64 RyuJIT |
| Tool | BenchmarkDotNet 0.14.0, `--job short`, `MemoryDiagnoser` |

```
dotnet run -c Release --project bench/XmlZoat.Benchmarks -f net8.0 -- \
  --filter "*ParseBenchmarks*" "*XPath*" "*SerializationBenchmarks*" "*Xslt*" "*XMark*" "*Validation*" \
  --runtimes net8.0 net48 --job short --exporters github
```

The short job's error intervals are wide: treat a gap under about 20% as noise. Every pair of numbers below is
`net8.0` / `net48`. Single allocation figures are `net8.0`.

### Targets from Phase 2

| Target | Result | Status |
| --- | --- | --- |
| Parse at least as fast as `XDocument.Parse` at every size | 20,000 items: 1.4x faster / level. 1,000 items: 1.4x / 1.5x slower | Missed at 1,000 items |
| Parse at least 120 / 100 MB/s at 20,000 items | 159 / 106 MB/s | Met |
| Parse allocates at most 5x the source size | about 11.6x | Missed |
| Serialization no slower than `XmlWriter` (`net8.0`), within 1.25x (`net48`), at 20,000 items | 2.9x / 4.3x slower | Missed |
| Serialization allocates at most 2x the BCL path | 3.1x | Missed |
| No XPath query slower than `System.Xml.XPath` | `count(//keyword/ancestor::item)` 16x / 12x slower at 20,000 items; `sum(//item/price)` 1.1x on `net8.0` | Missed |
| At least 2x faster on descendant-axis queries, at 20,000 items | `count(//item)` 3.4x / 1.8x; id lookup 1.8x / 1.5x | Missed except `count(//item)` on `net8.0` |
| Aggregates allocate no per-node objects | `count(//item)` allocates 800 KB at 20,000 items | Missed |
| No axis or operator superlinear (20x input at most 25x time) | `ancestor::` 231x / 191x; `distinct-values` 44x / 31x; `max` 44x / 27x; `sum` 40x / 28x; the `for $i in //item` expression 36x / 29x. `XDocument.Parse` grows 42x in the same run, so growth of 30x to 45x may be garbage collection and cache effects; 231x is not | Missed |
| XPath compile at most 3x the time and 2x the allocation of `System.Xml.XPath` | 6.1x / 5.3x time, 2.6x allocation | Missed |
| Faster than `XslCompiledTransform` on its own workloads (design.md Section 15) | Slower on all eight, on both runtimes | Missed |

The regression gate (20% time, 10% allocation) needs a baseline from the same machine. This section is the first one
it can use on this machine.

### XSLT 1.0 against `System.Xml.Xsl`

How many times as long XmlZoat takes. "Transform" runs over a tree that is already built; "End to end" reads the
text, transforms and writes it through the `XslCompiledTransform` facade with `MatchBcl`.

| Workload | Transform, 1,000 items | Transform, 4,000 items | End to end, 1,000 | End to end, 4,000 |
| --- | ---: | ---: | ---: | ---: |
| dispatch | 367x / 297x | 1217x / 1144x | 68x / 83x | 190x / 273x |
| identity | 20x / 18x | 20x / 20x | 8.6x / 9.5x | 9.5x / 11x |
| keys | 24x / 34x | 94x / 100x | 3.0x / 3.6x | 5.0x / 7.7x |
| numbers | 2.4x / 2.7x | 6.4x / 7.4x | 2.4x / 2.8x | 6.4x / 7.4x |
| recursion | 7.4x / 9.1x | 6.3x / 8.1x | 1.5x / 2.4x | 1.8x / 2.2x |
| sort | 2.3x / 3.9x | 3.7x / 5.2x | 1.9x / 1.8x | 2.2x / 2.9x |
| strings | 5.3x / 5.6x | 6.6x / 5.7x | 2.8x / 1.8x | 2.6x / 2.7x |
| table | 33x / 27x | 33x / 26x | 7.0x / 7.1x | 9.9x / 12x |

Allocation is further apart than time: at 4,000 items `identity` allocates 741 MB against 11 MB (65x), `table` 233 MB
against 1.5 MB, `dispatch` 16 GB against 4 MB and `numbers` 22 GB against 2 MB. Stylesheet compilation is not a
problem: 0.4x to 1.2x the time of `System.Xml.Xsl` and 1.4x to 1.9x its allocation.

The sizes are 1,000 and 4,000 items, not 20,000, because of the superlinear cases below.

### Superlinear cases (4x the input)

| Case | Time grows | Cause |
| --- | ---: | --- |
| XSLT `numbers` (`xsl:number level="any"`) | 42x / 43x | Each call walks back over every preceding node (`Numbering.cs`, `Any`) and asks each for its parent, which `TinyTree.Parent` finds by following sibling links to the end. Read in the code, not profiled. |
| XSLT `dispatch` | 14x / 15x | A pattern that is not a bare step is matched by evaluating it forwards from each ancestor (`Rules.cs`, `PatternAlternative.Matches`). Read in the code, not profiled. |
| XSLT `keys` (Muenchian grouping) | 16x / 11x | Not examined. |
| XMark joins Q8, Q9, Q11 and the self-join | 15x to 16x | Nested loops; design.md Section 8 calls for a hash join. |
| XSLT 2.0 recursive function that passes a sequence down (1,000 to 20,000 items, 20x) | 437x / 390x, 38 GB | Not examined; allocation that grows with the square of the input suggests the sequence is copied on each call. |

`TinyTree.Parent` (`TinyTree.cs`) costs as many steps as the node has following siblings. It is the likely cause of the
`ancestor::` result too, though that has not been profiled.

### Allocation by element construction

The workloads that mostly build elements allocate about 6 to 12 KB for each one they build (`sort` 7 KB, `table` 12 KB,
XMark Q2 6 KB, Q17 7.5 KB, whole-query allocation divided by elements). A constructor creates its own `TreeBuilder`
(`ConstructorExpressions.cs`), which starts with arrays sized for a document. This may be why `identity` and `table` are
20x to 33x slower while growing linearly. Not profiled.

### XQuery (XMark-style), XmlZoat only

| Query | 1,000 | 4,000 | Allocated at 4,000 |
| --- | ---: | ---: | ---: |
| Q1 (exact match) | 0.11 / 0.19 ms | 0.44 / 0.75 ms | 2 MB |
| Q2 | 1.3 / 2.3 ms | 11 / 13 ms | 25 MB |
| Q5 | 0.25 / 0.46 ms | 1.1 / 2.0 ms | 3 MB |
| Q6 | 0.03 / 0.06 ms | 0.10 / 0.26 ms | 0.2 MB |
| Q8 (join) | 290 / 453 ms | 4.6 / 7.2 s | 20 GB |
| Q9 (join) | 594 / 878 ms | 9.4 / 14 s | 40 GB |
| Q11 (theta join) | 359 / 597 ms | 5.5 / 9.7 s | 16 GB |
| Q14 | 0.16 / 0.37 ms | 0.67 / 1.5 ms | 2 MB |
| Q17 | 0.93 / 1.5 ms | 8.0 / 10 ms | 19 MB |
| Q20 | 0.71 / 1.2 ms | 2.8 / 4.9 ms | 10 MB |
| self-join (the shape of `app-Demos/itunes`) | 357 / 546 ms | 5.8 / 8.8 s | 23 GB |

### XSLT 2.0, XmlZoat only

| Workload | 1,000 | 20,000 | Allocated at 20,000 |
| --- | ---: | ---: | ---: |
| grouping | 0.50 / 1.0 ms | 22 / 36 ms | 15 MB |
| keys | 1.6 / 2.5 ms | 75 / 105 ms | 111 MB |
| regex | 7.0 / 13 ms | 181 / 314 ms | 461 MB |
| functions (tail recursion) | 44 / 67 ms | 19 / 26 s | 38 GB |

A recursive `xsl:function` call is a tail call only when it is the whole of an `xsl:sequence`. Written inside an XPath
`if`, the same function stops at the depth limit of 1,000.

### Validation, strict XSD 1.0

| Items | `XmlReader` with `XmlSchemaSet` | XmlZoat | Allocated |
| --- | ---: | ---: | ---: |
| 1,000 | 2.4 / 4.3 ms | 16 / 27 ms | 1 MB against 16 MB |
| 20,000 | 66 / 107 ms | 403 / 539 ms | 20 MB against 311 MB |

XmlZoat's result carries the validated document and the BCL reader builds no tree, so part of the gap is expected.
There is no target for validation, XMark or XSLT 2.0 yet.

### A difference in formatting

In the `keys` workload a `sum()` of 445 prices is written as `19509.100000000017` by XmlZoat and `19509.100000000016`
by `System.Xml.Xsl`. Both strings parse to the same double, so the sums agree and the last digit written does not. The
benchmark formats the total.

## After slice 124: parent lookup and pattern matching

The same machine and commands as the starting baseline, for the `Parse`, `XPath` and `Xslt` suites. Two changes:

- `TinyTree.Parent` followed sibling links to the last child on every call. A tree now builds a parent array the first time
  it meets a long walk.
- A path pattern was evaluated forwards from each ancestor of the node. It is now matched from the node upwards.

| Case | Before | After |
| --- | ---: | ---: |
| XSLT 1.0 `dispatch`, transform, 4,000 items | 4.1 / 7.2 s, 16 GB | 63 / 93 ms, 314 MB |
| XSLT 1.0 `numbers`, transform, 4,000 items | 22 / 30 s | 3.0 / 4.1 s |
| XPath `count(//keyword/ancestor::item)`, 20,000 items | 113 / 159 ms | 7.9 / 13 ms |
| XSLT 1.0 `table`, end to end, 4,000 items | 173 / 238 ms | 66 / 92 ms |
| XSLT 1.0 `identity`, end to end, 4,000 items | 277 / 399 ms | 170 / 243 ms |

Against the targets:

- **No XPath query slower than `System.Xml.XPath`:** `ancestor::` is now level with it (1.07x / 0.99x). `sum(//item/price)` is
  still 1.1x on `net8.0`, so the target is still missed.
- **No superlinear axis or operator:** still missed, because of `xsl:number`, Muenchian grouping with keys, the joins and the
  recursive function. `ancestor::` grows 40x / 29x for 20x the input, from 231x / 191x, which is the same range as the other
  queries and `XDocument.Parse`.
- **Faster than `XslCompiledTransform`:** `numbers` is now level (0.9x / 1.1x at 1,000 items), and `System.Xml.Xsl` is quadratic
  on it too. The other seven are still slower. Transform-only, at 4,000 items: `dispatch` 18x / 14x (from 1217x / 1144x),
  `identity` 16x / 15x, `table` 34x / 26x, `keys` 81x / 88x. End to end, `dispatch` is 3.5x / 4.7x (from 190x / 273x).

What is left: `numbers` still grows 15x for 4x the input and still allocates 22 GB at 4,000 items; only the cost of each step
has fallen. A pattern with a positional predicate, such as `item[1]` or `para[last()]`, still evaluates its step from the parent
for each sibling, so it is quadratic on a wide parent; no benchmark measures this. `dispatch` grows linearly but allocates about 80 KB per item, and `identity` and `table` allocate as much as
before. None of that has been profiled. `keys`, the XMark joins and the recursive function are unchanged. Parse, XPath 2.0
and stylesheet compilation did not move beyond noise.

## After slice 125: element construction

The same machine and commands, for the `Parse`, `Xslt` and `XMark` suites. The `System.Xml.Xsl` rows ran about 10% slower
than in the previous run, so a timing difference of that size is noise. Profiling answered the question the slice 123
section left open, and found two costs:

- Every tree builder started with arrays sized for a document: about 5 KB for a single text node.
- Instructions returned finished nodes, which each enclosing constructor copied again. An identity transformation allocated
  13 KB per node on a chain 100 elements deep and 41 KB on a chain 400 deep; it now allocates about 1.5 KB at either depth.

A fragment builder now starts small, and the instructions that make up the content of a node write into it.

XSLT 1.0, transform only, 4,000 items. The ratio is XmlZoat's time over that of `System.Xml.Xsl` (`net8.0` / `net48`):

| Workload | Time before | Time after | Allocated before | Allocated after | Ratio after |
| --- | ---: | ---: | ---: | ---: | ---: |
| dispatch | 63 / 93 ms | 23 / 35 ms | 314 MB | 47 MB | 6.1x / 4.6x |
| identity | 141 / 197 ms | 43 / 68 ms | 742 MB | 99 MB | 4.0x / 4.6x |
| table | 45 / 61 ms | 8.2 / 16 ms | 233 MB | 20 MB | 5.6x / 6.1x |
| sort | 17 / 22 ms | 4.1 / 7.4 ms | 29 MB | 7 MB | 0.96x / 1.6x |
| strings | 22 / 32 ms | 11 / 18 ms | 72 MB | 28 MB | 2.6x / 2.7x |
| recursion | 26 / 46 ms | 23 / 41 ms | 137 MB | 69 MB | 5.0x / 6.7x |
| keys | 76 / 142 ms | 86 / 158 ms | 144 MB | 144 MB | 82x / 93x |
| numbers | 3.0 / 4.1 s | 2.7 / 4.2 s | 23 GB | 23 GB | 0.70x / 0.94x |

End to end (parse, transform and serialize), `dispatch` is 2.0x / 2.5x, `identity` 2.3x / 2.8x, `table` 1.6x / 2.1x,
`recursion` 1.5x / 1.8x, `strings` 0.93x / 1.0x and `sort` 0.91x / 1.1x.

XQuery changes only through the smaller builders: at 4,000 items Q2 allocates 12 MB (from 25 MB) and takes 7.3 / 9.8 ms
(from 11 / 13 ms), and Q17 allocates 9 MB (from 19 MB) and takes 5.8 / 7.6 ms (from 8.0 / 10 ms). Parse allocates what it
did. XSLT 2.0 `regex` and `keys` on 20,000 items allocate about 40% less.

Against the target of being **faster than `XslCompiledTransform`**: still missed. Transform only, `numbers` is ahead on
both runtimes and `sort` is level on `net8.0`; the other six are slower, `keys` by far the most. `keys`, `numbers`, the
XMark joins and the recursive function that passes a sequence down were not touched.

## After slice 126: `xsl:number`

The same machine and commands, for the XSLT 1.0 suite. A run now keeps what `xsl:number` has counted, so a call carries on
from the last one instead of counting again.

| XSLT 1.0 `numbers` (`level="any"`, `net8.0` / `net48`) | 1,000 items | 4,000 items |
| --- | ---: | ---: |
| Transform, before | 168 / 268 ms, 1.4 GB | 2.7 / 4.2 s, 23 GB |
| Transform, after | 2.3 / 4.4 ms, 6 MB | 9.6 / 19 ms, 25 MB |
| `System.Xml.Xsl` transform | 244 / 264 ms | 3.9 / 4.2 s |
| End to end, after | 7.5 / 9.2 ms | 29 / 39 ms |

The other workloads did not move. XmlZoat's time now grows with the input, and `System.Xml.Xsl` is still quadratic here.

A probe of 4,000 and 16,000 items under one element showed the same for the other forms, each growing about 4x for 4x the
input: `level="any"` with `count` and `from`, `single`, `multiple`, and `single` over items sorted in reverse. At 16,000
items these take 26 to 52 ms and allocate 18 to 36 MB, from 0.8 to 7.6 s and 5 to 31 GB.

Still superlinear: Muenchian grouping with `keys`, the XMark joins, the recursive function that passes a sequence down, and
patterns with a positional predicate.

## After slice 127: joins

The same machine and commands, for the `XMark` suite. An equality join in a `where` clause now looks its items up in an index.

| Query, 4,000 items (`net8.0` / `net48`) | Time before | Time after | Allocated before | Allocated after |
| --- | ---: | ---: | ---: | ---: |
| Q8 | 5.2 / 7.9 s | 22 / 27 ms | 21 GB | 31 MB |
| Q9 | 10 / 16 s | 29 / 39 ms | 42 GB | 58 MB |

From 1,000 to 4,000 items both now allocate about 4x as much. Time grows 5.9x / 6.7x for Q8 (3.7 / 4.1 ms to 22 / 27 ms)
and 3.8x / 4.8x for Q9 (7.5 / 8.1 ms to 29 / 39 ms). A probe on `net8.0`, one run of each, took 90 ms and 127 MB for Q8 and
136 ms and 239 MB for Q9 on 16,000 items. The other queries did not move: Q5 and Q2 read slower in
this run on `net8.0`, and timing them alone against the build before the change showed no difference.

Q11 (`>` rather than `=`) and the self-join (a predicate that calls a function) are still nested loops: 6 / 11 s and
7 / 10 s.

## After slice 128: sequences passed to functions

The same machine and commands, for the `Xslt`, `XMark` and `XPath` suites. A function that passes a sequence down to itself no
longer copies it, converts it or walks it at each call.

| XSLT 2.0 `functions` (`net8.0` / `net48`) | 1,000 items | 20,000 items |
| --- | ---: | ---: |
| Time before | 48 / 75 ms | 21 / 29 s |
| Time after | 1.2 / 1.9 ms | 31 / 48 ms |
| Allocated before | 90 MB | 38 GB |
| Allocated after | 2.8 MB | 58 MB |

XSLT 1.0 `keys` also gained, because it takes the first of a sequence with `[1]`: transform only, at 4,000 items, 87 / 156 ms
and 144 MB became 55 / 106 ms and 88 MB.

The other XSLT and XMark figures did not move. XPath timings read about 15% above the slice 124 figures with the same
allocation; timing similar queries on `net8.0` on the builds before and after this change showed no difference.

A probe of 899 levels of XQuery recursion and of `xsl:call-template` recursion over 5,000 and 80,000 items allocates about
1.3 MB at either size, from as much as 5.9 GB. A template parameter with `as="element(item)*"` is still checked item by
item at each call: 289 ms on 80,000 items.

A function that builds a new sequence at each call, such as with `subsequence($s, 2)`, is still quadratic.

## After slice 129: keys

The same machine and commands, for the `Xslt` suites. A lookup of one key value no longer copies the nodes it finds, and
building the index of a key makes a node only where its pattern could match.

| XSLT 1.0 `keys`, 4,000 items (`net8.0` / `net48`) | Before | After |
| --- | ---: | ---: |
| Transform | 55 / 106 ms | 5.0 / 10 ms |
| Allocated | 88 / 103 MB | 8.9 / 9.6 MB |
| Against `System.Xml.Xsl`, transform | 53x / 68x | 4.8x / 6.3x |
| End to end | 65 / 122 ms | 20 / 29 ms |

End to end against `System.Xml.Xsl`, `keys` is 1.7x / 1.5x at 1,000 items and 1.0x / 1.4x at 4,000. XSLT 2.0 `keys` on 20,000 items went
from 53 / 68 ms and 71 MB to 36 / 50 ms and 29 MB. The other timings did not move; `recursion` allocates about 6% less. A probe of 4,000 and 16,000
items under `net8.0` allocated 9.2 and 37 MB and took 4.9 and 25 ms: the quadratic cost is gone.

Transform only, `keys` is still slower than `System.Xml.Xsl`, so that target is still missed.

## Phase 2: how it was measured

| | |
| --- | --- |
| Date | December 2026 |
| Commit | `develop` after PR #23, plus the benchmarks in this change |
| Machine | Intel Core i7-6650U (Skylake, 2 cores / 4 threads), Windows 10 22H2 |
| Runtimes | .NET 8.0.34 (`net8.0`) and .NET Framework 4.8 (`net48`), both x64 RyuJIT |
| Tool | BenchmarkDotNet 0.14.0, `--job short` (3 warm-up and 3 measured iterations, one launch), `MemoryDiagnoser` |

The short job keeps a full run to about 15 minutes. Its error intervals are wide, so a gap under about 20% is
inside the noise. Re-run with the default job before relying on a small difference.

```
dotnet run -c Release --project bench/XmlZoat.Benchmarks -f net8.0 -- \
  --filter "*ParseBenchmarks*" "*XPath*" "*SerializationBenchmarks*" \
  --runtimes net8.0 net48 --job short --exporters github
dotnet run -c Release --project bench/XmlZoat.Benchmarks -f net8.0 -- --print-sizes
```

**Input.** `SampleDocument.Generate(items)` writes an XMark-style auction document (items with attributes, mixed
content, numbers and comments, plus people). It is deterministic and every engine reads the same text.
1,000 items is 371,128 bytes; 20,000 items is 7,557,147 bytes (7.2 MiB).

**Compared against.** `XmlReader` (scan only), `XDocument`, `XmlDocument`, and `System.Xml.XPath` on an
`XmlDocument` navigator. The XPath 1.0 queries run the same text on both engines, and the benchmark setup
fails if the two engines return different results. A node-set result is enumerated on the System.Xml side so
both do the same work. Expressions are compiled once, and compilation is reported on its own.

## Results

All times are means. "x" is XmlZoat relative to the named comparison (above 1 means XmlZoat is slower or
allocates more).

### Parse and build (text into the tree)

| Items | Engine | `net8.0` time | `net8.0` allocated | `net48` time | `net48` allocated |
| --- | --- | ---: | ---: | ---: | ---: |
| 1,000 | `XmlReader` scan only | 1.51 ms | 4 KB | 1.98 ms | 13 KB |
| 1,000 | **XmlZoat `TinyTree`** | **4.79 ms** | **4,853 KB** | **6.73 ms** | **4,972 KB** |
| 1,000 | `XDocument.Parse` | 3.87 ms | 1,408 KB | 3.82 ms | 1,463 KB |
| 1,000 | `XmlDocument.Load` | 2.93 ms | 1,606 KB | 4.42 ms | 1,663 KB |
| 20,000 | `XmlReader` scan only | 30.4 ms | 29 KB | 41.0 ms | 33 KB |
| 20,000 | **XmlZoat `TinyTree`** | **93.2 ms** | **85,594 KB** | **132.4 ms** | **87,702 KB** |
| 20,000 | `XDocument.Parse` | 119.7 ms | 28,190 KB | 121.2 ms | 29,230 KB |
| 20,000 | `XmlDocument.Load` | 186.9 ms | 32,074 KB | 158.8 ms | 33,149 KB |

At 20,000 items XmlZoat parses about 81 MB/s on `net8.0` and 57 MB/s on `net48` (`XmlReader` alone: 249 and
184 MB/s). It is faster than `XDocument` and `XmlDocument` on `net8.0`, slower than `XDocument` on `net8.0`
at 1,000 items, and level with it on `net48` at 20,000 (132 ms against 121 ms, inside the noise). It allocates **3.0x
`XDocument`** and about **11x the size of the source text**.

### XPath evaluation (compiled once, XPath 1.0 text on both engines)

20,000 items, `net8.0` (the `net48` ratios are similar; see the raw numbers below):

| Query | System.Xml.XPath | XmlZoat | x (time) | System.Xml alloc | XmlZoat alloc |
| --- | ---: | ---: | ---: | ---: | ---: |
| `count(//item)` | 16.3 ms | 3.3 ms | **0.20** | 420 B | 800 KB |
| `//item[@id='item500']/name` | 18.3 ms | 7.7 ms | **0.42** | 1,441 KB | 9,875 KB |
| `sum(//item/price)` | 23.0 ms | 20.9 ms | 0.91 | 961 KB | 8,045 KB |
| `count(//item[price > 50 and quantity < 5])` | 24.0 ms | 14.8 ms | 0.62 | 3,695 KB | 10,375 KB |
| `count(//keyword/ancestor::item)` | 19.5 ms | **249.4 ms** | **12.8** | 1,485 KB | 8,525 KB |

At 1,000 items the same ancestor query is 0.79 ms against 0.71 ms (1.1x). Twenty times the data takes
314 times as long, so this step is **quadratic**. The same queries on `net48` rank the same way
(for example 274.6 ms against 30.8 ms for the ancestor query).

XmlZoat also allocates far more than System.Xml on every query: even `count(//item)` allocates 40 bytes per
matching node, which suggests an item object per node, where `docs/design.md` Section 13 promises "no node objects are created until an
item escapes to the caller".

### XPath 2.0 only (XmlZoat, 20,000 items, `net8.0`)

| Expression | Time | Allocated |
| --- | ---: | ---: |
| `string-join(//item[@featured]/name, ',')` | 7.3 ms | 7,054 KB |
| `count(//item[matches(name, '^Item [0-9]*5 ')])` | 14.9 ms | 9,055 KB |
| `max(//item/xs:decimal(price))` | 19.7 ms | 7,700 KB |
| `count(distinct-values(//item/quantity))` | 18.3 ms | 6,452 KB |
| `for $i in //item return xs:decimal($i/price) * xs:integer($i/quantity)` | 32.1 ms | 17,857 KB |

`net48` takes 1.4 to 2.0 times as long as `net8.0` on these.

### XPath compilation

| Engine | `net8.0` time | `net8.0` allocated | `net48` time | `net48` allocated |
| --- | ---: | ---: | ---: | ---: |
| System.Xml.XPath (XPath 1.0 text) | 1.3 us | 2.6 KB | 2.8 us | 2.9 KB |
| XmlZoat (the same text) | 7.7 us (5.8x) | 5.6 KB | 12.2 us (4.4x) | 5.8 KB |
| XmlZoat (XPath 2.0 text) | 9.3 us | 6.6 KB | 24.5 us | 6.9 KB |

### Serialization (XML method, to a string)

| Items | Engine | `net8.0` time | `net8.0` allocated | `net48` time | `net48` allocated |
| --- | --- | ---: | ---: | ---: | ---: |
| 1,000 | `XDocument.Save` via `XmlWriter` | 1.28 ms | 680 KB | 1.57 ms | 684 KB |
| 1,000 | **XmlZoat `Serializer`** | **2.28 ms** | **2,530 KB** | **4.96 ms** | **3,459 KB** |
| 20,000 | `XDocument.Save` via `XmlWriter` | 36.6 ms | about 13,550 KB | 42.6 ms | 13,572 KB |
| 20,000 | **XmlZoat `Serializer`** | **54.2 ms** | **50,955 KB** | **103.1 ms** | **69,628 KB** |

XmlZoat is 1.5x (`net8.0`) and 2.4x (`net48`) slower than the BCL path at 20,000 items and allocates 3.8x and
5.1x as much. The `net8.0` allocation for the BCL path is derived from the reported allocation ratio.

## What the baseline shows

1. **Allocation is the main gap.** XmlZoat allocates 3x to 11x as much as the BCL for parsing, serialization
   and query evaluation. Parse allocation includes large Gen2 collections at
   20,000 items, which points at array growth in the tree builder, and query evaluation appears to allocate an item object per visited node. Neither cause has been profiled yet.
2. **One superlinear step.** `ancestor::` over many context nodes is quadratic. It is the only query that is
   slower than System.Xml by more than 2x.
3. **Descendant scans are already fast**: 5x faster than System.Xml for `count(//item)` and 2.4x for a
   predicate lookup, which is consistent with array-based axes.
4. **Parsing is competitive on `net8.0` and weaker on `net48`.** It loses to `XDocument` on small documents
   (1,000 items) on both runtimes.
5. **Serialization is the weakest area**, which is expected: Phase 1 shipped only the `xml` and `text`
   emitters, and the full serializer is a Phase 4 deliverable.
6. **Compile time is 4x to 9x System.Xml.** It is a one-off cost per expression and matters least.

## Proposed numeric targets

Hardware varies, so targets are ratios against the BCL comparison measured in the same run, plus allocation
bounds. They apply to both `net8.0` and `net48` unless stated. `docs/design.md` Phase 9 holds the project to
them.

| Area | Target |
| --- | --- |
| Parse and build | At least as fast as `XDocument.Parse` at every size on both runtimes; at least 120 MB/s on `net8.0` and 100 MB/s on `net48` at 20,000 items. Allocate at most 5x the source text size (now about 11x). |
| Serialization (XML method) | No slower than `XDocument.Save` through `XmlWriter` on `net8.0`, and within 1.25x on `net48`. Allocate at most 2x the BCL path (now 3.8x to 5.1x). |
| XPath evaluation | No query slower than the compiled System.Xml.XPath equivalent. At least 2x faster for descendant-axis queries (met today on `count(//item)` and the id lookup). |
| Allocation per query | Aggregates (`count`, `sum`, `exists`) allocate no per-node objects: at most 10 KB plus a constant per result item, independent of the number of nodes visited. |
| Scaling | No axis or operator is superlinear: 20x the input must cost at most 25x the time (now 314x for `ancestor::`). |
| Compilation | At most 3x System.Xml.XPath compile time and 2x its allocation, on XPath 1.0 text (now 4.4x to 5.8x and 2.1x). |
| Regression gate | A change must not worsen time by more than 20%, or allocation by more than 10%, against the recorded baseline for the same benchmark and runtime. |

The regression gate is not wired into CI yet. CI still runs the benchmarks once (`--job Dry`) to check they
execute. Shared CI runners are too noisy to gate on the short job, so the gate is a follow-up: a scheduled run on
a fixed runner that compares against the numbers in this file, with the default job.

## Raw results

The BenchmarkDotNet output for this run (`BenchmarkDotNet.Artifacts/results/*-report-github.md`) is not
committed. Re-run the commands above to regenerate it.
