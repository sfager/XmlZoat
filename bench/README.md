# XmlZoat benchmarks

BenchmarkDotNet suites (docs/design.md Section 13). The Phase 2 baseline and the proposed numeric targets are in [docs/benchmarks.md](../docs/benchmarks.md).

## Running

```
dotnet run -c Release --project bench/XmlZoat.Benchmarks -f net8.0 -- --filter *
dotnet run -c Release --project bench/XmlZoat.Benchmarks -f net8.0 -- --filter * --runtimes net8.0 net48
```

`--job Dry` runs each benchmark once, which is what CI does to check they still run.

## Suites

| Suite | Measures | Compared against | Status |
| --- | --- | --- | --- |
| Core (`AtomicValueBenchmarks`) | Name interning, casting, canonical strings, value comparison | Previous XmlZoat build | Phase 0 |
| XSLT 1.0 workloads (XSLTMark-style) | Transform throughput, allocations | `XslCompiledTransform` | Phase 5b |
| XSLT 2.0 grouping, keys, regex | Feature-specific cost | Previous XmlZoat build | Phase 5 |
| XMark queries Q1–Q20 | XQuery evaluation at several document sizes | Previous XmlZoat build | Phase 4 |
| Parse + build (`ParseBenchmarks`) | MB/s into the compact tree vs `XDocument` | `XmlReader`, `XDocument`, `XmlDocument` | Phase 1 (baseline recorded) |
| XPath (`XPathBenchmarks`, `XPath20Benchmarks`, `XPathCompileBenchmarks`) | Evaluation and compile cost over a generated auction document | `System.Xml.XPath` | Phase 2 (baseline recorded) |
| Validation | MB/s strict validation | `XmlReader` with `XmlSchemaSet` | Phase 7 |
| Serialization (`SerializationBenchmarks`) | MB/s per method | `XmlWriter` | Phase 1 / 4 (XML method baseline recorded) |

## Generated input

`--print-sizes` prints the byte size of the generated documents. `SampleDocument.Generate(items)` is deterministic,
so every engine and every run reads the same text.
