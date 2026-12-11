# Benchmark baseline

The Phase 2 baseline required by `docs/design.md` Section 15 (Phase 2 exit) and Section 13. It records how
XmlZoat performs at the end of Phase 2, what that shows, and the numeric targets later phases are held to.

Treat the **numbers** as a record of one machine on one day, not as a specification: compare ratios, not
absolute times. The **targets** at the end are proposals for the project owner to confirm.

## How it was measured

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
