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
| XSLT 1.0 workloads (`Xslt10Benchmarks`, `Xslt10CompileBenchmarks`) | Transform, end-to-end and compile cost of XSLTMark-style stylesheets | `System.Xml.Xsl.XslCompiledTransform` | Phase 9 |
| XSLT 2.0 grouping, keys, regex, functions (`Xslt20Benchmarks`) | Feature-specific cost | Previous XmlZoat build | Phase 9 |
| XMark-style queries (`XMarkBenchmarks`) | XQuery evaluation, including joins, at two sizes | Previous XmlZoat build | Phase 9 |
| Parse + build (`ParseBenchmarks`) | MB/s into the compact tree vs `XDocument` | `XmlReader`, `XDocument`, `XmlDocument` | Phase 1 (baseline recorded) |
| XPath (`XPathBenchmarks`, `XPath20Benchmarks`, `XPathCompileBenchmarks`) | Evaluation and compile cost over a generated auction document | `System.Xml.XPath` | Phase 2 (baseline recorded) |
| Validation (`ValidationBenchmarks`) | MB/s strict XSD 1.0 validation | `XmlReader` with `XmlSchemaSet` | Phase 9 |
| Serialization (`SerializationBenchmarks`) | MB/s per method | `XmlWriter` | Phase 1 / 4 (XML method baseline recorded) |

## Generated input

`--print-sizes` prints the byte size of the generated documents. `SampleDocument.Generate(items)` is deterministic,
so every engine and every run reads the same text.
