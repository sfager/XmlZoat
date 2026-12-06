# XmlZoat

XmlZoat is a schema-aware .NET XML processing library: XSLT 1.0 and 2.0, XPath 1.0 and 2.0, XQuery 1.0, XInclude 1.0 and XML Schema 1.0/1.1, plus a drop-in replacement for `System.Xml.Xsl.XslCompiledTransform`. XSLT 3.0 and XPath/XQuery 3.x are on the post-v1 roadmap.

**Read `docs/design.md` before any work.** It is the source of truth for scope, architecture, phases and exit criteria. When the design and a W3C specification disagree, the specification wins: stop and flag the conflict rather than guessing.

## How to work

- Work one phase at a time, in the order in `docs/design.md` Section 15. Don't start a phase until the previous phase's exit criteria pass.
- Write or extend the conformance test driver before the feature. A feature is done when its W3C tests pass, not when it compiles.
- Never edit W3C test expectations. Record each intentional deviation in `docs/conformance.md` with the test name and the reason.
- Record each intentional difference from `XslCompiledTransform` in `docs/compatibility.md`.
- One PR per coherent feature slice, with its tests and its `docs/conformance.md` update.
- Cite the spec section (for example `F&O 1.0 §7.5.2`) in the XML doc comment of every built-in function, operator and instruction.

## Build rules

- Target frameworks: `net8.0;netstandard2.0;net462`. Every test project runs on `net8.0` and `net48`.
- C# `LangVersion` latest, `Nullable` enabled, `TreatWarningsAsErrors` in CI.
- PolySharp for language polyfills on older TFMs. No runtime dependencies beyond `System.Memory`, `System.Buffers` and `System.Collections.Immutable`.
- TFM differences live only in `src/XmlZoat.Core/Platform/`. No `#if` blocks anywhere else.
- Public API in the `XmlZoat` namespace tree, with XML doc comments, tracked by `Microsoft.CodeAnalysis.PublicApiAnalyzers`.
- Project references only point down the layers in `docs/design.md` Section 4: Core → Xml → Expressions → Schema and Serialization → XPath, XQuery, Xslt → facade.

## Hard rules for the runtime

- No LINQ, and no `List<Item>` sequences, on hot evaluation paths. Use lazy iterators, pooled frames and cached atomic values.
- A `StackOverflowException` kills the process. Recursive functions and templates go through the trampoline, and every recursion has a depth guard that raises a catchable `XmlZoatDynamicException`.
- No file, network or DTD external-entity access by default. All fetches go through `IResourceResolver`.
- Compiled executables are immutable and thread-safe. Evaluators and transformers are single-threaded.

## Tests

- Unit tests: NUnit, Arrange-Act-Assert.
- Conformance suites are pinned by commit in `tests/suites.json`; known failures live in `tests/expected-failures.txt` with a reason per test.

## Repository

- Remote: https://github.com/sfager/xmlzoat (MIT licence). Day-to-day work branches from `develop`.
