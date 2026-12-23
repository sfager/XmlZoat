# XmlZoat — Implementation Design Document

Exported on 2026-12-06 from the [XmlZoat design doc](https://claude.ai/artifact/XEscjzNfy6NTXnuGEwDEN3). Make design changes there and re-export, so the two stay in step.

## 1. Purpose and scope

XmlZoat is a single, schema-aware .NET library. Version 1 implements XSLT 1.0 and 2.0, XPath 1.0 and 2.0, XQuery 1.0 and XInclude 1.0, including every optional conformance feature those specifications define, plus a drop-in replacement for `XslCompiledTransform`. XSLT 3.0 and XPath/XQuery 3.0 and 3.1 follow on the roadmap (Section 2). It ships for net8.0 and for .NET Framework via .NET Standard.

One shared XDM data model, type system and expression engine sits under every language. XPath, XQuery, XSLT patterns, XSD 1.1 assertions and XSLT `use-when` all compile through the same front end and run on the same runtime. That sharing is the main lever for both correctness and performance.

### Goals

- Pass the applicable W3C conformance suites (Section 14), with every deviation recorded in `docs/conformance.md`.
- Faster than `XslCompiledTransform` on its own XSLT 1.0 workloads, and competitive with mature XSLT/XQuery engines on XMark-style workloads.
- Thread-safe, immutable compiled artifacts that can be cached and shared across requests (server and Azure Functions use).
- Safe by default: no external resource access, DTD entity limits, recursion guards and cancellation.
- A .NET-idiomatic API with interop for `XmlReader`, `XmlWriter`, `XDocument` and `XmlDocument`.

### Non-goals for v1

- XSLT 3.0, XPath 3.0/3.1 and XQuery 3.0/3.1. These are the roadmap, and v1 must not block them (Section 2, "Designing for 3.x").
- XQuery Update Facility, XQuery Full Text, XQueryX.
- `msxsl:script` and other code-execution extensions.

### How Claude Code should use this document

1. Treat this document as the source of truth. Copy it into the repository as `docs/design.md` and reference it from `CLAUDE.md`.
2. Work one phase at a time (Section 15). Each phase has exit criteria; do not start the next phase until they pass.
3. Write the conformance test driver before the feature. A feature is done when its W3C tests pass, not when it compiles.
4. Never edit W3C test expectations. Record any intentional deviation in `docs/conformance.md` with the test name and reason.
5. Cite the spec section (for example "F&O 3.1 §14.6.3") in XML doc comments on every built-in function and operator.
6. When this document and a specification disagree, the specification wins. Flag the conflict as an open decision.

## 2. Specification conformance matrix

Version 1 is one coherent family of specifications: XSLT 2.0 and XQuery 1.0 both build on XPath 2.0, XDM 1.0 and F&O 1.0. XmlZoat runs five language levels on one engine in v1, and the 3.x family is added later on the same engine.

### Language specifications

| Specification | Version / edition | Conformance level targeted | Optional features (all in scope) |
| --- | --- | --- | --- |
| [XSLT](https://www.w3.org/TR/xslt20/) | 2.0 (2007) | Schema-Aware XSLT Processor | Serialization feature; Backwards Compatibility feature |
| [XSLT](https://www.w3.org/TR/xslt-10/) | 1.0 (1999) | Full, as a true 1.0 mode; also exposed through the `XslCompiledTransform` facade | None defined |
| [XPath](https://www.w3.org/TR/xpath-10/) | 1.0 (1999) | Full, standalone; true 1.0 semantics, not 2.0 compatibility mode | None defined |
| [XPath](https://www.w3.org/TR/xpath20/) | 2.0 (2nd ed., 2010) | Full | Static Typing feature |
| [XQuery](https://www.w3.org/TR/xquery/) | 1.0 (2nd ed., 2010) | Full | Schema Import; Schema Validation; Static Typing; Full Axis; Module; Serialization |
| [XInclude](https://www.w3.org/TR/xinclude/) | 1.0 (2nd ed., 2006) | Full | `xpointer()` scheme; base URI fixup; language fixup; `accept` / `accept-language` |

### Supporting specifications

| Specification | Version | Used by |
| --- | --- | --- |
| XQuery 1.0 and XPath 2.0 Data Model (XDM) | 1.0 | Everything |
| XQuery 1.0 and XPath 2.0 Functions and Operators (F&O) | 1.0 | XPath 2.0, XQuery 1.0, XSLT 2.0 |
| XSLT 2.0 and XQuery 1.0 Serialization | 1.0 | XSLT, XQuery |
| XML Schema (XSD) | 1.0 (2nd ed.) and 1.1 | Schema-aware processing |
| XML | 1.0 (5th ed.); 1.1 (see Section 16) | Parser |
| Namespaces in XML | 1.0 and 1.1 | Parser |
| `xml:id`, XML Base | 1.0 | Parser, XInclude, `fn:base-uri` |
| XPointer Framework, `element()` scheme | 2003 | XInclude |
| RFC 3986 / 3987 | URIs and IRIs | Resolution, `fn:resolve-uri` |

### Roadmap (post-v1)

| Order | Specification | Brings |
| --- | --- | --- |
| 1 | XPath 3.0, XDM 3.0, F&O 3.0 | Function items, inline functions, `!`, `\|\|`, `let`, new functions |
| 2 | XSLT 3.0 (non-streaming) | `xsl:iterate`, `xsl:try`, `xsl:merge`, accumulators, packages, maps; needs XPath 3.0 as a minimum |
| 3 | XPath 3.1, XQuery 3.0/3.1, F&O 3.1, Serialization 3.1 | Maps, arrays, JSON, `json` and `adaptive` output, `group by`, windows, `try/catch` |
| 4 | XSLT 3.0 streaming | Streamability analysis and a streaming evaluator |

Plan XPath 3.1 alongside XSLT 3.0 if possible, so maps and arrays behave the same in both.

### Language-level gating

Every parse carries a `LanguageLevel`. The v1 levels are XPath10, XPath20, XQuery10, Xslt10 and Xslt20. The grammar, static context defaults, function library and type rules are filtered by level, and XPath30, XPath31, XQuery30, XQuery31 and Xslt30 are added later. In v1, 3.0 syntax such as `||`, `!` or `function($x) {...}` is rejected with XPST0003, as the 2.0 specifications require.

### Designing for 3.x

v1 implements only the 2.0 family, but these choices keep the 3.x upgrade additive rather than a rewrite:

- **Item model.** The `Item` hierarchy reserves `FunctionItem`, `MapItem` and `ArrayItem`. v1 never creates them, but iterators, atomisation and type checks must not assume every item is a node or an atomic value.
- **One parser.** A single recursive-descent grammar with a level check at each 3.x production, not a separate 2.0 parser to throw away.
- **Function registry.** Functions are keyed by (QName, arity) with the language levels they belong to, so F&O 3.x functions are registrations, not engine changes.
- **Serializer.** Output methods sit in a registry, so `json` and `adaptive` plug in later.
- **Static Typing feature.** It is very costly and rejects many queries that run correctly under dynamic typing, so it is opt-in and built last.
- **XML 1.1.** `System.Xml.XmlReader` does not support XML 1.1, so it needs the custom parser (Section 6).

## 3. Target frameworks, packaging and solution layout

XmlZoat multi-targets `net8.0;netstandard2.0;net462`. .NET Framework 4.6 cannot consume a netstandard2.0 library (it stops at netstandard1.3), so 4.6.2 is the supported minimum (decided; Section 16, item 1).

| TFM | Why | Notes |
| --- | --- | --- |
| `net8.0` | Primary, fastest build | Span-first code paths, `SearchValues`, vectorised scanning, ICU collation, trimming and AOT annotations |
| `netstandard2.0` | .NET Core 2.x+, Mono, Unity, and Framework via the facade | Polyfilled with `System.Memory`, `System.Buffers`, `System.Collections.Immutable` |
| `net462` | Direct Framework build | Avoids netstandard facade-binding issues on Framework 4.6.2–4.7.1 |

### Build rules

- C# `LangVersion` latest, `Nullable` enabled, `TreatWarningsAsErrors` on in CI.
- Use PolySharp for language polyfills (`init`, `required`, nullable attributes) on older TFMs.
- Isolate TFM differences behind small internal shims in `XmlZoat.Core/Platform/`. No `#if` blocks outside that folder.
- No runtime dependencies beyond the BCL packages above. JSON and regex translation are implemented in-house so behaviour is identical across TFMs.
- Every public type is in the `XmlZoat` namespace tree and carries XML doc comments. The public API is tracked with `Microsoft.CodeAnalysis.PublicApiAnalyzers`.

### Solution layout

```
XmlZoat.sln
src/
  XmlZoat.Core/            XDM, type system, atomic values, node store, name pool, errors
  XmlZoat.Xml/             Parser front end, tree builders, XInclude, resolvers
  XmlZoat.Schema/          XSD 1.0/1.1 model, schema compiler, validator, PSVI
  XmlZoat.Expressions/     Shared XPath/XQuery lexer, parser, static analysis, optimiser, runtime, F&O library
  XmlZoat.XPath/           XPath 1.0 dialect and XPath public API
  XmlZoat.XQuery/          Prolog, modules, XQuery-only expressions, public API
  XmlZoat.Xslt/            Stylesheet compiler, patterns, instructions, public API
  XmlZoat.Serialization/   Serializer methods, character maps, output parameters
  XmlZoat/                 Facade: XmlProcessor entry point and NuGet package
tests/
  XmlZoat.UnitTests/
  XmlZoat.Conformance/     QT3, XSLT, XSD, XInclude and XML suite drivers
bench/
  XmlZoat.Benchmarks/      BenchmarkDotNet suites
tools/
  XmlZoat.Cli/             xmlzoat transform | query | xpath | validate | xinclude
```

The projects are internal layering boundaries. They ship as one `XmlZoat` NuGet package so consumers take one dependency. The package is MIT-licensed and built from github.com/sfager/xmlzoat. Dependencies only point downward in the diagram in Section 4.

## 4. Architecture overview

XmlZoat is six layers, and every language sits on one shared expression engine. That engine compiles XPath, XQuery, XSLT patterns and instructions, `use-when`, and XSD 1.1 assertions, so each optimisation pays off everywhere.

```
┌──────────────────────────────────────────────────────────────────────────┐
│ XmlProcessor facade (XmlZoat package)                                    │
│ Compile once, run many: immutable executables, cheap evaluators          │
└──────────────────────────────────────────────────────────────────────────┘
                                   │ depends on
┌─ Languages ──────────────────────────────────────────────────────────────┐
│ XSLT 1.0 and 2.0 │ XQuery 1.0 │ XPath 1.0 and 2.0 │ XInclude 1.0         │
└──────────────────────────────────────────────────────────────────────────┘
                                   │
┌─ Language services ──────────────────────────────────────────────────────┐
│ XML Schema 1.0 / 1.1 (1.1 assertions run on the engine) │ Serialization 1.0 │
└──────────────────────────────────────────────────────────────────────────┘
                                   │
┌─ Shared expression engine: XPath, XQuery, patterns, use-when, XSD asserts ┐
│ Compiler: lexer, parser, static analysis, optimiser                      │
│ Runtime: pull iterators + push events, F&O 1.0 library, regex, collations│
└──────────────────────────────────────────────────────────────────────────┘
                                   │
┌─ Input ──────────────────────────────────────────────────────────────────┐
│ XML parser (XmlReader adapter, then custom) │ IXdmEventSink pipeline     │
└──────────────────────────────────────────────────────────────────────────┘
                                   │
┌─ Core (XmlZoat.Core) ────────────────────────────────────────────────────┐
│ XDM items │ Type system │ TinyTree node store │ NamePool                 │
└──────────────────────────────────────────────────────────────────────────┘
```

Dependencies only point down. The schema processor sits above the engine because XSD 1.1 assertions are XPath expressions; the engine only needs the type registry from Core to be schema-aware. Project references in Section 3 must match this order: Core → Xml → Expressions → Schema and Serialization → XPath, XQuery, Xslt → facade.

## 5. Data model, type system and node store

XmlZoat implements XDM 1.0 in v1, structured so it extends to XDM 3.1 without rework; the XPath 1.0 model is a view over it. The node store is a compact, array-based tree, because node navigation dominates the cost of every XML language.

### Items and sequences

- `Item` is the abstract base. v1 subclasses are `NodeItem` and `AtomicValue`; `FunctionItem`, `MapItem` and `ArrayItem` are reserved for 3.x.
- A sequence is never a `List<Item>` in hot paths. Use `ISequenceIterator` (pull, lazy) for evaluation and `ItemList` only when a value must be materialised.
- `MemoSequence` wraps an iterator so a variable read more than once is evaluated once and replayed.
- Singleton and empty sequences have dedicated zero-allocation representations.

### Atomic values

All 19 primitive and the full set of derived built-in types from XSD 1.1 are implemented, plus `xs:untypedAtomic`, `xs:anyAtomicType`, `xs:dayTimeDuration`, `xs:yearMonthDuration`, `xs:dateTimeStamp` and `xs:error`.

| XDM type | .NET representation | Notes |
| --- | --- | --- |
| `xs:integer` and subtypes | `long` fast path, `BigInteger` on overflow | Arbitrary precision required by F&O |
| `xs:decimal` | `decimal`; overflow raises FOAR0002 | 28 digits exceeds the spec's 18-digit minimum |
| `xs:double`, `xs:float` | `double`, `float` | Canonical lexical forms per F&O casting rules |
| `xs:string` family | `string` + type code | `xs:anyURI` promotes to string |
| `xs:dateTime` family | Custom `XsDateTime` struct | Optional timezone, years beyond 9999 and negative years; `DateTimeOffset` cannot model these |
| Durations | Custom structs (months + seconds as `decimal`) |  |
| `xs:QName`, `xs:NOTATION` | Interned `NameCode` + prefix |  |
| `xs:base64Binary`, `xs:hexBinary` | `ReadOnlyMemory<byte>` |  |

Common values (true, false, empty string, small integers) are cached singletons.

### Type system

- `TypeRegistry` assigns an `int` code to every built-in and user-defined schema type, so a node's type annotation is one int.
- `ItemType` covers `item()`, node kind tests (including `element(N, T)`, `schema-element(N)`, `document-node(...)`) and atomic types. Function, map and array types are added with 3.x.
- `SequenceType` = `ItemType` + occurrence (`?`, `*`, `+`, exactly one).
- Subtype relations, atomisation, type promotion and casting tables are implemented once in `XmlZoat.Core.Types` and shared by every language.

### Node store (compact tree)

Each document is a `TinyTree`-style struct-of-arrays, built once by `TreeBuilder` and immutable afterwards.

| Array | Content per node |
| --- | --- |
| `byte[] kind` | document, element, text, comment, PI, (whitespace text) |
| `short[] depth` | Depth, for fast ancestor and descendant tests |
| `int[] next` | Next sibling, or the parent if this is the last child |
| `int[] name` | `NameCode` from the shared `NamePool` |
| `int[] alpha`, `int[] beta` | Text offset/length into one `char[]` buffer, or first attribute/namespace index |
| `int[] type` | Schema type annotation code (Section 7) |

Attributes and namespace bindings live in parallel arrays. A `NodeItem` is just `(TinyTree tree, int index)`; document order is `(treeSequence, index)`, so `<<`, `is` and sorting are integer comparisons.

- `NamePool` interns `{uri}local` pairs to ints, process-wide and lock-free for reads.
- Typed values are computed lazily from the string value and annotation, then cached in a sparse side table.
- Adapters expose `XDocument` and `XmlDocument` as `NodeItem`s without copying. They are slower; the API defaults to building a compact tree.
- Temporary trees from XSLT and XQuery constructors use the same builder, so there is one node implementation to optimise.

## 6. Parsing, XInclude and resource resolution

All input flows through one event pipeline: source → parser → optional XInclude → optional validator → tree builder (or serializer). Every stage implements `IXdmEventSink`, so stages compose and the same validator serves input documents and constructed results.

### Parser

- **Phase 1:** wrap `System.Xml.XmlReader` with `DtdProcessing.Parse`, entity-expansion limits and `XmlResolver = null`. It is XML 1.0 conformant and fast enough to start.
- The adapter converts reader events into `IXdmEventSink` calls, interning names into the `NamePool` and copying text directly into the tree's `char[]` buffer.
- It reports attribute types from the DTD (ID, IDREF, IDREFS) so `fn:id`, `fn:idref` and XPointer shorthand pointers work without a schema.
- It honours `xml:id` (with `xs:ID` typing), `xml:base` and `xml:space`.
- Whitespace stripping (`xsl:strip-space`, XQuery boundary space) happens in the builder, not the parser.
- **v1, Phase 10:** a custom span-based parser for XML 1.1, Namespaces 1.1 and higher throughput. It must pass the W3C XML Conformance Test Suite before it replaces the `XmlReader` path.

### XInclude 1.0

XInclude runs as a streaming filter stage, with a tree-level fallback when a pointer needs random access to the target document.

- `parse="xml"` and `parse="text"`, with the `encoding` attribute for text.
- `href` resolution against the in-scope base URI; an empty `href` with `xpointer` addresses the current document.
- XPointer: shorthand (bare name), `element()` scheme, and the optional `xpointer()` scheme implemented on the XPath engine.
- Shorthand pointers match IDs from DTD, `xml:id`, or schema-determined `xs:ID` types when schema-aware.
- `xi:fallback` handling, with resource errors converted to fallback exactly as the spec requires.
- Loop detection keyed on (resolved URI, pointer), raising a fatal error on recursion.
- Base URI fixup and language fixup, each switchable through `XIncludeOptions`.
- `accept` and `accept-language` passed to the resolver as request headers.
- Unparsed entity and notation conflict checks across the merged infoset.

XInclude can run as a parse option, as a standalone API (`processor.XInclude.Process(...)`), and inside `fn:doc` when enabled on the static context.

### Resource resolution

- `IResourceResolver` handles every fetch: documents, stylesheet modules, schema documents, XQuery modules, `unparsed-text`, collections and XInclude targets.
- The default resolver allows nothing outside explicitly allowed base directories or URI prefixes. File and HTTP access are opt-in.
- Async overloads (`ValueTask`) exist on the resolver. The core evaluator stays synchronous, and async entry points pre-fetch where they can.
- `fn:doc` is stable within one execution: the same URI returns the same node, cached in an execution-scoped `DocumentPool`.

## 7. XML Schema processor and schema-aware typing

XmlZoat includes its own XSD 1.0 and 1.1 processor rather than using `System.Xml.Schema`. The BCL validator is XSD 1.0 only, and its PSVI does not expose the type annotations XDM needs.

### Schema model and compiler

- A full component model: element and attribute declarations, simple and complex types, model groups, wildcards, identity constraints, notations, attribute groups, and type alternatives (1.1).
- Schema document assembly: `xs:include`, `xs:import`, `xs:redefine`, and `xs:override` (1.1), with chameleon includes.
- A `SchemaSet` is compiled once, checked against every schema component constraint, then frozen and shared across threads.
- Content models compile to deterministic finite automata. Unique Particle Attribution is enforced in 1.0 mode; 1.1 mode enforces it between elements only and lets a wildcard overlap an element or another wildcard (slice 43).
- `minOccurs`/`maxOccurs` counters are handled with counting automata, not state explosion.
- All facets are implemented, including `xs:assertion` and `xs:explicitTimezone` (1.1). `xs:pattern` uses the XSD regex translator shared with F&O (Section 9).
- XSD 1.1 assertions, conditional type assignment and `xs:assert` compile through the shared XPath 2.0 engine. That reuse is a strong argument for building the expression engine first.
- Built-in schema types are the same objects as XDM atomic types in the `TypeRegistry`.

### Validator

- A streaming `IXdmEventSink` that validates and annotates as events pass.
- Modes: `strict`, `lax`, `skip`, plus `xsi:type`, `xsi:nil`, `xsi:schemaLocation` and `xsi:noNamespaceSchemaLocation` handling (location hints obeyed only when the configuration allows).
- Identity constraints (`xs:key`, `xs:keyref`, `xs:unique`) evaluate the restricted XPath subset with incremental field tables.
- Output is the PSVI subset XDM needs: type annotation code, nilled property, `is-id` / `is-idrefs`, and the typed value.
- Errors carry the XSD constraint code (for example `cvc-complex-type.2.4`) plus line and column.

### Where schema awareness surfaces

| Language | Features |
| --- | --- |
| XSLT 2.0 | `xsl:import-schema`, `validation` and `type` attributes, `default-validation`, `schema-element()` / `schema-attribute()` in patterns, `element(*, T)` matching |
| XQuery 1.0 | `import schema`, `validate {}` (strict, lax, type), schema types in sequence types |
| XPath 2.0 | Typed atomisation, `instance of` and `cast` with user-defined types |

Compile-time schema import feeds static typing: a path like `$order/line/qty` gets the static type `xs:integer*`, which lets the optimiser skip runtime atomisation checks.

## 8. XPath / XQuery compiler

In v1, one compiler handles XPath 2.0 and XQuery 1.0, gated by `LanguageLevel`; the 3.x levels are added to the same compiler later. XPath 1.0 shares the lexer and parser but has its own type-checking and evaluation rules (Section 9). The pipeline is lexer → parser → AST → static analysis → optimiser → executable expression tree.

### Lexer and parser

- Hand-written recursive descent with precedence climbing. No parser generator; the grammar is too context-sensitive.
- The lexer is modal: XQuery direct constructors, nested `(: :)` comments, and keyword-or-name ambiguity (`div`, `if`, `element`) all need parser-driven state.
- Apply the grammar's extra-grammatical constraints (leading `/`, reserved function names) exactly as listed in each spec's appendix A.
- AST nodes record module URI, line and column for error reporting and `fn:trace`.
- The parser produces the same AST for XSLT attribute value templates, patterns and `use-when`.

### Static analysis

1. **Static context build:** namespaces, default element/function namespaces, in-scope schema types, variables, functions, collations, base URI, decimal formats, boundary-space and ordering mode.
2. **Name resolution:** variables bind to frame slot indexes; functions bind by (QName, arity) to built-in, user-defined, external or extension implementations.
3. **Type inference:** every expression gets a static `SequenceType`, cardinality and dependency set (context item, position, last, focus, local variables).
4. **Type checking:** optimistic by default, raising XPTY0004 statically only when an error is certain. Pessimistic checking runs when the Static Typing feature is on.
5. **Special properties:** ordered, no duplicates, peer, subtree. These decide whether a path step needs a document-order sort.

### Optimiser rewrites (initial set)

- Constant folding and pre-evaluation of context-free expressions.
- `//x` to `descendant::x`; `(path)[1]` to first-item early exit; `count(x) = 0` to `empty(x)`.
- Sort and dedup elimination using the special properties.
- Predicate push-down; positional predicate specialisation (`[1]`, `[last()]`, `[position() < n]`).
- Loop-invariant hoisting out of FLWOR and `for-each`.
- Inlining of small non-recursive user functions and let-variables used once.
- FLWOR join detection: an equality `where` across two independent `for` clauses becomes a hash join when types allow.
- General comparison specialisation by static type, avoiding runtime atomisation and promotion checks.
- Tail-call marking for recursive functions and templates.

### Code generation

The output is a tree of `Expression` objects with specialised evaluation methods (Section 9). A later phase may compile hot expressions to IL with `System.Linq.Expressions`, which is available on all TFMs. That is an optimisation, not a separate execution model.

### XQuery-specific front end

- Version declaration and prolog: namespace, default namespace, base-uri, boundary-space, construction, ordering, copy-namespaces, option, variable and function declarations, schema import and module import.
- Library modules and `import module` with location hints through `IResourceResolver`. Module import cycles are an error in XQuery 1.0 (XQST0093).
- FLWOR as XQuery 1.0 defines it: `for`, `let`, `where`, `order by` (with `stable`, `empty least/greatest`, collations).
- `typeswitch`, computed and direct constructors, `validate`, `ordered`/`unordered`, extension expressions (pragmas).

## 9. Runtime, function library and error handling

Evaluation is a hybrid of pull and push: expressions pull lazily through iterators, and constructors and serialization receive pushed events. Every `Expression` implements four entry points and overrides whichever it can do best.

```csharp
abstract class Expression
{
    public abstract ISequenceIterator Iterate(DynamicContext ctx);   // lazy pull
    public virtual Item? EvaluateItem(DynamicContext ctx);          // singleton fast path
    public virtual bool EffectiveBooleanValue(DynamicContext ctx);  // no sequence built
    public virtual void Process(DynamicContext ctx, IXdmEventSink output); // push
}
```

### Dynamic context

- A `DynamicContext` holds the focus (item, position, size), a slot-indexed variable frame (`Item[]` or `ISequence[]`), the current date/time (stable for one execution), implicit timezone, the document pool and the output sink.
- `last()` is computed lazily. A sequence whose size is unknown is only counted when `last()` is used.
- Frames are pooled with `ArrayPool<T>`.

### Recursion safety

A `StackOverflowException` kills a .NET process and cannot be caught. This is a hard requirement, not a nicety:

- Self and mutual tail calls in functions and templates run through a trampoline.
- A configurable depth limit raises a catchable `XmlZoatDynamicException` before the CLR stack is exhausted.
- The API offers `RunOnLargeStack` to execute on a dedicated thread with a larger stack for deeply recursive stylesheets.

### Function library (F&O 1.0 and 3.1)

- Every function and operator in F&O 1.0, filtered by language level, plus the XSLT 2.0 functions (`current-group`, `key`, `format-number`, `format-date`, `unparsed-text`, `system-property` and the rest).
- Functions are registered in a `FunctionLibrary` with signatures and level ranges, so the F&O 3.x functions are added later as registrations.
- Regular expressions: an `XsdRegexTranslator` converts XSD/XPath regex syntax and flags (`s`, `m`, `i`, `x`) to .NET `Regex`. It handles block escapes (`\p{IsBasicLatin}`), character class subtraction, back-references and the rule that a pattern matching the empty string is an error in `replace` and `tokenize`. Compiled regexes are cached.
- Collations: Unicode codepoint (default) plus named collations registered through an `ICollationRegistry`. ICU (net8.0) and NLS (Framework) can sort differently, so any culture-based collation documents its behaviour per platform.
- `format-number`, `format-date/time/dateTime` and `xsl:number`: English first, with a pluggable `INumberingProvider` per language.

### XPath 1.0 dialect

XPath 1.0 has four types (node-set, number, string, boolean) and its own comparison and conversion rules, which differ from XPath 2.0 backwards-compatible mode. The dialect reuses the AST and node store but uses its own type checker and a small set of evaluation nodes. A `System.Xml.XPath` compatibility surface (`XPathNavigator`-style API) is built on it.

### Errors

- Every error carries its spec QName (`err:XPTY0004`), description, module, line and column, and for `fn:error` the user value.
- Exception hierarchy: `XmlZoatException` → `XmlZoatStaticException`, `XmlZoatDynamicException`, `XmlZoatTypeException`, `XmlZoatSerializationException`, `XmlZoatSchemaValidationException`.
- Static errors are collected (not thrown one by one) so tools can report all of them.
- Cancellation: `CancellationToken` checked at loop back-edges and template dispatch. Optional limits on execution time, nodes built and output size.

## 10. XSLT 2.0 and 1.0 engine

The XSLT compiler turns a stylesheet into the same `Expression` tree the XQuery compiler produces, plus a rule-dispatch layer for templates and modes. Instructions are expressions; there is no separate XSLT interpreter.

### Compile pipeline

1. **Load modules:** parse each module into a compact tree, evaluate `use-when` statically, strip whitespace in the stylesheet, resolve `xml:base`, and apply simplified-stylesheet rules.
2. **Assemble:** process `xsl:include` and `xsl:import`, computing import precedence for every declaration.
3. **Declarations:** collect templates, named templates, functions (by QName and arity), global variables and parameters, keys, attribute sets, character maps, decimal formats, output definitions, `xsl:import-schema`, and `xsl:namespace-alias`.
4. **Compile bodies:** each instruction becomes an expression; attribute value templates and XPath expressions go through the shared compiler at `Xslt20` level.
5. **Global analysis:** detect circular global variables, check template and function conflicts, and order global variable evaluation lazily.
6. **Rule tables:** build one `RuleManager` per mode.

### Template dispatch

- Patterns compile to match predicates with a computed default priority.
- Rules are indexed by node kind and by element or attribute `NameCode`. Dispatch looks up the bucket for the node's name, then checks the generic rules, in priority and precedence order.
- Conflict policy is configurable: report the recoverable error, or recover by choosing the last rule (the spec's permitted recovery).
- `xsl:apply-imports`, `xsl:next-match`, tunnel parameters and `#current` / `#default` / `#all` modes are supported.

### Instruction coverage

All XSLT 2.0 instructions and declarations, with these needing the most care:

| Area | Notes |
| --- | --- |
| `xsl:for-each-group` | `group-by`, `group-adjacent`, `group-starting-with`, `group-ending-with`, collations, `current-group()` and `current-grouping-key()` |
| `xsl:analyze-string` | Shared regex translator; `regex-group()` |
| `xsl:key` / `key()` | Index built lazily per (key, document) on first use, then reused |
| `xsl:number` | `level`, `count`, `from`, `value`, `format`, `lang`, `letter-value`, `ordinal`, grouping |
| `xsl:result-document` | Multiple outputs through `IResultDocumentHandler`; output definition merging |
| `xsl:sort` / `xsl:perform-sort` | Stable sort with collations, `data-type`, `case-order` |
| Temporary trees | Built with the shared `TreeBuilder`; `xsl:copy-of` and `xsl:copy` with `copy-namespaces`, `inherit-namespaces`, validation |
| `xsl:message` | `terminate`, routed to `IMessageListener` |
| Formatting | `format-number` with `xsl:decimal-format`, date/time pictures |

### Optional features

- **Schema-aware:** `xsl:import-schema`, `validation="strict|lax|preserve|strip"`, `type=`, `default-validation`, schema types in `as` attributes and patterns.
- **Serialization feature:** `xsl:output` and `xsl:character-map` through Section 11.
- **Backwards Compatibility feature:** `version="1.0"` regions run in XPath 1.0 compatibility mode as XSLT 2.0 §3.8 defines it.
- **Forwards-compatible processing:** `version` greater than 2.0 enables `xsl:fallback` and ignores unknown attributes as specified.

### Extension and compatibility

- Extension functions registered from .NET delegates or attribute-tagged static methods, with XDM-to-CLR type mapping.
- `msxsl:node-set` and the EXSLT common functions are recognised so existing 1.0 stylesheets run unchanged. `msxsl:script` is rejected.

### XSLT 1.0 mode

XSLT 1.0 runs as its own mode on the same stylesheet compiler, not through XSLT 2.0's backwards-compatible processing. Backwards-compatible processing keeps several 2.0 behaviours (stricter type errors, fewer recoverable errors), so 1.0 stylesheets can fail or produce different output.

- Expressions compile with the XPath 1.0 dialect (Section 9): node-sets, `double` numbers and 1.0 conversion rules.
- Only the XSLT 1.0 instruction set and functions are accepted. `version` greater than 1.0 triggers 1.0 forwards-compatible processing.
- The 1.0 recoverable errors use the recovery actions XSLT 1.0 allows; a setting can raise them as errors instead.
- Result tree fragments behave as in 1.0. They become node-sets only through `msxsl:node-set` or `exsl:node-set`.
- Mode selection: `XsltVersionMode.Auto` (default) uses the stylesheet's `version` attribute. `Force10` and `Force20` override it; `Force20` runs 1.0 stylesheets in 2.0 backwards-compatible mode.

### `XslCompiledTransform` drop-in facade

`XmlZoat.Compatibility.XslCompiledTransform` mirrors the public surface of `System.Xml.Xsl.XslCompiledTransform`. Migration is a namespace change: replace `using System.Xml.Xsl;` with `using XmlZoat.Compatibility;`. The BCL class is sealed, so the facade cannot subclass it.

| Area | Compatibility behaviour |
| --- | --- |
| `Load` overloads | `string` URI, `XmlReader`, `IXPathNavigable`, `Type`; with `XsltSettings` and `XmlResolver` |
| `Transform` overloads | Input as URI, `XmlReader` or `IXPathNavigable`; output to `XmlWriter`, `Stream`, `TextWriter` or file; `XsltArgumentList` |
| `XsltArgumentList` | `AddParam`, `AddExtensionObject` (public CLR methods as extension functions), `XsltMessageEncountered` |
| `XsltSettings` | `EnableDocumentFunction` honoured; `EnableScript = true` throws a clear `NotSupportedException` |
| `OutputSettings` | Returns `XmlWriterSettings` derived from `xsl:output`, as the BCL does |
| `msxsl` functions | `node-set`, `string-compare`, `utc`, `namespace-uri`, `local-name`, `number`, `format-date`, `format-time` |
| Exceptions | Throws `System.Xml.Xsl.XsltException` and `XsltCompileException` with line and column, so existing `catch` blocks keep working |
| Stylesheet versions | 1.0 stylesheets run in XSLT 1.0 mode; 2.0 stylesheets also work, which the BCL class cannot do |

- `CompatibilityProfile.Spec` (default) follows the XSLT 1.0 specification. `CompatibilityProfile.MatchBcl` reproduces known `XslCompiledTransform` output quirks, each listed in `docs/compatibility.md`.
- Thread safety matches the BCL: after `Load`, `Transform` may be called concurrently.

## 11. Serialization

The serializer is an `IXdmEventSink` chain: sequence normalisation → character maps → Unicode normalisation → method emitter → encoder. v1 implements Serialization 1.0 (the XSLT 2.0 / XQuery 1.0 edition); methods sit in a registry so the 3.1 `json` and `adaptive` methods plug in later.

| Method | Notes |
| --- | --- |
| `xml` | XML 1.0 and 1.1 output, namespace fixup, `undeclare-prefixes` (1.1) |
| `xhtml` | XHTML 1.0 empty-element and compatibility rules |
| `html` | HTML 4.01 rules: void elements, boolean attributes, URI attribute escaping |
| `text` | String value of the normalised sequence |

All Serialization 1.0 parameters are supported: `byte-order-mark`, `cdata-section-elements`, `doctype-public`, `doctype-system`, `encoding`, `escape-uri-attributes`, `include-content-type`, `indent`, `media-type`, `normalization-form`, `omit-xml-declaration`, `standalone`, `undeclare-prefixes`, `use-character-maps` and `version`.

- Output targets: `Stream`, `TextWriter`, `XmlWriter`, `IBufferWriter<byte>`, or a tree.
- Characters not representable in the chosen encoding are written as character references; in names or comments they raise SERE0008 and similar.
- `normalization-form`: NFC, NFD, NFKC and NFKD use `string.Normalize`. `fully-normalized` needs an in-house check and is scheduled late.
- The emitter writes through pooled UTF-8 buffers and avoids per-node string allocation.

## 12. Public API

The API follows a compile-once, run-many pattern: a configured `XmlProcessor` produces immutable, thread-safe executables, and each run uses a cheap, single-threaded evaluator.

```csharp
var processor = new XmlProcessor(new ProcessorOptions
{
    SchemaAware = true,
    Resolver = new AllowListResolver(baseDirectory),
    XInclude = XIncludeOptions.Default,
});

// Documents
XdmDocument doc = processor.Documents.Load("order.xml");

// XSLT 2.0
XsltExecutable xslt = processor.Xslt.Compile(new Uri("file:///styles/order.xsl"));
xslt.CreateTransformer()
    .WithParameter("region", "EU")
    .Transform(doc, Serializer.ToStream(outputStream));

// XQuery 1.0
XQueryExecutable q = processor.XQuery.Compile("for $l in //line where $l/qty > 10 return $l/@sku");
XdmValue skus = q.CreateEvaluator().WithContextItem(doc).Evaluate();

// XPath at a chosen level (XPath10 or XPath20 in v1)
XPathExecutable xp = processor.XPath.Compile("count(//line)", XPathLevel.XPath20);
long lines = xp.CreateEvaluator().EvaluateSingle(doc).AsInt64();

// Schema validation and XInclude
SchemaSet schemas = processor.Schemas.Compile("order.xsd");
processor.Validate("order.xml", schemas, ValidationMode.Strict);
processor.XInclude.Process("book.xml", Serializer.ToFile("book.merged.xml"));
```

### Design rules

- `*Executable` types are immutable and safe to cache (for example in a `ConcurrentDictionary` or `IMemoryCache`). Evaluators and transformers are not thread-safe and are cheap to create.
- `XdmValue`, `XdmItem`, `XdmNode` and `XdmAtomicValue` are the public value types in v1; `XdmMap`, `XdmArray` and `XdmFunction` arrive with 3.x. CLR conversions are explicit (`AsString()`, `AsDecimal()`).
- Every entry point accepts `CancellationToken`. Async overloads exist for loading and serializing.
- Interop in and out: `XmlReader`, `XmlWriter`, `XDocument`, `XmlDocument`, `XPathNavigator`, `Stream`, `TextReader`.
- Pluggable services: `IResourceResolver`, `ICollectionResolver`, `IResultDocumentHandler`, `IMessageListener`, `ITraceListener`, collation and numbering registries, and extension function libraries.
- Static and dynamic errors are surfaced as `XmlZoatException` subclasses with `ErrorCode` (an `XdmQName`) and `Location`.
- `ProcessorOptions` exposes the spec's implementation-defined choices (recoverable-error policy, Static Typing on/off, XSD 1.0 vs 1.1) as named, documented settings.

## 13. Performance strategy

Performance comes from four places, in order of impact: the compact node store, avoiding work through static analysis, allocation discipline, and fast template dispatch. The Phase 2 baseline and the proposed numeric targets are in [benchmarks.md](benchmarks.md).

### Principles

- **Navigation is integer arithmetic.** Axes iterate over array indexes in the `TinyTree`; no node objects are created until an item escapes to the caller.
- **Do less.** Lazy evaluation, early exit on `[1]` and `exists()`, sort elimination, and `last()` computed only when used.
- **Allocate less.** Struct enumerators on hot paths, `ArrayPool` frames, cached atomic values, `Span<char>` parsing of lexical forms, no LINQ in the runtime.
- **Dispatch fast.** Template rules indexed by name; `xsl:key` and `fn:id` indexes built once per document.
- **Compile once.** Executables are cached by callers; compilation cost is reported separately in benchmarks.
- **Share safely.** Name pool, type registry, schema sets and executables are immutable or lock-free for reads.

### Benchmarks (`bench/XmlZoat.Benchmarks`)

| Suite | Measures | Compared against |
| --- | --- | --- |
| XSLT 1.0 workloads (XSLTMark-style) | Transform throughput, allocations | `XslCompiledTransform` |
| XSLT 2.0 grouping, keys, regex | Feature-specific cost | Previous XmlZoat build |
| XMark queries Q1–Q20 | XQuery evaluation at several document sizes | Previous XmlZoat build; other engines where licensing allows |
| Parse + build | MB/s into the compact tree vs `XDocument` | `XmlReader`, `XDocument` |
| Validation | MB/s strict validation | `XmlReader` with `XmlSchemaSet` (XSD 1.0) |
| Serialization | MB/s per method | `XmlWriter` |

- Use BenchmarkDotNet with `MemoryDiagnoser`, on both `net8.0` and `net48` runtimes.
- CI runs a short benchmark subset on every PR and fails on a regression beyond a set threshold.

## 14. Conformance testing

Conformance is measured by the W3C suites, run by one data-driven harness in `tests/XmlZoat.Conformance`. Pass rates per suite and per feature are published to `docs/conformance.md` by CI on every merge.

| Suite | Covers | Filter |
| --- | --- | --- |
| [QT3 test suite](https://github.com/w3c/qt3tests) | XPath 2.0, XQuery 1.0, F&O 1.0, Serialization 1.0 (3.x later) | `spec` dependency `XP20` and `XQ10` (and `+` variants), excluding tests that need 3.x; `feature` dependencies |
| [XSLT 3.0 test suite](https://github.com/w3c/xslt30-test) | XSLT 2.0 | Tests whose spec dependency includes XSLT 2.0; schema-aware and serialization feature tests included |
| W3C XML Schema test suite | XSD 1.0 and 1.1 | By version and by schema/instance test kind |
| W3C XInclude test suite | XInclude 1.0 | All |
| W3C XML Conformance Test Suite | XML 1.0, 1.1, namespaces | Required before the custom parser ships |
| XPath 1.0 | No official W3C suite | Differential testing against `XPathNavigator`, plus XSLT 1.0 tests from the XSLT suite |

XSLT 1.0 mode is tested with the XSLT suite's 1.0-dependent tests. The `XslCompiledTransform` facade adds a differential suite: a corpus of real-world 1.0 stylesheets is run through both the BCL class and the facade, and the outputs are compared on `net48` and `net8.0`. Each accepted difference is listed in `docs/compatibility.md`.

### Harness rules

- The driver reads each suite's catalog, honours environments, dependencies and alternative expected results (`any-of`, `error` codes, `assert-deep-eq`, `serialization-matches`, and so on).
- Each suite is pinned to a commit in `tests/suites.json`. Updating the pin is its own PR.
- Known failures live in a reviewed `expected-failures.txt` with a reason per test. A newly failing test fails CI; a newly passing one must be removed from the list.
- Tests that depend on implementation-defined behaviour declare XmlZoat's choices to the driver, as the QT3 catalog allows.

### Other testing

- Unit tests per component (NUnit, Arrange-Act-Assert).
- Fuzzing of the XML parser, XPath/XQuery parser and regex translator with SharpFuzz.
- Property tests for casting round trips and document-order invariants.
- Every test project runs on `net8.0` and `net48` in CI (Windows for Framework, Linux for net8.0).

## 15. Phased implementation plan

The build order follows dependencies: data model first, then the expression engine, then the languages on top, with schema awareness added once the engine can run XSD 1.1 assertions. "Exit" means every test in the named filter passes or is listed in `expected-failures.txt` with a reviewed reason.

1. **Phase 0 — Foundations.** Solution and CI on all three TFMs; conformance harness that reads the QT3 and XSLT catalogs (everything fails, but runs); benchmark skeleton; `NamePool`, `TypeRegistry`, atomic values, casting and comparison tables.
   - Exit: harness reports per-suite results; casting unit tests pass on `net8.0` and `net48`.
2. **Phase 1 — Documents.** `TinyTree`, `TreeBuilder`, `XmlReader` adapter, all 13 axes, document order, `xml`/`text` serialization basics.
   - Exit: round-trip tests; axis property tests.
3. **Phase 2 — XPath 2.0.** Lexer and parser with level gating built in; static analysis; runtime; F&O 1.0 library; regex translator; collations.
   - Exit: QT3 `XP20` tests without schema or static typing dependencies. Record the first benchmark baseline and set numeric targets.
4. **Phase 3 — XPath 1.0 dialect** and its `XPathNavigator`-style API.
   - Exit: differential suite agrees with `System.Xml.XPath`, except for documented `System.Xml` bugs.
5. **Phase 4 — XQuery 1.0.** Prolog, modules, constructors, FLWOR, `typeswitch`; full Serialization 1.0.
   - Exit: QT3 `XQ10` without schema or static typing dependencies.
6. **Phase 5 — XSLT 2.0 (basic processor).** Stylesheet compiler, rule dispatch, every instruction, `xsl:result-document`, keys, numbering and formatting, Serialization and Backwards Compatibility features.
   - Exit: XSLT suite tests for XSLT 2.0 without schema-aware dependencies.
7. **Phase 5b — XSLT 1.0 mode and `XslCompiledTransform` facade.** 1.0 instruction set on the XPath 1.0 dialect, 1.0 error recovery, `msxsl` functions, the facade API and the `MatchBcl` profile.
   - Exit: XSLT suite 1.0 tests; differential suite against `XslCompiledTransform` with every difference documented.
8. **Phase 6 — XInclude 1.0**, including the `xpointer()` scheme and fixups.
   - Exit: W3C XInclude suite.
9. **Phase 7 — XML Schema 1.0 and 1.1.** Schema compiler, streaming validator, PSVI annotations.
   - Exit: W3C XSD suite for both versions.
10. **Phase 8 — Schema-aware integration** across XSLT, XQuery and XPath.
    - Exit: schema-aware tests in QT3 and the XSLT suite.
11. **Phase 9 — Performance.** Full optimiser rewrite set, hash joins, IL compilation of hot paths, dispatch tuning.
    - Exit: numeric targets from Phase 2 met on both runtimes, including faster than `XslCompiledTransform` on its own workloads; no conformance regressions.
12. **Phase 10 — Remaining optional features.** Static Typing feature; custom parser with XML 1.1; `fully-normalized` serialization.
    - Exit: QT3 static-typing tests; W3C XML Conformance suite on the new parser.
13. **Phase 11 — v1 release.** Public API review, XML docs, samples, migration guide from `XslCompiledTransform`, fuzzing campaign, NuGet packaging and SourceLink.

After v1, the 3.x roadmap in Section 2 runs as further phases on the same engine: XPath 3.0, then XSLT 3.0, then XPath 3.1 and XQuery 3.x, then XSLT 3.0 streaming.

Within a phase, Claude Code should open one PR per coherent feature slice, each with its tests and its update to `docs/conformance.md`.

## 16. Open decisions

All eight decisions are made; the table records each one and why.

| # | Decision | Recommendation | Needed by |
| --- | --- | --- | --- |
| 1 | Minimum .NET Framework: the brief says 4.6, but netstandard2.0 needs 4.6.1+ and 4.6/4.6.1 are out of support | **Decided:** target `net8.0;netstandard2.0;net462`, so .NET Framework 4.6.2 is the minimum supported version | Resolved |
| 2 | XSLT 2.0 with XPath 3.1, which the XSLT 2.0 spec does not allow | **Resolved:** v1 ships XSLT 2.0 with XPath 2.0 only, so the conflict does not arise | Resolved |
| 3 | XSLT 3.0 instead of, or after, 2.0 | **Decided:** XSLT 3.0 and XPath 3.0 follow v1, per the roadmap in Section 2 | Resolved |
| 4 | Static Typing feature in v1 | **Decided:** included in v1, off by default, built last (Phase 10) | Resolved |
| 5 | XML 1.1 input | **Decided:** build the custom parser in v1 (Phase 10), with XML 1.1 and Namespaces 1.1; the `XmlReader` path is used until it passes the W3C XML Conformance suite | Resolved |
| 6 | `XslCompiledTransform` drop-in facade | **Decided:** in v1, built on a true XSLT 1.0 mode (Section 10) | Resolved |
| 7 | Relationship to the earlier XTransform design (XSLT-only, schema awareness deferred to v2) | **Decided:** XmlZoat is a separate project and does not replace XTransform | Resolved |
| 8 | Name, licence and repository | **Decided:** name and NuGet package ID `XmlZoat` (confirmed available), MIT licence, repository [github.com/sfager/xmlzoat](https://github.com/sfager/xmlzoat) | Resolved |

### References

- [XSLT 2.0](https://www.w3.org/TR/xslt20/) · [XPath 1.0](https://www.w3.org/TR/xpath-10/) · [XPath 2.0](https://www.w3.org/TR/xpath20/) · [XPath 3.1](https://www.w3.org/TR/xpath-31/)
- [XQuery 1.0](https://www.w3.org/TR/xquery/) · [XQuery 3.1](https://www.w3.org/TR/xquery-31/) · [XInclude 1.0](https://www.w3.org/TR/xinclude/)
- [XDM 3.1](https://www.w3.org/TR/xpath-datamodel-31/) · [F&O 3.1](https://www.w3.org/TR/xpath-functions-31/) · [Serialization 3.1](https://www.w3.org/TR/xslt-xquery-serialization-31/)
- [XSD 1.1 Part 1](https://www.w3.org/TR/xmlschema11-1/) · [XSD 1.1 Part 2](https://www.w3.org/TR/xmlschema11-2/)
- [.NET Standard implementation support](https://learn.microsoft.com/dotnet/standard/net-standard)
