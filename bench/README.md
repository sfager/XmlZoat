# XmlZoat benchmarks

BenchmarkDotNet suites (docs/design.md Section 13). Numeric targets are set after the Phase 2 baseline.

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
| Parse + build | MB/s into the compact tree vs `XDocument` | `XmlReader`, `XDocument` | Phase 1 |
| Validation | MB/s strict validation | `XmlReader` with `XmlSchemaSet` | Phase 7 |
| Serialization | MB/s per method | `XmlWriter` | Phase 1 / 4 |
