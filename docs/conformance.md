# Conformance

Pass rates per W3C suite and per feature, and every intentional deviation from a specification. CI updates the results table on every merge; deviations are added by hand with the change that introduces them (see `docs/design.md` Section 14).

## Results

| Suite | Filter | Passed | Failed | Expected failures | Last run |
| --- | --- | --- | --- | --- | --- |
| QT3 | `XP20` | 15324 | 8 | 8 | 2026-12-29 |
| QT3 | `XQ10` | 21947 | 47 | 47 | 2026-12-31 |
| XSLT test suite | XSLT 2.0 | 6061 | 237 | 237 | 2027-01-02 |
| XSLT test suite | XSLT 1.0 | 1901 | 27 | 27 | 2027-01-02 |
| W3C XML Schema | 1.0 | 39369 | 40 | 40 | 2026-12-29 |
| W3C XML Schema | 1.1 | 41579 | 35 | 35 | 2026-12-29 |
| W3C XInclude | All | 167 | 5 | 5 | 2026-12-27 |
| W3C XML Conformance | 1.0, 1.1 | – | – | – | Not run yet |

## Implementation-defined choices

| Area | Spec and section | XmlZoat's choice |
| --- | --- | --- |
| XSD version for lexical rules | XSD 1.1 Part 2 §3.3.7, §3.3.5; F&O 1.0 §10.1 | XSD 1.1 by default (year 0000 exists and is 1 BCE; `+INF` is valid). XSD 1.0 rules (no year 0000, -0001 is 1 BCE, no `+INF`) are selectable. |
| `xs:decimal` precision | F&O 1.0 §17.1.1 (FOCA0006) | `System.Decimal`: 28–29 significant digits. Longer lexical values are rounded to nearest; FOCA0006 is never raised. Values beyond ±79228162514264337593543950335 raise FOAR0002 (from a string) or FOCA0001 (from a number). |
| `xs:integer` range | XSD 1.1 Part 2 §3.4.13 | Unbounded: `long` fast path, `BigInteger` beyond it. |
| Float/double to `xs:decimal` | F&O 1.0 §17.1.3.3 | The decimal written by the shortest digit string that round-trips the float or double (so `xs:decimal(0.1e0)` is `0.1`), rather than the exact binary value. |
| `xs:double` to `xs:float` | F&O 1.0 §17.1.3.1; XSD 1.1 Part 2 §3.3.6 | Rounded to the nearest float (IEEE round-half-even), as QT3 expects (`fn-floor-float-6`, `CastAs206`). An earlier build truncated the mantissa. |
| Year range of date/time values | F&O 1.0 §17.1.1 (FODT0001) | Years within ±2,147,483,646; outside that, FODT0001. |
| `xs:anyURI` validation | F&O 1.0 §17.1.1 | No lexical check: every string is accepted, as in XSD 1.1. |
| Name characters | XSD 1.1 Part 2 §3.4.4–3.4.6 | XML 1.0 Fifth Edition `NameStartChar`/`NameChar` for `xs:Name`, `xs:NCName`, `xs:NMTOKEN` and derived types, under both XSD versions. |
| Unicode version | F&O 1.0 §1.4; XSLT 2.0 §2.6 | The Unicode tables of the .NET runtime (Unicode 15.0 on `net8.0`; older on .NET Framework). Catalog tests pinned to one Unicode version (QT3 `unicode-version`, XSLT `unicode-version` 6.0 and 9.0) are not applicable. The XSD runs differ: both claim 6.0.0 for the XSD suite (slice 99). |
| Normalization forms | F&O 1.0 §7.4.6 | `fn:normalize-unicode` supports NFC, NFD, NFKC, NFKD and the empty form; `FULLY-NORMALIZED` raises FOCH0003, so QT3 tests that need it are not applicable. |
| Regular-expression extensions | F&O 1.0 §7.6.1 | A hyphen after a range inside a class (`[0-9-.]`) is a literal, as QT3 expects. Case-insensitive matching folds literals and ranges (including the Kelvin and long-s signs) but not `p{..}` escapes. In multi-line mode `^` does not match after a newline that ends the input. |
| Conformance run settings | QT3 and XSLT catalog dependencies | Runs use XSD 1.1, XML 1.0 (tests that need XML 1.1 are not applicable), codepoint collation only, Static Typing off and `on-multiple-match` recovery. Tests that need XSD 1.0, Static Typing, UCA collations, non-English languages or 3.x features are reported as not applicable; `tests/XmlZoat.Conformance/Harness/RunProfile.cs` declares the full list. |
| QT3 adapter for XPath 2.0 | QT3 catalog `environment`, `assert-xml` | The test set file is the static base URI unless the environment sets one; the implicit timezone is UTC; documents and collections are served only from the environment (`source`, `resource`, `collection`). `assert-xml` is checked by `deep-equal` over parsed nodes, with the type annotations of the result removed first (the expected XML has none), not by serializing; serialization assertions (`assert-serialization`, `serialization-matches`) are not run until the serializer is wired in. |
| Document order across trees | XDM 1.0 §2.4 | Stable and implementation-dependent: trees order by creation. Within a tree, an element is followed by its namespace nodes (by binding index, `xml` first), then its attributes, then its children. |
| Expression nesting depth | XPath 2.0 §2 (no limit stated) | The parser accepts 200 levels of nested parentheses, predicates and the like (`ParserOptions.MaxNesting`); the compiler walks at most 1000 levels of AST, so a very long left-nested chain such as 1,000+ operands joined by `or` raises XPST0003 (static) instead of overflowing the stack. Evaluation depth is separately capped by `DynamicContext.MaxDepth` (FOER0000), and a level that finds little stack left raises the same error before the limit (slice 125). |
| Errors found while pre-evaluating | XPath 2.0 §2.3.4 (errors and optimization) | Context-free expressions are pre-evaluated at compile time into constants, but an error raised then is ignored and the expression is left to raise it at run time if it is evaluated, so `if (false) then 1 div 0 else 2` still works. |
| `last()` inside lazily iterated predicates | XPath 2.0 §3.2.2 | The sequence is buffered only when a predicate or path step statically depends on `last()`; every other predicate runs without counting. |
| Rounding of duration scaling | F&O 1.0 §10.6.4, §10.6.6 | A `xs:yearMonthDuration` multiplied or divided by a number is rounded to a whole month with round-half-up (`floor(x + 0.5)`). A `xs:dayTimeDuration` is scaled in `System.Decimal`, so factors with more than 28–29 significant digits lose precision. |
| Arithmetic on `xs:duration` and Gregorian types | XPath 2.0 §B.2 | Not defined by the specification, so `xs:duration`, `xs:gYear` and the like raise XPTY0004 as operands of `+ - * div`. |
| Collation arguments of string functions | F&O 1.0 §7.3, §7.5, §15.1.4 | `compare`, `contains`, `starts-with`, `ends-with`, `substring-before`, `substring-after`, `index-of`, `min`, `max`, `distinct-values` and `deep-equal` all take a collation argument. A collation URI that is not in the registry raises `FOCH0002`; a relative URI resolves against the static base URI. The default collation is the Unicode codepoint collation unless `StaticContext.DefaultCollation` is set, and it also drives the value and general comparison operators. | The registry (`ICollationRegistry`, `CollationRegistry`) holds the codepoint and HTML ASCII case-insensitive collations, and a host adds more with `StandardCollations.ForCulture` or its own `ICollation`. `CollationRegistry.Default` is shared and read-only; use `CollationRegistry.Create()` to add collations. |
| Case conversion | F&O 1.0 §7.4.7, §7.4.8 | `fn:upper-case` and `fn:lower-case` use the .NET invariant-culture simple mapping plus the unconditional one-to-many entries of SpecialCasing.txt that are in `CaseMapping` (`ß` to `SS`, the Latin and Armenian ligatures, `İ` to `i` and U+0307). The Greek iota-subscript expansions (U+1F80–U+1FFC) are not expanded. | The runtime has no full case mapping. |
| Floating-point parsing on .NET Framework | — | `net462` uses the Framework parser, which may differ from correct rounding in the last bit for inputs with more than 17 significant digits. `net8.0` is correctly rounded. |
| `\p{IsBlock}` names | F&O 1.0 §7.6.1; XSD 1.0 Part 2 App. F | The block table is the XSD 1.0 (Unicode 3.1) list. Names outside it, such as `IsEmoticons`, raise `FORX0002` in XPath expressions and XSD 1.0 patterns; XSD 1.1 patterns accept them (§G.4.2.4). | The regular-expression dialect names these blocks and no others. |
| `\p{..}` category data | F&O 1.0 §7.6.1 | Categories come from the .NET runtime's Unicode tables, so very recent code points may differ from Unicode 3.1. This applies to XSD 1.0 validation too, although XSD 1.0 cites Unicode 3.1. | The spec leaves the Unicode version implementation-defined. |
| Regex match timeout | F&O 1.0 §7.6 | A match running over 10 seconds raises `FOER0000`. | Guards against catastrophic backtracking hanging the process. |
| Case-insensitive matching (`i`) | F&O 1.0 §7.6.1 | Case variants come from simple invariant mappings for the Basic Multilingual Plane only; no multi-character folds. | .NET exposes no simple case folding for supplementary characters. |
| Culture collations | F&O 1.0 §7.3.1, §7.5 | A collation made by `StandardCollations.ForCulture` compares with the .NET `CompareInfo` of its culture, so its order depends on the platform: **`net8.0`** uses ICU (on Windows, Linux and macOS) unless `System.Globalization.UseNls` is set; **`net462`** always uses NLS; **`netstandard2.0`** uses whatever the host runtime uses. ICU and NLS order punctuation, symbols and ignorable characters (such as the soft hyphen) differently, so the same collation can sort a list differently on the two. Under `InvariantGlobalization` .NET compares culture collations ordinally, which silently removes the linguistic rules (`IgnoreCase` still folds case). `contains`, `starts-with`, `ends-with` and `substring-*` find the matched length by trying candidate lengths up to four longer than the search string, an approximation, because .NET Framework cannot report the matched length of a culture comparison. Only the codepoint and HTML ASCII case-insensitive collations are built in; UCA collations (`http://www.w3.org/2013/collation/UCA`) are not supported, so QT3 tests that need them are not applicable. | Tests must not rely on one platform's linguistic order. Only the built-in collations and the exact-match behaviour are checked across platforms. |
| Current date and time | F&O 1.0 §15.5.1–§15.5.3 | `current-dateTime`, `current-date` and `current-time` read `DynamicContext.CurrentDateTime` (fixed when the context is created) expressed in the implicit timezone, which defaults to UTC. `current-time` carries the date 1972-12-31 internally. | The spec leaves the clock and the implicit timezone implementation-defined. |
| Year components | F&O 1.0 §10.5.2 | `year-from-*` returns the lexical year, so under XSD 1.0 year 1 BC is `-1`; under XSD 1.1 it is `0`. | Follows the configured XSD version. |
| URI reference validity | F&O 1.0 §8.1 | `resolve-uri` raises `FORG0002` only when the base is not absolute; it does not otherwise validate the characters of either argument. | `xs:anyURI` is accepted leniently throughout XmlZoat, as the spec permits. |
| `fn:trace` output | F&O 1.0 §3.2.1 | Trace output goes to `DynamicContext.TraceHandler`; with no handler it is discarded. | The spec leaves the destination implementation-dependent. |
| `fn:doc` fragments and failures | F&O 1.0 §15.5.4 | A fragment identifier is dropped before the fetch, so `doc('a.xml#x')` is `doc('a.xml')`. A relative URI with no static base URI raises `FODC0002` (QT3 `K2-SeqDocFunc-4`), and a reference that is not a valid URI (`:/`) raises `FODC0005`; a missing, denied or non-well-formed document raises `FODC0002`. `doc-available` returns false for all of these. | The spec leaves fragment handling implementation-defined; a denied fetch is indistinguishable from a missing one on purpose. |
| `fn:collection` | F&O 1.0 §15.5.6 | Collections come from `ICollectionResolver`; with none configured, every collection (including the default) raises `FODC0004`. Duplicate URIs in a collection yield one node. | Collection contents are implementation-defined. |
| `fn:id` and `fn:idref` | F&O 1.0 §15.5.2–§15.5.3 | ID and IDREF values come from `xml:id`, DTD-declared attribute types and schema-assigned element types; `FODC0001` is raised when the tree's root is not a document node. | Follows the spec's use of the `is-id` and `is-idrefs` properties. |

## Deviations

None recorded yet. Use this format:

| Test | Spec and section | What XmlZoat does | Why |
| --- | --- | --- | --- |

## XPath 1.0 differential suite (Phase 3)

XPath 1.0 has no W3C suite (docs/design.md Section 14). `tests/XmlZoat.UnitTests/Differential/XPath10DifferentialTests.cs` runs about 365 expressions through `System.Xml.XPath` and through XmlZoat at `LanguageLevel.XPath10`, grouped by XPath 1.0 section: location paths and axes (§2), expressions (§3), the core function library (§4) and syntax that XPath 2.0 added and 1.0 must reject. It runs on `net8.0` and `net48` in the unit-test job.

Status: Phase 3 exit criteria met. All 6,767 rows pass on `net8.0` and `net48`: the 366 hand-written rows, plus 8 location-path and expression groups added in slice 5 (about 250 more paths and function calls, every pair of 20 operands under 14 binary operators, and 27 conversion and function templates over the same 20 operands). Thirteen rows are accepted differences, where `System.Xml.XPath` departs from the specification; each asserts the specified result and is listed in `docs/compatibility.md`. The slice found two XmlZoat bugs, now fixed: a predicate on a number, string or boolean must be a type error at 1.0 (§3.3), and `substring(s, -INF)` must run to the end of the string (also in 2.0, F&O §7.4.3). The order of the namespace nodes of one element is implementation-dependent (XPath 1.0 §5), so the driver sorts each run of namespace nodes before comparing. Further accepted differences go in `KnownDifferences` in that file, with the reason, and in `docs/compatibility.md`.

### XPath 1.0 public API (Phase 3 slice 4)

`XmlZoat.XPath` has a look-alike of the `System.Xml.XPath` surface: `XPathDocument`, `XPathNavigator`, `XPathExpression`, `XPathNodeIterator`, `XPathNodeType` and `XPathResultType`. `tests/XmlZoat.UnitTests/XPath/XPathNavigatorTests.cs` walks a whole document (every node, attribute and in-scope namespace) with both navigators and requires identical output, and compares the node-sets of eight queries; both run on `net8.0` and `net48`.

## XQuery 1.0 (Phase 4)

Exit criterion: QT3 `XQ10` without schema or static-typing dependencies (`docs/design.md` Section 15). The `XQ10` run uses the same declared features as `XP20` (schema import and validation are declared, so schema tests are applicable and listed as expected failures until Phases 7 and 8), except for two that XQuery 1.0 does not have: `namespace-axis` and `xpath-1.0-compatibility`.

### Slice 1: driver

The XQuery run reuses the XPath adapter (`Qt3XPathEngine(xquery: true)`), which compiles each test at `LanguageLevel.XQuery10`. At the start of Phase 4, 21,994 tests are applicable and 15,860 already pass, because most QT3 tests are shared `XP20+ XQ10+` expressions. The other 6,134 fail in 222 test sets, mostly on the prolog, FLWOR (`let`, `where`, `order by`) and constructors.

`tests/expected-failures.txt` lists those sets by wildcard (`qt3/xq10/<test-set>/*`). Each wildcard is narrowed to exact ids, then removed, by the slice that implements the feature.

| Where | Difference from XPath 2.0 | Spec |
| --- | --- | --- |
| `LanguageLevel.XQuery10` | The `namespace::` axis is a syntax error (XPST0003): the XQuery 1.0 grammar has no namespace axis. | XQuery 1.0 §3.2.1.1, A.1.2 |

### Slice 2: prolog, user functions and prolog variables

`XPathCompiler.CompileModule` compiles an XQuery 1.0 main module: the version declaration, every prolog declaration, user-declared functions and variables, and the query body. The prolog changes a copy of the host's static context (`StaticContext.Clone`), so one static context can compile several queries.

QT3 `XQ10`: 17,536 of 21,994 applicable tests pass (15,860 at the start of Phase 4). The 4,458 failures are in 180 test sets, which `tests/expected-failures.txt` lists by wildcard. What is left needs direct and computed constructors (most of the prolog test sets use them in their query bodies), FLWOR `let`, `where` and `order by`, `typeswitch`, module import and serialization.

| Where | Behaviour | Spec |
| --- | --- | --- |
| Prolog order | Imports, setters and namespace declarations come first, then variables, functions and options; any other order is XPST0003. | XQuery 1.0 §4, A.1.1 |
| Duplicate and reserved declarations | XQST0032, 0033, 0034, 0038, 0039, 0045, 0049, 0055, 0060, 0065–0070 are raised at compile time. | XQuery 1.0 §4.3–4.15 |
| String literals | `&lt;`, `&gt;`, `&amp;`, `&quot;`, `&apos;` and character references are expanded at XQuery 1.0 only; a reference to a character that is not a legal XML character is XQST0090, an unknown entity XPST0003. | XQuery 1.0 §3.1.1 |
| Prolog variables | An initializer sees the variables declared before it and the context item of the query; functions see every prolog variable. All initialized variables are evaluated before the body, in declaration order, so an error in one is raised even if the body never reads it. | XQuery 1.0 §4.12 |
| Variable cycles | A variable that reaches itself through the variables and functions its initializer uses is XQST0054, found at compile time. | XQuery 1.0 §4.12 |
| External variables | A variable the host declared is visible in every function. `declare variable $x external` takes the host's value, converted to the declared type by the function conversion rules; with no host value, reading it is XPDY0002. | XQuery 1.0 §4.12 |
| Declared types | A variable's initializer must already match its declared type (no promotion or atomization): XPTY0004 otherwise. Function arguments and results use the function conversion rules. | XQuery 1.0 §3.8.1, §4.12, §4.15 |
| Imports | `import schema` is XQST0009 and `import module` is XQST0016 until the module slice and Phases 7 and 8; the syntax is parsed, so malformed imports are XPST0003. | XQuery 1.0 §4.13, §4.14 |

**Deviation: recursion.** A user function call runs on the evaluator's stack and counts against the evaluation depth guard (1,000 levels), after which it raises FOER0000, a catchable error. The trampoline and tail-call elimination that `docs/design.md` Section 9 requires for recursive functions are not built yet; they belong to Phase 9 (performance) unless a conformance test needs them earlier.

### Slice 3: FLWOR expressions

At `LanguageLevel.XQuery10`, `for` and `let` start a FLWOR expression (`FlworNode`) with the full XQuery 1.0 form: several `for` and `let` clauses in any order, one `where`, `order by` (`stable`, `ascending`, `descending`, `empty greatest|least`, `collation`) and `return`. `for` takes `as` types and `at` positional variables. `some` and `every` accept `as` types. At XPath 2.0 the `for` expression is unchanged.

QT3 `XQ10`: 18,227 of 21,994 applicable tests pass (17,536 after slice 2). The 3,767 failures are in 147 test sets. The FLWOR sets that remain on the list fail only because their queries use constructors or `typeswitch`, or need a schema (`import schema`, or a source document validated against one).

| Where | Behaviour | Spec |
| --- | --- | --- |
| Tuple stream | The clauses generate tuples by backtracking, lazily when there is no `order by`. A `where` that is false skips the tuple. | XQuery 1.0 §3.8 |
| Declared types | A `for` type must match each item and a `let` type the whole value, without conversion: XPTY0004 otherwise. The positional variable is `xs:integer`. | XQuery 1.0 §3.8.1, §3.8.2 |
| Duplicate variable | A positional variable with the same name as its item variable is XQST0089. | XQuery 1.0 §3.8.1 |
| Order keys | A key is atomized; more than one item is XPTY0004, `xs:untypedAtomic` compares as `xs:string`, and values with no order between them are XPTY0004. Empty and NaN keys are placed by `empty greatest` or `empty least` (the prolog's `declare default order` when the key has none; least if neither is given); `descending` reverses the whole order including that placement. | XQuery 1.0 §3.8.3 |
| Stability | The sort is always stable, so `stable` changes nothing observable. | XQuery 1.0 §3.8.3 |
| Collation | An unknown `collation` URI is XQST0076; a relative one resolves against the static base URI. The default is the prolog's default collation. | XQuery 1.0 §3.8.3 |
| Evaluation order | With `order by`, every tuple's keys and `return` value are computed before the first item is returned, so a `return` error appears even if the consumer reads no items. | XQuery 1.0 §3.8.3 |

### Slice 4: node constructors

Direct and computed constructors for elements, attributes, text, comments, processing instructions and documents (`ConstructorNode`, `ConstructorExpressions.cs`). A constructed node is the root of its own tree: `TreeBuilder` has a fragment mode with no implicit document node, so a constructed element, text, comment or processing instruction has no parent, and a constructed attribute has no owner element. A nested constructor writes its events into its parent's output instead of building a tree to copy.

QT3 `XQ10`: 21,235 of 21,994 applicable tests pass (18,227 after slice 3). The 759 failures are in the test sets that `tests/expected-failures.txt` still lists by wildcard. What is left needs `typeswitch`, `ordered` and `unordered`, pragmas, `validate`, module import (slice 5 and 6), and schema import or a validated source document (Phases 7 and 8).

| Where | Behaviour | Spec |
| --- | --- | --- |
| Content | Atomic values in one enclosed expression are joined with a space, and the values of separate expressions are joined as they are. Nodes are copied with new identity. A document node is replaced by its children. | XQuery 1.0 §3.7.1.3 |
| Attributes | An attribute node after other content is XQTY0024; in a document node's content it is XPTY0004. A duplicate name is XQDY0025 at run time and XQST0040 for the attributes of one direct constructor. | XQuery 1.0 §3.7.1.1, §3.7.1.3 |
| Direct content | Whitespace and `(:` are literal. `{{`, `}}`, the five predefined entities and character references are expanded; a lone `}` or an unknown entity is XPST0003. Boundary whitespace is dropped unless `declare boundary-space preserve` is on, or the run includes a character reference or CDATA section. Line ends are normalized to a newline in content and to a space in attribute values. | XQuery 1.0 §3.7.1, §3.7.1.4 |
| Namespace declarations | `xmlns` and `xmlns:p` attributes are in scope for their own element's name, attributes and content. A value with an enclosed expression is XQST0022, a repeated prefix XQST0071, a prefix bound to the empty string XQST0085, and `xml`/`xmlns` misuse XQST0070. | XQuery 1.0 §3.7.1.2 |
| Namespace fixup | A constructed element's in-scope namespaces are its declarations, the bindings its element and attribute names need, and (with `copy-namespaces preserve`) those of the nodes copied into it. Prolog namespaces are not added. An attribute whose prefix is bound to another namespace, or has none, gets a generated prefix `ns1`, `ns2`, and so on. | XQuery 1.0 §3.7.4 |
| Computed names | A name is an `xs:QName`, or a string that must be a valid QName (XQDY0074) whose prefix is bound in the static context. Other types are XPTY0004. `xmlns` as a prefix or namespace on an element is XQDY0096, and on an attribute XQDY0044. | XQuery 1.0 §3.7.3.1, §3.7.3.2 |
| xml attributes | A constructed `xml:id` has its whitespace normalized; an `xml:space` other than `default` or `preserve` is XQDY0092. | XQuery 1.0 §3.7.3.2 |
| Comments and PIs | `--` or a trailing `-` in a comment is XQDY0072; `?>` in a PI is XQDY0026, an invalid target XQDY0041 and the target `xml` XQDY0064. A computed `text`, `comment` or `document` constructor needs an expression: `{}` is XPST0003 (XQuery 1.0 grammar). | XQuery 1.0 §3.7.3.5, §3.7.3.6 |
| Base URI | A constructed element or document has the static base URI. A constructed attribute, text, comment or processing instruction has none. A constructed document has no document URI. | XQuery 1.0 §3.7 |
| Identity | Constructors are marked non-deterministic, so they are never constant-folded or hoisted: `<a/> is <a/>` is false. | XQuery 1.0 §3.7 |

**Deviations.**

| Test or area | Reason |
| --- | --- |
| `declare copy-namespaces ... no-inherit` | The tree stores a child's namespaces by inheriting from its parent, so a copy cannot stop inheriting the namespaces of its new parent. `no-inherit` behaves as `inherit`. Tests affected: `prod-CopyNamespacesDecl/copynamespace-17`, `-18`, `-21`, `-22`, `K2-CopyNamespacesProlog-9`, `fn-in-scope-prefixes/K2-InScopePrefixesFunc-25`. |
| `text { "" }` | The builder drops an empty text node, so a computed text constructor whose content is the empty string returns the empty sequence instead of a zero-length text node. |
| XQTY0086 | Detecting a copy of a typed node under `construction preserve` needs schema types; it arrives with Phases 7 and 8. |

### Slice 5: typeswitch, ordering mode, pragmas and validate

`typeswitch` (`TypeswitchNode`), `ordered { }` and `unordered { }`, extension expressions `(# QName content #) { expr }` (`ExtensionNode`), and `validate [strict|lax] { }` (`ValidateNode`). The harness now evaluates a `<param select>` as XQuery when running the XQuery profile, because several QT3 params use `let`.

QT3 `XQ10`: 21,390 of 21,994 applicable tests pass (21,235 after slice 4). The 604 failures are in 48 test sets that `tests/expected-failures.txt` still lists by wildcard. What is left is module import (slice 6), serialization (slice 7), schema import or a validated source document (Phases 7 and 8), and a few functions and edge cases listed in the earlier slices.

| Where | Behaviour | Spec |
| --- | --- | --- |
| typeswitch | The operand is evaluated once. The first `case` whose sequence type the whole value matches is chosen, otherwise `default`. A `case` or `default` variable is bound to the whole operand value and is in scope only in that clause's `return`. A `typeswitch` without a `case` is XPST0003. | XQuery 1.0 §3.12.1 |
| ordered, unordered | Both evaluate their operand unchanged. Evaluation here is always in order, which is a valid choice for `unordered`, and `declare ordering` has no further effect. | XQuery 1.0 §3.13.1 (Ordered and Unordered Expressions) |
| Extension expressions | No pragma is recognized, so each is ignored and the enclosed expression is evaluated. A pragma name without a prefix is XPST0081, an unbound prefix XPST0081, and no enclosed expression XQST0079. | XQuery 1.0 §3.13 |
| validate | The operand must be exactly one element or document node, otherwise XQTY0030. With no schema, `validate strict` on any such node is XQDY0084 (no top-level declaration), and `validate lax` returns a copy that has new identity and keeps its type annotations unchanged. | XQuery 1.0 §3.14 |

**Deviations.**

| Test or area | Reason |
| --- | --- |
| Validation against a schema | `validate` has no schema to use until Phases 7 and 8, so the `prod-ValidateExpr` tests that import a schema stay on the wildcard list. `validate-as-107` (a default `validate` of an element that carries `xsi:type`) and `validateexpr-34` (XQDY0027 from `xsi:type='xs:integer'` on an element) also fail for this reason, because `xsi:type` is a schema feature. |

### Slice 6: library modules and module import

`module namespace p = "uri";` library modules and `import module namespace p = "uri" at "hint", ...;` (`ModuleNode.IsLibrary`, `XQueryModuleCompiler.cs`, `ModuleResolution.cs`). The harness serves the `<module uri file>` elements of a test case through `IModuleResolver`.

QT3 `XQ10`: 21,472 of 21,994 applicable tests pass (21,390 after slice 5). The 522 failures are in 48 test sets that `tests/expected-failures.txt` still lists by wildcard. All module import tests that do not also import a schema pass. What is left is schema import (about 280 tests), serialization (slice 7), and the known gaps in the earlier slices.

| Where | Behaviour | Spec |
| --- | --- | --- |
| Finding a module | The host gives `StaticContext.ModuleResolver`, or, if it has none, each location hint is read through `IResourceResolver` (resolved against the static base URI), so nothing is fetched unless the host allows it. No module found is XQST0059, and so is a module with another target namespace than the import's. An empty import namespace is XQST0088. | XQuery 1.0 §4.12 |
| Static context of a module | Each library module is compiled in a copy of the host's static context, so it does not see the importer's namespaces, functions, variables or base URI. `fn:static-base-uri()` is the base URI of the module the call is in. | XQuery 1.0 §4.1, §4.2 |
| What an import brings in | The functions and variables the imported module declares itself, and nothing it imports. The prefix of the import is bound in the importer. Two imports of one namespace are XQST0047; the same function (XQST0034) or variable (XQST0049) declared by two imported modules, or by an imported module and the importer, is an error. | XQuery 1.0 §4.12 |
| Library declarations | A function or variable outside the target namespace is XQST0048. A library module has no query body, and evaluating one as a main module is XPST0003. | XQuery 1.0 §4.2 |
| Cycles | Modules may import each other. A module that is imported twice, or in a cycle, is loaded once. A variable initializer that reaches a declaration of a module that imports the variable's own module is XQST0093. | XQuery 1.0 §4.12 |
| URI literals | A URI literal in a prolog is trimmed and its inner white space collapsed, as for `xs:anyURI`. The version and encoding declarations are not. | XQuery 1.0 §3.1.1 |

All modules of one query share a single list of prolog variables, so a global's index is the same in every module; each variable remembers its module and is visible only there and in modules that import it.

### Slice 7: Serialization 1.0

The serializer in `XmlZoat.Serialization` now covers the output methods `xml`, `xhtml`, `html` and `text` and every Serialization 1.0 parameter except those listed as deviations. An XQuery module's `declare option output:...` declarations are kept in `CompiledExpression.Options`, and the harness serializes the result for the serialization assertions (`serialization-matches`, `assert-serialization` and `assert-serialization-error`) and takes a serialization error as the test's outcome.

QT3 `XQ10`: 21,483 of 21,994 applicable tests pass (21,472 after slice 6). The 511 failures are in 47 test sets that `tests/expected-failures.txt` still lists by wildcard. The `method-xml` set passes in full. Most serialization tests in QT3 are for XQuery 3.0 and later, so they are not applicable to this run; the unit tests in `SerializerParameterTests` cover the rest of the methods and parameters.

| Where | Behaviour | Spec |
| --- | --- | --- |
| Sequence normalization | An empty sequence writes nothing. Adjacent atomic values become one text node with a space between them. A document node is replaced by its children. An attribute or namespace node anywhere in the sequence is SENR0001, before anything is written. | Serialization 1.0 §2 |
| Parameters | `SerializationOptions.FromParameters` checks each value: SEPM0016 for an invalid value or unknown method, SESU0007 for an unsupported encoding, SESU0011 for `fully-normalized`, SEPM0010 for `undeclare-prefixes` without version 1.1. | Serialization 1.0 §3 |
| xml | XML declaration (`version`, `encoding`, `standalone`), `doctype-system` and `doctype-public`, namespace fixup, `cdata-section-elements` (a `]]>` or a character the encoding cannot hold ends the section), `indent`. `standalone` or `doctype-system` with other than one root element and no top-level text is SEPM0004, and SEPM0009 if the declaration is also omitted. | Serialization 1.0 §6 |
| Escaping | `&`, `<`, `>` in text; also `"`, tab and newline in attributes; carriage return, `U+0085`, `U+2028` and the characters `U+007F` to `U+009F` as references. A character the encoding cannot hold is a reference in content and attributes, and SERE0008 in a comment, processing instruction, name or the text method. A control character below `U+0020` is SERE0006 in XML 1.0. | Serialization 1.0 §6 |
| html | No XML declaration, void elements with no end tag, boolean attributes written minimized, `<script>` and `<style>` not escaped, `&` before `{` in an attribute left alone, URI attributes percent-encoded as UTF-8 (`escape-uri-attributes`), processing instructions ending in `>`, the `<meta>` content type added to `<head>` (`include-content-type`, `media-type`), namespaces ignored. | Serialization 1.0 §7 |
| xhtml | The XML rules, with `<br />` for the HTML void elements and `<p></p>` for other empty XHTML elements, for elements in the XHTML namespace only. | Serialization 1.0 §7 |
| text | The string value of the text nodes, nothing escaped. | Serialization 1.0 §8 |
| Other parameters | `normalization-form` NFC, NFD, NFKC and NFKD through `string.Normalize` (with the shim that accepts noncharacters), `byte-order-mark`, `encoding` for a stream, and a character map when the host supplies one. | Serialization 1.0 §3 |

**Deviations.**

| Test or area | Reason |
| --- | --- |
| `indent` | Whitespace is added before a node only when its parent has had no text so far. After text in an element, its later children are not indented, so mixed content is written as it is. The specification leaves the choice to the serializer. |
| `undeclare-prefixes` | The parameter is accepted and checked, but the emitter does not write `xmlns:p=""` for a prefix that the parent binds and the child does not redeclare, because the event stream carries only declarations, not the inherited bindings. XML 1.1 output of a default namespace undeclaration (`xmlns=""`) does work. |
| `use-character-maps` | `XmlZoat.Serialization` applies a character map, but there is no XQuery syntax for one, so only XSLT will supply it (Phase 5). |
| `fully-normalized` | Raises SESU0011. It is scheduled for Phase 10 (design.md Section 15). |
| XML 1.1 serialization | The `version="1.1"` declaration and the reference form of control characters are written, but no QT3 `XQ10` test run with XML 1.1 is in the profile, so they are covered by unit tests only. |

### Slice 8: public XQuery API

`XmlZoat.XQuery` has its public API: `XQueryExecutable.Compile(query, XQueryOptions?)` returns an immutable executable, and `CreateEvaluator()` returns a single-threaded `XQueryEvaluator` with `WithContextItem`, `WithVariable`, `Evaluate` (an `XdmValue`) and `Serialize`/`SerializeToString` (Serialization 1.0). `XQueryOptions` holds the base URI, predeclared namespaces, the external variables the host will supply, a module resolver (`IXQueryModuleResolver`), and the resource and collection resolvers. The public value types `XdmValue`, `XdmItem`, `XdmAtomicValue`, `XdmNode` and `XdmNodeKind` are in `XmlZoat.Core`, so XSLT can share them, and `XdmDocument` in `XmlZoat.Xml` loads a document into an `XdmNode`.

There is no change to the QT3 results: `XQ10` stays at 21,483 of 21,994 applicable tests. The 18 tests in `XQueryApiTests` cover the API.

| Where | Behaviour |
| --- | --- |
| Static and dynamic errors | Compile raises `XmlZoatStaticException`; `Evaluate` raises `XmlZoatDynamicException`; serialization raises `XmlZoatSerializationException`. |
| External variables | A variable must be listed in `XQueryOptions.ExternalVariables` to be suppliable. If the prolog declares it `external` and the evaluator is given no value, `Evaluate` raises XPDY0002. |
| Serialization parameters | The `declare option output:...` declarations of the query, replaced by the dictionary passed to `Serialize`, validated before the query runs (SEPM0016 and the other codes of slice 7). |
| Cancellation | `Evaluate` and `Serialize` take a `CancellationToken` and raise `OperationCanceledException`. |

**Deviations from design.md Section 12.** The `XmlProcessor` facade (`processor.XQuery.Compile`, `processor.Documents.Load`) does not exist yet, so `XQueryExecutable.Compile` and `XdmDocument.Load` stand alone; the facade will call them. `XdmNode` has no `BaseUri`, no namespace nodes and no `XmlReader` or `XDocument` interop yet, and `XdmValue` has no `AsInt64()` shortcut for a single item. These arrive with the facade.

### Phase 4 close-out

`XQ10` now passes 21,505 of 21,994 applicable QT3 tests. The 489 failures that remain are listed by exact id in `tests/expected-failures.txt`, and the per-set wildcards are gone. Of those, 423 need a schema (import, validation, or a schema-typed source document) and are the work of Phases 7 and 8. XP20 is unchanged.

Fixed in this slice:

| Area | Change |
| --- | --- |
| Leading lone slash | In XQuery a `<` after `/` always starts a direct constructor, so `/ < 5` and `/<a` are XPST0003 (`xgc:leading-lone-slash`); `/<a/>` is a step. |
| Character references | A reference too large for a code point, such as `&#xFF000000F6;`, is XQST0090 instead of XPST0003. |
| `xml:id` | A constructed `xml:id` attribute is an ID for `fn:id` and `fn:idref`, with its value whitespace-trimmed. |
| Computed attributes | A name in the XML namespace takes the `xml` prefix whatever prefix it was built with, instead of raising XQDY0044. |
| `declare copy-namespaces no-inherit` | A copied element no longer gains the namespaces in scope on its new parent. They are hidden with empty-URI bindings, which the serializer leaves out because XML 1.0 cannot undeclare a prefix. Prefixes the copy's own names use stay bound. |

**Deviations (the 72 non-schema failures).**

| Test or area | Reason |
| --- | --- |
| In-scope namespaces of a constructed element (`K2-InScopePrefixesFunc-18`, `-25`, `cbcl-directconelem-001`, `-002`, `K2-NameTest-30`, `-31`, `K2-DirectConOther-66`) | These tests expect a constructed element to hold only the namespaces its own declarations and names need. The engine also puts the statically declared namespaces in scope. |
| `XQTY0086` (`XQTY0086_1` to `_3`, `Constr-cont-nsmode-7`, `-8`, `-10`) | The tests copy a QName-typed node from a schema-typed source, so they need Phase 7 and 8. |
| `fn:generate-id`, `fn:element-with-id` (13 tests) | These are XQuery 3.0 functions. The tests with the dependency `XQ10+` apply to XQuery 3.0 too, and the XP20 and XQ10 tests of the same name expect XPST0017, which is what the engine raises. |
| `text {''}` (`Constr-text-count-1`) | A zero-length text node is not built; the tree builder drops empty text. |
| External variables (`extvardeclwithouttype-24`, `extvardeclwithtype-24`, `extvardeclwithtype-19`) | The harness does not resolve a prefix on a `<param name>`, and an external value is not converted to the declared type. |
| `string-length`, `normalize-space`, `string` (`-22`, `-23`, `-24`) | These tests use a schema-typed or list-typed source; see the schema entries. |
| Numeric overflow ordering (`ForExprType009`, `orderBy29`, `orderBy52`, `op-numeric-add-2` to `-5`) | Large `xs:integer` and float values that the schema-typed sources produce; see the schema entries. |
| XML 1.1 and XML edition tests (`line-ending-Q002`, `-Q003`, `-Q007`) | The XQuery parser does not apply XML 1.1 line-ending rules to a query. |
| XQuery 3.0 syntax (`group by`, `!`, one-argument `string-join`) | Not in XQuery 1.0. |

Phase 4 exit criterion: QT3 `XQ10` passes except for the tests that depend on a schema or on static typing, and the other failures are recorded above.

## XSLT 2.0 (Phase 5)

The XSLT 2.0 failures are listed by exact id in `tests/expected-failures.txt`. Tests that need a feature a later slice builds report "Not implemented", not a made-up error code, so they cannot pass by accident.

### Slice 1: foundation

`XsltExecutable.Compile` (text) and `XsltExecutable.Load` (an absolute URI through `XsltOptions.Resolver`) compile a stylesheet; `CreateTransformer()` gives a single-threaded `XsltTransformer` with `WithInitialMode`, `WithInitialTemplate`, `Transform` (the principal result as a document node) and `TransformToString`. XSLT 2.0 passes 1,108 of 6,298 applicable tests; the rest wait for later slices.

| Area | Behaviour |
| --- | --- |
| Modules | The loader strips whitespace-only text (except in `xsl:text` and under `xml:space="preserve"`), drops comments and processing instructions, honours `xml:base`, evaluates `use-when`, and turns a simplified stylesheet into `xsl:stylesheet` with a template matching `/`. `xsl:include` and `xsl:import` resolve through the resolver, with cycles XTSE0180 and a late `xsl:import` XTSE0200. |
| Import precedence | Imported modules get lower precedence than the importing module; included declarations share the including module's precedence. |
| Patterns | A match pattern is parsed as XPath and checked against the pattern grammar (XTSE0340). A node matches if the pattern, evaluated with some ancestor-or-self as the context item, selects it; a single child or attribute step is decided from the node alone. Default priorities follow §6.4, and a union splits into alternatives that each have their own priority. |
| Template rules | A mode's rules are ordered by import precedence, then priority, then position (later wins, the recovery §6.4 allows). The built-in rules of §6.6 apply when no rule matches. `mode="#all"` and several modes per template work. |
| Instructions | Literal result elements (with attribute value templates, namespace copying and `exclude-result-prefixes`), `xsl:text`, `xsl:value-of` (with `separator`) and `xsl:apply-templates` (`select` and `mode`). |
| Static errors | XTSE0010, 0120, 0130, 0150, 0165, 0180, 0200, 0340, 0350, 0370, 0500, 0530, 0550, 0660, 0808. |

**Deviations and limits.**

| Area | Reason |
| --- | --- |
| `xsl:output` | The declaration is accepted but not used yet, so the result is serialized with the default XML parameters. Slice 6 applies it. |
| Everything else in the instruction set | Raises "not implemented" in the harness: `xsl:param`, `xsl:variable`, `xsl:sort`, `xsl:with-param`, `mode="#current"`, and `disable-output-escaping`, among others, arrive in slices 2 to 6. |
| `use-when` | Evaluated with the standard function library only. `system-property`, `element-available` and the other static functions arrive with slice 4. |
| Initial parameters, packages, `xsl:initial-function` | The harness skips tests that use them. |

### Slice 2: variables, parameters and the core instructions

XSLT 2.0 passes 2,803 of 6,298 applicable tests (slice 1: 1,108). The tests that remain need a later slice (`xsl:key`, `xsl:number`, `xsl:function`, grouping, `xsl:result-document`, output parameters, `xsl:import-schema`, packages), the functions that slice 4 adds, or backwards-compatible mode (slice 7).

| Area | Behaviour |
| --- | --- |
| Variables | `xsl:variable` in a sequence constructor binds a frame slot for the instructions that follow it. A variable with content and no `as` is a temporary tree (a document node); with `as` it is the sequence converted by the function conversion rules (XTTE0570). Global variables and parameters are declared before any expression compiles, so they can refer to each other in any order, are evaluated on first use, and a dependency cycle is XTDE0640. A declaration of lower import precedence is hidden (XTSE0630 when two have the same precedence). |
| Parameters | Template parameters (`as`, `required`, defaults that see earlier parameters), `xsl:with-param` on `xsl:call-template` and `xsl:apply-templates`, and global parameters supplied through `XsltTransformer.WithParameter`. `xsl:call-template` is checked statically: XTSE0650, XTSE0680, XTSE0690. A required parameter that is not supplied is XTDE0700; an initial template with one is XTDE0060. |
| Flow control | `xsl:if`, `xsl:choose`, `xsl:for-each`, `xsl:sort` (several keys, `order`, `data-type`, `collation`, stable) on `xsl:for-each` and `xsl:apply-templates`. |
| Constructors | `xsl:sequence`, `xsl:copy` (shallow, `copy-namespaces`), `xsl:copy-of` (deep, `copy-namespaces`), `xsl:element`, `xsl:attribute` (`separator`), `xsl:comment`, `xsl:processing-instruction`, `xsl:namespace`, `xsl:document`, `xsl:message` (`XsltTransformer.WithMessageHandler`, `terminate`). A repeated attribute replaces the earlier one (§5.7.1) and one added after other content is XTDE0410; both differ from XQuery and are selected by `ConstructionSettings.XsltAttributes`. |
| Static checks | An attribute an XSLT element cannot have is XTSE0090 and an unknown `xsl:` attribute on a literal result element is XTSE0805 (skipped under forwards-compatible processing); a name in a reserved namespace is XTSE0080; a circular `xsl:import` is XTSE0210 and a circular `xsl:include` XTSE0180; text children of `xsl:choose`, `xsl:apply-templates` and the other elements that hold no text are ignored even under `xml:space="preserve"`, and so is whitespace before `xsl:param` and `xsl:sort`. |

**Deviations and limits.**

| Test or area | Reason |
| --- | --- |
| `construct-node-018` to `020`, `match-249`, `match-251`, `message-0304` | An `xsl:value-of` or `xsl:text` that produces the empty string should give a zero-length text node (§11.4.2, §11.4.1). The tree model has no empty text nodes, so the instruction gives the empty sequence, and a variable declared `as="text()"` raises XTTE0570. The same limit is recorded for XQuery `text {''}`. |
| `xsl:sort` `lang` and `case-order` | Accepted and ignored; strings compare by the codepoint collation unless `collation` names another. Tests that depend on a language collation fail. |
| `inherit-namespaces="no"`, `type`, `validation="strict"` and `"lax"`, `xsl:namespace` that is not inside an element | Raise "not implemented" in the harness; the schema phases and later slices build them. |
| Deep recursion | `xsl:call-template` and `xsl:apply-templates` recurse on the .NET stack and stop at the 1,000-level depth guard (FOER0000), so `call-template-1002` fails. Slice 4 adds tail calls for `xsl:function` only. |
| Documents with DTD entity declarations (`copy-1201`, `copy-1202`, `docbook-002`, `whitespace-011`) | The source parser does not read the internal DTD subset; these tests fail with FODC0002. |

### Slice 3: modes, tunnel parameters, next-match, apply-imports, whitespace and attribute sets

XSLT 2.0 passes 3,144 of 6,298 applicable tests (slice 2: 2,803), with no test that passed before failing now. XP20 and XQ10 are unchanged.

| Area | Behaviour |
| --- | --- |
| Invocation state | Each template body runs with a `TemplateState` (kept in `DynamicContext.Host`, reset for global variables): the current template rule, the rule set of the current mode, and the tunnel parameters. `xsl:call-template` keeps the caller's rule and mode, and `xsl:for-each` sets the current rule to null while its body runs, so `xsl:next-match` and `xsl:apply-imports` there are XTDE0560. |
| Modes | `mode="#current"` on `xsl:apply-templates` uses the current mode; outside any rule it is the default mode. `mode="#all"` on a template adds the rule to every mode. A mode no template declares has no rules, and the run never changes the mode table, so executables stay immutable. |
| Tunnel parameters | `xsl:param` and `xsl:with-param` take `tunnel`. A call passes on the caller's tunnel parameters plus its own `tunnel="yes"` ones; a tunnel parameter and an ordinary one with the same name are separate (XTSE0670 only for two of the same kind). A required tunnel parameter that is not passed is XTDE0700. The built-in rules pass the ordinary parameters of the call they handle, and the tunnel ones, on to the children. |
| `xsl:next-match`, `xsl:apply-imports` | `xsl:next-match` selects the best matching rule ranked below the current one in the current mode; the alternatives of a union pattern are one rule when the template has a `priority` attribute (so it is not reached again), and separate rules, each with its own default priority, when it has none. `xsl:apply-imports` considers only rules from modules the current rule's module imports (`XslElement.ImportFloor`). With nothing found, the built-in rule runs. Both take `xsl:with-param`, keep the focus, and are XTDE0560 with no current rule. |
| Rule order | Higher import precedence, then higher priority, then later in the stylesheet, then the order the rules were made. The default priority of `/` is -0.5 and of `document-node(element(N))` is that of the element test (§6.4, as the tests require). |
| Whitespace | `xsl:strip-space` and `xsl:preserve-space` take name tests (`*`, `p:*`, `*:n`, QName, and an unprefixed name in `xpath-default-namespace`) with the priorities -0.5, -0.25 and 0; the best rule by import precedence, priority, then position decides. The source document (the transformer's input, and the tree it belongs to) is copied with the stripped whitespace-only text nodes removed; the nearest `xml:space="preserve"` on the parent or an ancestor keeps them. An empty `elements` is allowed. |
| Attribute sets | `xsl:attribute-set`, and `use-attribute-sets` on `xsl:element`, `xsl:copy` (elements only) and `xsl:use-attribute-sets` on a literal result element. Declarations with one name are merged by import precedence and position; used sets come first, and an attribute the instruction makes itself replaces one from a set. The attributes are evaluated with the focus of the instruction that uses the set and see global variables only. XTSE0710 for an unknown set and XTSE0720 for a cycle. |
| Simple content | The text nodes in the content of `xsl:attribute`, `xsl:value-of`, `xsl:comment`, `xsl:processing-instruction` and `xsl:namespace` are merged before the string is built, so the separator is not placed between them (§5.7.2). |
| Static checks | An XSLT element with an attribute in the XSLT namespace is XTSE0090. A comment or processing instruction inside a stylesheet text run is removed before whitespace is stripped, so `a<!--c--> ` is one text node. |

**Deviations and limits.**

| Test or area | Reason |
| --- | --- |
| `attribute-set-1508`, `-1509` | The expected result has whitespace-only text between elements that neither the stylesheet nor the source document in the catalog produces (the environment's source has no whitespace). The processor output is what the stylesheet specifies. |
| `attribute-set-1814` | `static-base-uri()` in an attribute set should see the `xml:base` of its declaration. Expressions get the base URI of the executable, not of the declaring element. |
| `include-0101`, `whitespace-011` | Need the internal DTD subset (entity declarations). |
| `include-0102`, `include-0103` | An included module that is an element inside another document (`href="file.xml#id"`) or a simplified stylesheet without `xsl:version` is not handled; slice 7 reviews module loading. |
| `import-1201` | An imported module defines a long sequence; the failure is a FORG0001 from a cast, a different gap that is not part of this slice. |
| `strip-space-003`, `-005`, `-025` | The tests use XPath 3.0 (`!` in the assertion, `Q{}` names). |
| `strip-space-007` to `-009` | Need a schema (types decide which elements have element-only content). |
| `call-template-1002` | The 1,000-level guard from slice 2 still applies. |

### Slice 4: functions, keys and the XSLT function library

XSLT 2.0 passes 3,664 of 6,298 applicable tests (slice 3: 3,144), with no test that passed before failing now. XP20 and XQ10 are unchanged. The tests that remain need a later slice (`xsl:number`, `xsl:for-each-group`, `xsl:analyze-string`, `xsl:result-document`, `xsl:character-map`, `xsl:namespace-alias`, `xsl:perform-sort`, `format-date`, `unparsed-text`), `xsl:import-schema`, backwards-compatible mode (slice 7) or packages.

| Area | Behaviour |
| --- | --- |
| `xsl:function` | A stylesheet function is registered, with its signature, before any expression compiles, so any function can call any other (§10.3). Its name must be in a namespace (XTSE0740); the parameters take `as` and nothing else (`tunnel` is XTSE0020, `required` is XTSE0090 as XSLT 2.0 has neither), and two functions with one name and arity at the same import precedence are XTSE0770 (a lower precedence is hidden). `override` is validated and otherwise ignored. Arguments are converted to the declared types (XTTE0790) and the result to `as` (XTTE0780) by the function conversion rules. A call runs in a new frame with no focus, no current template rule and no tunnel parameters; it sees global variables and keys. |
| Tail calls | A call is a tail call when it is the `xsl:sequence select` that is the last instruction of a function body, directly or through `xsl:if`, `xsl:choose` and `xsl:variable`, and the callee's `as` is the same text as the caller's. The call returns a request and the running call loops, so a tail recursion of any depth runs in constant stack and constant depth (a 100,000-deep recursion is a unit test). Output the body produced before the tail call stays in front of what the callee returns. Any other recursion goes through the 1,000-level depth guard (FOER0000). |
| `xsl:key`, `key()` | Declarations of one name add up (XTSE1220 if their collations differ; XTSE1205 for `use` with content, or neither). `match` is a pattern; `use` or the content gives the key values, each atomized item being one value. The index of a tree is built the first time `key()` needs it, from the document node (or the node of the third argument, searching only its subtree, §16.4) down, including attributes, and is kept in the run's `RunState` so the executable stays immutable. Values are compared as `eq` does: numbers by value, strings and untyped values as strings under the key's collation (a non-codepoint collation scans), booleans, and every other type through the value comparer (so `xs:dateTime` values with different timezones that are the same instant are equal); values that cannot be compared are unequal. A key that needs itself to be built is XTDE0640; an unknown name is XTDE1260; no context node, or a tree not rooted at a document node, is XTDE1270. `key()` can be used in a pattern. |
| `current()` | An expression that mentions `current` records the context item when it starts, in a frame slot of its own, and `current()` reads it, so it is the outer item inside predicates, sort keys and attribute value templates. In a match pattern it is the node being matched. With no context item it is XTDE1360. |
| `document()`, `doc()` | `document(uris, base?)` resolves each URI against the base URI of the node that gave it, of the second argument, or of the stylesheet element that contains the call (`xml:base` counts); a fragment identifier selects the element with that ID. It loads through the same document pool as `fn:doc`, so both return the same node, and an error from loading is the `fn:doc` error. `doc()` in a stylesheet also resolves against the base URI of the calling element. Both apply `xsl:strip-space` and `xsl:preserve-space` to the document, once per run. `document('')` is the stylesheet module that contains the call. |
| `static-base-uri()` | The base URI of the stylesheet element that contains the call, not of the executable. |
| `generate-id` | `t<tree>e<node>` for an element, text, comment, processing instruction or document node, `t<tree>a<n>` for an attribute and `t<tree>n<element>_<n>` for a namespace node: unique per node within a run, the same for the same node, and an NCName. Two runs may give a node different ids because trees are numbered as they are made. |
| `system-property` | `xsl:version` 2.0, `xsl:vendor` and `xsl:product-name` XmlZoat, `xsl:vendor-url`, `xsl:product-version` (the assembly version), `xsl:is-schema-aware` no, `xsl:supports-serialization` yes, `xsl:supports-backwards-compatibility` yes, `xsl:supports-namespace-axis` yes; any other name gives the zero-length string. |
| `function-available`, `element-available`, `type-available` | `function-available` knows the core functions, the XSLT functions, the stylesheet's own functions (by arity) and the constructor functions of concrete atomic types; `element-available` the elements the processor supports (an unprefixed name has the default namespace of the call, §18.1) and `type-available` the built-in atomic types. In `use-when` only the core functions, `system-property` and these three are visible (§3.12). |
| `xsl:decimal-format`, `format-number` | Declarations of one name are merged property by property: the value from the highest import precedence wins, and two declarations of that precedence that disagree are XTSE1290. A property is one character (XTSE0020), `zero-digit` is a digit with value zero (XTSE1295) and the seven picture characters are distinct (XTSE1300). `format-number` follows §16.4.2: at most one pattern separator, one decimal separator and one percent or per-mille sign per sub-picture, at least one digit, no `0` before `#` in the integer part or `#` before `0` in the fractional part, no passive character between the digits, no adjacent or trailing grouping separators (XTDE1310); an unknown format name is XTDE1280. Integers and decimals are formatted exactly, a double through the shortest decimal that reads back as the same double (so `1E25` is a 1 and twenty-five zeros). Rounding is half to even. Grouping repeats if the picture's separators are at multiples of the first one, and otherwise is exactly as written (`###,##0,00.00` gives `9876,543,21.00`). A negative number uses the second sub-picture if there is one, and otherwise the minus sign and the first. |
| `unparsed-entity-uri`, `unparsed-entity-public-id` | The source parser does not keep the unparsed entities of a DTD, so no entity is declared and both functions give the zero-length string. |

**Deviations and limits.**

| Test or area | Reason |
| --- | --- |
| `function-0302` | Uses `||`, an XPath 3.0 operator. |
| `function-1009` | Expects zero-length text nodes from `xsl:text` and `xsl:value-of`; the tree model has none (the slice 2 limit). |
| `function-1902` | Uses `expand-text`, an XSLT 3.0 attribute. |
| `function-2002` | Expects `current-group`, `regex-group`, `format-date` and the other 2.0 functions that slices 5 and 6 add to report `true`. |
| `format-number-014`, `-035`, `-038` to `-041` | Need backwards-compatible mode (`version="1.0"` converts a string to NaN); slice 7. |
| `format-number-050`, `-051` | Use decimal-format characters outside the Basic Multilingual Plane; the format keeps UTF-16 code units. |
| `format-number-070` | An XSLT 3.0 stylesheet; the catalog names an initial template `main` that it does not declare. |
| `unparsed-entity-01`, `-02`, `-05`, `-06`, `-11`, `-50` | Need the DTD's unparsed entities, which the parser does not keep. |
| `catalog-004`, `-012` | Need internal DTD entity declarations (as `include-0101`). |
| `base-uri-002`, `-003`, `-006`, `-013`, `-014`, `-016`, `-024`, `-025`, `-028` to `-042`, `-046` to `-048` | `base-uri()` of nodes built from the stylesheet (literal result elements and `xsl:copy-of` of them, `xml:base` on declarations and instructions) does not follow the stylesheet's `xml:base`; only `static-base-uri()` and the URIs `document()` and `doc()` resolve do. |
| `element-available` | Reports every element the processor supports, declarations such as `xsl:key` included, because `function-0302` expects `xsl:key` to be available; XSLT 2.0 §18.1 speaks of instructions only. |
| `document()` errors | An error from loading a document is signalled as the `fn:doc` error (FODC0002), which §16.1 allows; the other permitted behaviour, ignoring the URI, is not offered. |

### Slice 5: grouping, regular expressions, numbering and date formatting

XSLT 2.0 passes 5,048 of 6,298 applicable tests (slice 4: 3,664), with no test that passed before failing now. XP20 and XQ10 are unchanged, as no code outside the XSLT project and the conformance driver changed. Of the increase, about 980 tests are the `regex-syntax-xslt20` set, which the driver could not run before: its stylesheet is declared by the catalog environment and not by the test case, and the driver now reads it from there.

| Area | Behaviour |
| --- | --- |
| `xsl:for-each-group` | The population is the `select` sequence. `group-by` evaluates the expression once per item (an item with several keys joins each group, once) and groups by `eq`, with NaN equal to NaN, untyped values taken as strings, the `collation` for strings, and values that cannot be compared unequal. `group-adjacent` needs exactly one key per item (XTTE1100) and starts a new group when the key changes. `group-starting-with` and `group-ending-with` need nodes (XTTE1120); the first item always starts a group, and the pattern is matched against the item as a node of its tree. Exactly one of the four attributes is required (XTSE1080), and `collation` needs `group-by` or `group-adjacent` (XTSE1090). Groups are in the order of the first item, then sorted by any `xsl:sort`, whose keys see the group as the current group and its first item as the context item; position and `last()` in the body count the groups. |
| `current-group()`, `current-grouping-key()` | Held in the run state: set for each group, empty outside the instruction, and cleared inside a stylesheet function (§5.4.2). Using either in a pattern is a static error (XTSE1060, XTSE1070). The grouping key is the empty sequence for the pattern methods. |
| Patterns of `xsl:for-each-group` and `xsl:number` | A pattern with no `$` is compiled as an ordinary pattern, so it matches the root of any tree and `current()` in it is the node being tested. A pattern that mentions a variable is evaluated as an expression in the frame of the instruction, so it sees local variables (§14.3); there `current()` is the outer context item. |
| `xsl:analyze-string` | `select` must be exactly one string (XPTY0004, as the empty sequence is an error in 2.0), `regex` and `flags` are attribute value templates evaluated in the outer focus. An invalid regular expression is XTDE1140, invalid flags XTDE1145, and a regular expression that matches the zero-length string XTDE1150. The substrings are the matches and the text between them; each runs `xsl:matching-substring` or `xsl:non-matching-substring` with the substring as the context item and its place and the total as `position()` and `last()`. At least one of the two is required (XTSE1130). An empty input has no substrings. |
| `regex-group(n)` | The text the group captured in the current match, with 0 for the whole match; a group that did not take part, or does not exist, gives the zero-length string. It is empty outside `xsl:matching-substring`, inside a stylesheet function and inside a pattern (§15.2). |
| `xsl:number` | `value` is a sequence of numbers, each rounded half up (XTDE0980 when it is not a number or is negative). Without `value`, the selected node (`select`, or the context node: XTTE0990, XTTE1000) is numbered at `level="single"`, `"multiple"` or `"any"` with `count` (default: a node of the same kind and name) and `from` (the node that matches it, or the root, starts counting; the selected node itself can match, as the erratum for bug 5849 requires). `value` with `select`, `level`, `count` or `from` is XTSE0975. The result is one text node. |
| Number formatting (`format`, `grouping-separator`, `grouping-size`, `ordinal`, `lang`, `letter-value`) | The format is split into tokens as §12.3 says, with the prefix, the separators (a dot before the first token) and the suffix. Tokens: any run of decimal digits of one Unicode digit family ending in the digit one (`1`, `01`, `001`, Arabic-Indic and Thai digits, non-BMP digits), `a`/`A` (a, b, ..., z, aa), `i`/`I` (to 4999), `w`/`W`/`Ww` (English words, with "and": one hundred and one; to the trillions), and `α`/`Α` (Greek). Any other token, and a number outside the range of its sequence, is formatted as `1`. `ordinal` gives 1st, 22nd and first, twenty-second. The grouping separator applies to decimal tokens when the size is positive. `lang` must be a language code (XTSE0020 when static, XTDE0030 when dynamic) and `letter-value` alphabetic or traditional (XTDE0030). |
| `format-date`, `format-time`, `format-dateTime` | The picture is parsed as §16.5.1 says: literal text, `[[` and `]]`, and markers with a component (`Y M D d F W w H h P m s f Z z C E`), a first modifier (any `xsl:number` token, or `n`, `N`, `Nn` for names), a second modifier (`o` ordinal, `t` ignored) and a width `,min-max`. A token with leading zeros fixes the width, and a width modifier overrides it; digits beyond the maximum are cut from the left for the year, and names are shortened to the conventional abbreviation or truncated. ISO week numbers, days of the week (Monday is 1) and weeks of the month (the week of the first Thursday is 1) are used. `Z` is `+05:30` and `z` is `GMT+05:30`; a timezone component of a value with no timezone is empty. A malformed picture is XTDE1340 and a component the value does not have (the hour of a date, the year of a time) is XTDE1350; a value of the wrong type is XPTY0004. Only the Gregorian calendar and English are supported: another calendar or language is written in English and Gregorian with the prefix `[Calendar: AD]` or `[Language: en]`, as §16.5.2 says. |

**Deviations and limits.**

| Test or area | Reason |
| --- | --- |
| `for-each-group-068` | The expected result needs the non-transitive equality of erratum E25, which compares each new key with the first key of every group in a specific order; groups here are by exact value. |
| `for-each-group-084`, `number-0403` | The tests use XPath 3.0 (`!`), or an assertion with a prefix the catalog does not declare. |
| `for-each-group-085` | The output is the expected one except that the whitespace between the elements of the source document is kept by the built-in rules; the expected result has none (the same class as `attribute-set-1508`). |
| `for-each-group-086` | Needs the UCA collation `http://www.w3.org/2013/collation/UCA`, which is not supported. |
| `for-each-group-091` | Uses the XSLT 3.0 name `xsl:initial-template`. |
| `number-0814`, `number-0815` | Backwards-compatible mode converts a value that is not a number to NaN; slice 7. |
| `number-1004` | Uses `xsl:iterate` (XSLT 3.0). |
| `number-2506` | The processor has English numbering only; another language is written in English. Results that depend on the other language fail. |
| `number-4501` | The test counts with `id()`, which needs ID attributes from a DTD; the parser does not read the internal subset. |
| `regex-syntax-xslt20-0984`, `-0987` | `[\w]` and `[\c]` over characters whose categories differ between the Unicode version of the test data and that of the .NET runtime. |
| Time zone names and calendars | `[Z]` and `[z]` give numeric offsets only; a name modifier (`[ZN]`) gives `Z` for UTC and the offset otherwise. The calendars other than the Gregorian one are not supported. |

### Slice 6: output definitions, character maps, result documents, perform-sort and namespace aliases

XSLT 2.0 passes 5,328 of 6,298 applicable tests (slice 5: 5,048), with no test that passed before failing now. The driver now serializes the principal result by the unnamed output definition (it used to use the defaults), reads `assert-serialization-error` and `assert-result-document`, and compares serializations with line ends normalised (the expected files are checked out with CRLF).

| Area | Behaviour |
| --- | --- |
| `xsl:output` | Declarations are merged per name. For each parameter the value of the highest import precedence wins; two declarations of the same precedence that give different values are XTSE1560. `cdata-section-elements` and `use-character-maps` accumulate. A `yes`/`no` parameter with another value is XTSE0020. `cdata-section-elements` names are expanded when the stylesheet is compiled (an unprefixed name has the default namespace) and `use-character-maps` must name a character map (XTSE1590). A `method` that is a QName is passed to the serializer, which rejects it. |
| Default method | Without `method`, the first element child of the result tree decides: `html` in the XHTML namespace gives `xhtml` (`xml` when the stylesheet version is 1.0 and the tree is the implicit principal result); `html` in no namespace, in any case, gives `html`; anything else gives `xml`. Text before that element must be whitespace. |
| Principal result | `XsltTransformer.TransformToString` serializes by the unnamed definition, and the caller's parameters override it. `XsltTransformer.ResultDocuments` lists the secondary trees (`XsltResultDocument`: `Uri`, `Document`, `Serialize()`). |
| `xsl:character-map`, `xsl:output-character` | The map of a name with the highest import precedence is used; two of one precedence are XTSE1580, a map that uses itself is XTSE1600 and an unknown used map is XTSE1590. A map's own entries override the maps it uses, and a character mapped twice in one map takes the last string. The serializer applies the map to text and attribute values, not to names or comments. |
| `xsl:result-document` | `href` and the serialization attributes are attribute value templates, evaluated when the instruction runs; `format` names an output definition (XTDE1460 if it is not a QName or is not declared). The attributes override the definition; `cdata-section-elements` and `use-character-maps` add to it; `output-version` overrides `version`. The tree is built from the content as a document (its base URI is the `href` resolved against the stylesheet's), and the instruction returns the empty sequence. Two trees for one URI are XTDE1490, and so is an implicit principal result together with an `xsl:result-document` with no `href`, which writes the principal result. A constant `yes`/`no` attribute that is neither is XTSE0020. |
| Temporary output state | `xsl:result-document` inside the content of a variable, parameter, `xsl:with-param`, `xsl:attribute`, `xsl:comment`, `xsl:processing-instruction`, `xsl:namespace`, `xsl:value-of`, `xsl:message`, `xsl:key` or an `xsl:sort` key is XTDE1480, also when reached through `xsl:call-template`. The content of one `xsl:result-document` may contain another. |
| `xsl:perform-sort` | Needs at least one `xsl:sort` (XTSE0010); has either `select` or content, not both (XTSE1040). Returns the sorted items; the keys see each as the context item. |
| `xsl:namespace-alias` | For each stylesheet namespace the declaration of the highest import precedence applies to the name, attributes (not those in no namespace) and namespace nodes of literal result elements. `#default` is the default namespace, `xml` the XML namespace, and an undeclared prefix is XTSE0812. Two declarations of one precedence with different result namespaces are XTSE0810. |
| Serializer changes | The serializer now writes `standalone` also for the `xhtml` method, treats an empty `doctype-public` or `doctype-system` as absent, reports a name token that is not a supported normalization form as SESU0011 (an invalid value stays SEPM0016), writes `text/html` as the media type of the generated `meta` element of the `xhtml` method, and does not repeat a namespace declaration that is already in scope. A stream is encoded without the encoding's own byte order mark; only `byte-order-mark` asks for one. |

**Deviations and limits.**

| Test or area | Reason |
| --- | --- |
| `character-map-007` | A character outside the Basic Multilingual Plane in `xsl:output-character` is not supported (the map is by UTF-16 code unit). |
| `character-map-009` | The map is applied to a URI attribute value (`href`) that the test expects unchanged. |
| `character-map-017` | The map is applied to a namespace declaration, which the test expects unchanged. |
| `character-map-025`, `-028` | Combined with `normalization-form`, the replacement of a mapped character is normalised, which the tests do not expect. |
| `character-map-026` | Uses XPath 3.1 map syntax. |
| `character-map-901`, `namespace-alias-0901` | Use `xsl:mode` and a top-level `xsl:stylesheet` as an included module (slice 7). |
| `output-0101`, `-0164`, `result-document-0263` | `escape-uri-attributes` normalises to NFC before escaping, and this serializer does not. |
| `output-0102c`, `-0103c`, `-0115c` | The serializer writes `&quot;` where the test expects `&#34;`, and handles characters outside the encoding inside a CDATA section differently from the expected output. |
| `output-0143`, `-0144`, `-0157`, `-0158` | The generated `meta` element is added even when the `head` has one of its own. |
| `output-0160` | The assertion's regular expression uses `(?:` and is outside the XML Schema dialect. |
| `output-0186`, `-0187`, `-0194`, `-0196`, `-0284` | The serialization errors for these parameters (SEPM0009, SESU0013, SERE0015) are not raised. |
| `output-0310` | Not analysed: the output differs from the expected one in the CDATA sections that a character map and `cdata-section-elements` produce together. |
| `output-0724` to `-0726` | Use the XSLT 3.0 attribute `html-version`. |
| `result-document-0286`, `-0287` | Use an EQName (`Q{uri}name`) as the `format`, which is XSLT 3.0. |
| `result-document-1006` | Uses `current-output-uri()` (XSLT 3.0). |
| Base output URI | The base output URI is the static base URI of the stylesheet, which the specification leaves implementation-defined; a test that expects another value fails. |

### Slice 7: backwards compatibility, forwards-compatible processing and module loading

| Area | Behaviour |
| --- | --- |
| Effective version | The version of an element is the nearest `version` attribute (or `xsl:version` on a literal result element) going outwards. `version` on `xsl:output` and `xsl:result-document` is the output version and is skipped. A version below 2.0 turns XPath 1.0 compatibility mode on for the expressions in that element (XSLT 2.0 §3.8). |
| Compatibility mode | It is XPath 2.0 with the compatibility rules of XPath 2.0 §3.6, not the XPath 1.0 dialect: arithmetic converts operands with `fn:number` and gives `xs:double` (so `1 div 0` is `INF`); a general comparison with a boolean compares effective boolean values and one with a number compares numbers; a function parameter that takes one value is given the first item, as `fn:string` or `fn:number` of it for `xs:string` and numeric parameters (an empty value is `""` or `NaN`); the operands of `to` use the first item. |
| XSLT instructions | In compatibility mode `xsl:value-of` without `separator`, attribute value templates and `xsl:sort` keys use only the first item; `xsl:number value` takes the first item and writes `NaN` for a value that is not a number; `xsl:call-template` ignores a `xsl:with-param` the template does not declare; `xsl:key` indexes a number or boolean under its string too, and `key()` looks both up. |
| Unknown functions | In a stylesheet whose version is not 2.0, a call to a function that does not exist is the error XPST0017 only when it is evaluated (§3.8, §3.9). |
| Forwards-compatible processing | With a version above 2.0, an unknown XSLT instruction runs its `xsl:fallback` children (all of them, in order), or is the error XTDE1450 when it is evaluated; an unknown top-level XSLT element is ignored. With version 2.0 they are XTSE0010. |
| Extension instructions | A literal result element in a namespace named by `extension-element-prefixes` is an extension instruction. No extensions are implemented, so it runs its `xsl:fallback` or is XTDE1450 when evaluated (§18.2). |
| Embedded modules | `xsl:include` and `xsl:import` accept `file.xml#id`: the module is the element with that `id` or `xml:id` (XSLT 2.0 §3.11.1). A simplified stylesheet works as an included module. |
| `xsl:message` | The message is a document node built from the `select` items and then the content (§17.1), so `select` and content together are one message. |
| `format-number` | An untyped first argument, such as a variable holding text, is converted to `xs:double`; in compatibility mode a string is converted with `fn:number`. |

**Not done in compatibility mode.** The argument conversions apply to the built-in `fn:` functions. A call to a stylesheet function or a function of the XSLT library (`key`, `document`, ...) uses the XPath 2.0 rules, apart from `key` and `format-number`. `xsl:apply-templates` in compatibility mode still requires nodes. Compatibility comparisons use code point order for strings, not the default collation.

### Slice 8: namespace nodes, static checks and the pattern grammar

| Area | Behaviour |
| --- | --- |
| Namespace nodes as items | `xsl:namespace`, `xsl:copy` and `xsl:copy-of` of a namespace node outside an element constructor give a namespace node item (it has a holder element as its parent, which XDM 1.0 does not allow, so `parent::node()` of it is not empty). A namespace node in the content of an element adds the binding; after other content it is XTDE0410. This fixed the five crashes of slice 7. |
| Empty elements (§3.5) | `xsl:include`, `import`, `copy-of`, `strip-space`, `preserve-space`, `decimal-format`, `namespace-alias`, `output` and `output-character` with any content, including whitespace kept by `xml:space="preserve"`, are XTSE0260. |
| Attribute values | `version` that is not an `xs:decimal` is XTSE0110 (`2.0e3` too); `priority` likewise XTSE0530; a repeated mode token, or `#all` with another token, is XTSE0550; `#default` in `exclude-result-prefixes` with no default namespace is XTSE0809; an undeclared prefix in `extension-element-prefixes` is XTSE1430; both `type` and `validation` is XTSE1505; a `default-collation` naming no known collation is XTSE0125; `input-type-annotations` of `strip` and `preserve` in different modules is XTSE0265. |
| Instruction content | `xsl:fallback` is allowed among the children of `xsl:next-match` only, not of `apply-templates`, `call-template` or `apply-imports`. `xsl:sequence` needs `select` and may hold only `xsl:fallback` (XTSE0010) unless the effective version is above 2.0. `xsl:include` and `xsl:import` below the top level are XTSE0170 and XTSE0190. |
| Error codes | `select` and content together is XTSE0840 (attribute), XTSE0880 (processing instruction), XTSE0910 (namespace) and XTSE0940 (comment); `mode` of `xsl:apply-templates` that is not a QName is XTSE0020; an invalid `use-attribute-sets` name is XTSE0710; an invalid `method` is XTSE1570; `xsl:attribute name="xmlns"` is XTDE0855; a parameter default of the wrong type is XTTE0600, and an implied empty default of the wrong type is XTDE0610. |
| Patterns (§5.5.2) | With an effective version of 2.0 or below, a path pattern may start only with `id()` or `key()` whose arguments are literals or variable references, and `doc()`, `root()`, `$x` and parenthesised patterns are XTSE0340. A first step `document-node()` tests the node itself, so `match="document-node()"` matches the document node; `child::document-node()` still never matches. `for-each-group` patterns keep the wider grammar. |
| Invocation (§2.3) | A required stylesheet parameter that is not supplied is XTDE0050 even if nothing refers to it; an initial mode that no template or `apply-templates` names is XTDE0045; supplying both an initial mode and an initial template is XTDE0047. |
| `xsl:namespace` errors | A prefix `xml` with another URI, or the XML namespace with another prefix, is XTDE0925; the `xmlns` namespace URI is XTDE0905; a default namespace for an element in no namespace is XTDE0440. |
| `unparsed-entity-*` | `unparsed-entity-uri` and `unparsed-entity-public-id` raise XTDE1370 and XTDE1380 with no context node or outside a document; otherwise they still return the empty string, because the parser keeps no unparsed entities. |

**Deviation.** `sequence-0132` expects the type error XTTE0570 for `xsl:sequence` with content, while `sequence-0137`, `-2402a` and `-2403a` expect the static error XTSE0010 for the same construct. XSLT 2.0 §11.1 allows only `xsl:fallback`, so this processor follows the three; `sequence-0132` stays in `tests/expected-failures.txt`.

### Phase 5 close-out

`XSLT 2.0` passes 5,530 of 6,298 applicable tests; the 768 failures are listed by exact id in `tests/expected-failures.txt`. XP20 (15,307) and XQ10 (21,505) are unchanged. **The Phase 5 exit criterion, "XSLT 2.0 tests without schema-aware dependencies", is still not fully met:** 511 failures need a schema, and 257 do not. The 257 are below, so the decision whether to close them before Phase 5b rests on the numbers.

| Count | Area | Reason |
| --- | --- | --- |
| 511 | Schema (`import-schema`, `validation`, `strip-type-annotations`, `notation`, and schema types in `as`, `match`, `nodetest`, `copy` and others) | Blocked on Phases 7 and 8. |
| 26 | `base-uri` | `xml:base` on a stylesheet instruction does not set the base URI of the nodes it constructs. |
| 25 | `collations` and others | The UCA collations (`http://www.w3.org/2013/collation/UCA`) are not implemented. |
| 23 | `output` and others | Serializer differences (HTML and XHTML output details, `escape-uri-attributes` and similar, serialization errors that are not raised). |
| 16 | `xml-version` | The XML parser reads XML 1.0 only. |
| 14 | DTD and `unparsed-entity-uri` | The parser does not process DTD declarations or external entities and keeps no unparsed entities. |
| 13 | XPath 3.0 and XSLT 3.0 syntax | The test or its assertion uses `!`, `Q{uri}name`, `xsl:evaluate`, `xsl:mode`, `expand-text` and similar; post-v1. |
| 7 | `inherit-namespaces="no"` | Not implemented. |
| 7 | `unparsed-text` | `fn:unparsed-text` and `fn:unparsed-text-available` are not implemented. |
| 7 | `disable-output-escaping` | Not implemented. |
| 9 | Test set-up | `fn:collection` without a collection (4), and tests that start with an initial template or mode the driver does not set up (5). |
| 106 | Other | Not analysed one by one; they are spread over many sets (`match`, `error`, `namespace`, `strip-space`, `as`, `sort`, `copy` and about 40 more). |

## XSLT 1.0 mode (Phase 5b)

### Slice 1: version modes and the 1.0 compile path

| Area | Behaviour |
| --- | --- |
| Mode selection | `XsltOptions.VersionMode`: `Auto` (default) runs a stylesheet module whose `version` is below 2.0 as XSLT 1.0 and the rest as XSLT 2.0; `Force10` and `Force20` override it. `Force20` keeps the backwards-compatible mode of XSLT 2.0 §3.8 for `version="1.0"`. The conformance driver runs the XSLT 2.0 suite with `Force20` and the XSLT 1.0 suite with `Auto`, so the tests of the `XSLT10+` group that are version 2.0 stylesheets run as 2.0. |
| Expressions | In 1.0 mode every expression, attribute value template and pattern compiles at `LanguageLevel.XPath10`: node-sets, `double` numbers and the XPath 1.0 conversions. XPath 2.0 syntax (`eq`, `to`, `()`, `if`, `for`) is XPST0003. |
| Functions | Only the XPath 1.0 core library and the XSLT 1.0 functions: `current`, `document`, `key` (two arguments), `format-number`, `generate-id`, `system-property`, `element-available`, `function-available` and `unparsed-entity-uri`. A call to any other function is the error XPST0017 only when it is evaluated (XSLT 1.0 §15). |
| `use-when` | Ignored in 1.0 mode. |
| `format-number` | The first argument is converted with `number()`, so a node-set works. |

**Not done yet in this slice.** The 1.0 instruction set is not enforced (a 2.0-only instruction in a 1.0 stylesheet is still compiled), result tree fragments are document nodes that allow node-set operations, and the 1.0 recoverable errors use the 2.0 handling. These are the next slices.

**Results.** 1,894 of 1,928 applicable XSLT 1.0 tests pass; the 34 failures are listed by exact id in `tests/expected-failures.txt`: DTD entities and ID attributes (7), XML 1.1 (5), XPath 3.0 syntax in the assertion (3), `disable-output-escaping` (2), the 3.0 initial template name (2), `xsl:import-schema` (1), and 14 others (`format-number` with a node-set that is not a number, `number-4501`, `strip-space`, `sort-043`, `attribute-set`, `select-6101` and `namespace-2615`).

### Slice 2: instruction set, forwards-compatible processing, result tree fragments and recovery

| Area | Behaviour |
| --- | --- |
| Instruction set | In 1.0 mode `xsl:for-each-group`, `xsl:perform-sort`, `xsl:result-document`, `xsl:analyze-string`, `xsl:sequence`, `xsl:namespace`, `xsl:next-match`, `xsl:document` and the declarations `xsl:function`, `xsl:character-map` and `xsl:import-schema` are not XSLT 1.0 and are XTSE0010 (XSLT 1.0 §2.5 leaves the error code open; the 2.0 code is reused). |
| Forwards-compatible processing | With a `version` above 1.0 in 1.0 mode (above 2.0 in 2.0 mode), the unknown instructions use their `xsl:fallback`, or are the error XTDE1450 when evaluated, and unknown declarations and attributes are ignored (XSLT 1.0 §2.5). |
| Result tree fragments | A variable or parameter bound by content (no `select`, no `as`) holds a result tree fragment. `$rtf/step`, `$rtf[predicate]` and `$rtf | other` are XTTE0000 at compile time, as in `XslCompiledTransform`. The check is on the variable reference only, so a fragment passed through a parameter and used as a node-set is not caught: it is accepted as a node-set. |
| Recovery | An attribute or namespace node added after other content, or to a document node, is ignored (XSLT 1.0 §7.1.2, §7.1.3). `XsltOptions.RaiseRecoverableErrors` raises XTDE0410 and XTDE0420 instead. Template rule conflicts already recover by taking the last rule. XSLT 2.0 mode is unchanged. |

**Deviations.** XSLT 1.0 attributes are not checked against the 1.0 attribute lists, so a 2.0-only attribute such as `separator` on `xsl:value-of` is accepted in 1.0 mode. `msxsl:node-set` and `exsl:node-set` arrive with slice 3, so until then there is no way to use a fragment as a node-set in 1.0 mode.

### Slice 3: msxsl and EXSLT functions, extension objects

| Area | Behaviour |
| --- | --- |
| `msxsl` (`urn:schemas-microsoft-com:xslt`) | `node-set`, `string-compare`, `utc`, `number`, `local-name`, `namespace-uri`, `format-date`, `format-time`, in 1.0 and 2.0 mode. `format-date` and `format-time` take a .NET format string, as `XslCompiledTransform` does. `msxsl:script` is not supported. |
| EXSLT common (`http://exslt.org/common`) | `node-set` and `object-type`. A result tree fragment is a document node, so `node-set` returns it unchanged and any string, number or boolean becomes a tree with one text node. `object-type` reports every document node as `RTF`, including a source document, because the two are not distinguished. |
| Extension objects | `XsltOptions.ExtensionObjects` (by namespace URI) and `XsltTransformer.WithExtensionObject`. The public method with the called name and parameter count whose parameter types the arguments convert to is invoked. Parameters: `string`, the numeric types, `bool`, `XdmNode`, `XdmItem`, `XdmValue`, `XdmNode[]` and `object`; results map back the same way and `void` and null are the empty sequence. Lookup is at run time, so executables stay immutable. |
| Unknown functions | In 1.0 mode any call in a non-reserved namespace is looked up at run time and is XTDE1425 if no object serves it, only when evaluated. In 2.0 mode only the namespaces of the compile-time `ExtensionObjects` are served, and any other unknown function is still the static error XPST0017. |

**Not done.** `function-available()` returns false for an extension function, because the objects are not known at compile time. Methods with a `params` array, generic methods and overloads that differ only in the type of a parameter are matched in declaration order, not by best fit.

### Slice 5: differential suite, `MatchBcl`, and 1.0 conversions

The differential corpus found three defects in 1.0 mode, fixed here: `xsl:value-of`, attribute value templates and similar places wrote a number with an exponent (`3.6288E6` for 3628800) because they used the XPath 2.0 string form, and now use `string()` of XPath 1.0 §4.2; `system-property('xsl:version')` was `2.0` and is `1` in 1.0 mode; and html output with a 1.0 stylesheet did not default to `indent="yes"` (XSLT 1.0 §16.2). The facade also lost the whitespace-only `xsl:text` in a stylesheet it loaded through a DOM that strips whitespace; it now keeps it. Phase 5b exit: the XSLT 1.0 suite (1,894 of 1,928; the 34 failures are listed by exact id) and the differential suite, whose every difference is in `docs/compatibility.md`.

## Phase 6, slice 1: XInclude suite harness

The W3C XInclude suite (2006-09-27 release, with the errata tests) is a zip on w3.org, not a git repository, so `tests/suites.json` pins it by SHA-256 and `eng/fetch-suites.ps1` checks the hash before unpacking. The harness reads `testdescr.xml`: 174 test cases in five collections. Run id: `xinclude/xinclude10/<creator>/<test id>`.

- `type="error"` expects any error; `type="success"` expects the document named by `output`; `type="optional"` accepts either (the suite has none).
- 2 tests need the `unexpanded-entities` feature, which the `XmlReader` front end cannot provide (it expands external entities). They are not applicable until the custom parser of Phase 10.
- The processor does not exist yet, so the 172 applicable tests are covered by one wildcard line in `tests/expected-failures.txt`. Slice 2 replaces it with exact ids.

## Phase 6, slice 2: the XInclude core

`XIncludeProcessor.Process` and `Load` (XInclude 1.0, 2nd edition) are an event stage that captures each `xi:include` element, then replaces it by the included resource or its `xi:fallback`. Included documents and fallbacks are replayed through a nested filter, so inclusions nest; nesting is bounded by `XIncludeOptions.MaxInclusionDepth` (default 64) and a loop is detected on the resolved URI. XInclude 1.0 gives its errors no codes, so XmlZoat raises `XmlZoatDynamicException` with names in the XInclude namespace: `FatalError`, `ResourceError` (a resource error that has no fallback) and `NotSupported`.

Implemented: `parse="xml"` and `parse="text"`; `encoding` (with XML Appendix F detection and byte order mark handling per errata PEX6); `href` resolution against `xml:base`; `accept` and `accept-language` (validated per errata PEX11 and passed to the resolver); fallback only when needed (errata PEX1); a result that is not one well-formed document is fatal.

Run: 81 of 172 applicable tests pass. The 91 failures are listed by exact id in `tests/expected-failures.txt`:

| Reason | Tests | Delivered by |
| --- | --- | --- |
| `xpointer` attribute (raises `NotSupported`) | see list | slice 3 |
| Base URI and language fixup (`xml:base`, `xml:lang` on included elements) | see list | slice 4 |
| Unparsed entity and notation conflict check (`Nist-include-56`) | 1 | slice 4 |
| `harold-79`: EBCDIC text needs a code page encoding, which net8.0 lacks without a dependency the design forbids | 1 | not planned |
| `harold-87` to `harold-90`: fetch from www.cafeconleche.org; the run allows only the suite directory | 4 | not planned |

Layering note for slice 3: design.md puts XInclude in `XmlZoat.Xml` but the `xpointer()` scheme runs on the XPath engine in a higher layer, so the processor will take an optional evaluator for the scheme that the facade registers.

## Phase 6, slice 3: XPointer

`xpointer` on `xi:include` now works: the XPointer Framework (shorthand IDs and scheme-based pointers with `^` escaping), the `element()` scheme (an ID, a child sequence, or both), the `xmlns()` scheme (bindings for later parts) and the `xpointer()` scheme on the XPath 1.0 dialect. Parts are tried left to right and the first that selects something wins; unknown schemes, invalid scheme data and an `xpointer()` expression that is not XPath 1.0 (including the XPointer extension functions such as `here()`) are skipped. A pointer that is not well formed, or selects nothing, or selects an attribute or namespace node, is a resource error that a fallback recovers.

- **Acquired infoset.** For another document the pointer is applied after that document's own inclusions are done (XInclude 1.0 §4.2.2; tests `eduni-2`, `harold-95`). With an empty `href` it addresses the document being processed, as the source infoset. A loop is detected through the acquisition too (`harold-33`).
- **Layering.** The XPath engine is above `XmlZoat.Xml`, so `XPointer` takes an internal `IXPointerXPath`, implemented in `XmlZoat.XPath`. `XIncludeProcessor` moved to the facade assembly (same `XmlZoat` namespace, so no source change for callers) to supply it.
- **Not provided:** the XPointer extension functions and points and ranges of the `xpointer()` scheme (the XInclude 1.0 spec does not require them).

Run: 94 of 172 applicable tests pass; the 78 failures are 72 for slice 4 (base URI and language fixup), `Nist-include-56` (slice 4), `harold-79` and four `www.cafeconleche.org` tests (not planned), as before.

## Phase 6, slice 4: fixups

- **Base URI fixup** (XInclude 1.0 §4.5.5). Each included top-level element gets an `xml:base` holding its base URI relative to the base URI of the position it is included at (the in-scope base of the parent of the `xi:include`, not counting an `xml:base` on the `xi:include` itself), unless the two are equal. An `xml:base` the element already had is replaced. The base URI of an element chosen by an `xpointer` includes the `xml:base` of its ancestors in the source document. Fallback content is not fixed up. `XIncludeOptions.FixupBaseUri` switches it off.
- **Language fixup** (XInclude 1.0 §4.5.6). Each included top-level element whose language differs from the language at the include position gets `xml:lang` (the empty string if it has none). An `xml:lang` that already equals the including language is kept as written. `XIncludeOptions.FixupLanguage` switches it off.

**Unparsed entities and notations are not checked.** XInclude 1.0 §4.5.7 and §4.5.8 need the DTD's unparsed entity and notation declarations, and the tree does not keep them (the same gap as `unparsed-entity-uri()` in XSLT, above). The harness therefore does not declare the `unparsed-entities` feature, and the 2 tests that need it (`Nist-include-56` among them) are not applicable. Keeping those declarations in `TinyTree` needs a change to the parser, the event interface and the tree, so it is its own slice.

Run: 165 of 170 applicable tests pass (2 more tests than before are not applicable: the `unparsed-entities` ones). The 5 failures are `harold-79` (EBCDIC needs a code page encoding, which net8.0 lacks without a dependency the design forbids) and four tests that fetch from `www.cafeconleche.org` (the run allows only the suite directory). None will be fixed in Phase 6, so the Phase 6 exit criterion "W3C XInclude suite" is met with those five listed, and the `unparsed-entities` tests not run.

## Phase 6, slice 5: entry points

- **XQuery and XSLT.** `XQueryOptions.XInclude` and `XsltOptions.XInclude` (null by default): when set, every document read by `fn:doc` or `document()` has its inclusions expanded before it is visible, using the options' resolver or, if they name none, the host's. A document that is read twice in one run is expanded once (the document pool caches the expanded tree). To make this reachable from the Expressions layer the XPath 1.0 evaluation of `xpointer()` moved from `XmlZoat.XPath` to `XmlZoat.Expressions`; it now compiles at the XPath 1.0 level directly instead of through `XPathNavigator`.
- **Facade.** `XIncludeProcessor.Parse` (string) and `Load` (stream and URI overloads), and `XdmNode.ToXml()` (`XdmNodeExtensions`) to serialize a result with the default parameters. The result of `Process` has no other public way out of the library, so the extension is what the CLI uses.
- **CLI.** `xmlzoat xinclude <input> [-o <output>] [--allow <directory>]... [--no-base-fixup] [--no-lang-fixup]`. Only the input's directory is readable unless `--allow` adds others (design.md Section 6, no access by default). The CLI assembly was named `xmlzoat`, which differs from the facade assembly `XmlZoat` only by case, so on Windows the two outputs overwrote each other and the CLI could not load the facade; it is now `XmlZoat.Cli` with `ToolCommandName` `xmlzoat`.
- **Not done.** The XPath 1.0 `document()` of `XPathNavigator` does not exist, so XPath 1.0 has no entry point; a parse option on `XdmDocument` (which sits below the XPath engine) is not provided: use `XIncludeProcessor.Parse` and `Load`.

## Phase 6, slice 6: unparsed entities and notations

The parser now keeps the unparsed entities and notations of a document's internal DTD subset in the tree (`TinyTree.Dtd`; internal types `DtdInfo`, `UnparsedEntityInfo`, `NotationInfo`), as the data model requires (XDM 1.0 §6.1.1). They travel through the pipeline on a new internal interface, `IXdmDtdSink`, which a stage implements in addition to `IXdmEventSink`; stages that do not implement it drop them, and `TreeReplay` replays them, so copying a document keeps them. System identifiers are kept as written and resolved against the document's base URI; two declarations are the same if the identifiers as written, and the notation, match, wherever each was declared. External subsets are still never read, and parameter-entity references are still not expanded, so only declarations written in the internal subset are seen.

- **XInclude** (§4.5.7, §4.5.8): the unparsed entities and notations of each included document join the result; the same name declared differently is a fatal error. The harness declares the `unparsed-entities` feature again: `Nist-include-56` passes (it expects the error) and `Nist-include-21` and `-55` pass (the same entity in both documents is not a conflict).
- **XSLT** `unparsed-entity-uri()` and `unparsed-entity-public-id()` return the identifiers of the entity the context node's document declares, or the empty string. This replaces the "not kept" rows above. `unparsed-entity-uri/unparsed-entity-01` and `-02` now pass; `-05`, `-06`, `-11` and `-50` still fail for reasons not related to this (they stay listed).

Run: W3C XInclude 167 of 172 applicable pass (the 5 failures are the ones in slice 4). XSLT 2.0: 5,532 pass, 766 expected failures. XSLT 1.0, XP20 and XQ10 are unchanged.

## Phase 7, slice 1: the XML Schema suite and its harness

The W3C XML Schema test suite (XSTS, `github.com/w3c/xsdtests`) is pinned in `tests/suites.json` by commit and fetched by `eng/fetch-suites.ps1` like the QT3 and XSLT suites (about 190 MB on disk). The driver is `XsdCatalogReader` and `XsdEngine` in `tests/XmlZoat.Conformance/Harness`; there is no schema processor yet, so every applicable test fails as "not implemented" and `expected-failures.txt` lists both runs with a wildcard. Later Phase 7 slices narrow it.

**What a test is.** `suite.xml` lists 93 test set files. Each `schemaTest` (do these schema documents form a valid schema?) and each `instanceTest` (is this instance valid against the group's schema?) is one test, with the id `xsd/<run>/<test set>/<group>/<test>`. Five test set names occur twice (`Assert`, `CTA`, `TargetNS`, `VC`, `Zone`); the second contributor's name is appended (for example `Assert-ibm`). 55 groups have instances but no `schemaTest`: their instances name the schema through `xsi:schemaLocation`.

**Runs.** `xsd10` and `xsd11` share one catalog. A test applies to a run only if every `version` attribute on it and on its test set, group and suite names a token the run supports (any one token of a list is enough), and its recorded status is `accepted` or `stable` or none is recorded. The expected outcome is chosen per run: the `expected` element whose tokens the run supports (all of them), else the one without tokens; `indeterminate` accepts either outcome.

| Run | Tokens it supports |
| --- | --- |
| `xsd10` | `1.0`, `Unicode_6.0.0` (until slice 99: `Unicode_4.0.0`) |
| `xsd11` | `1.1`, `Unicode_6.0.0`, `full-xpath-in-CTA` |

**Decisions to review.**

| Decision | Effect |
| --- | --- |
| Tests whose status is `queried` (57), `submitted` (12), `disputed-test` (1) or `disputed-spec` (5, in 1.0 only) are not applicable | The suite itself does not vouch that these tests are correct. They are counted under "not applicable" in the report, so they stay visible. Include them by changing `xsd-status` in `RunProfile.Xsd`. |
| Type alternatives use full XPath 2.0 (`full-xpath-in-CTA`) | Design Section 7 compiles them with the shared XPath 2.0 engine; the tests that expect the restricted subset to be rejected (`restricted-xpath-in-CTA`) are not applicable. |
| The Unicode version of the regular-expression tests follows the XSD version | The block table choice is recorded in `docs/conformance.md` for `p{IsBlock}`; revisit it in the slice that builds the pattern facet. Resolved in slice 99: both runs claim 6.0.0. |

Run: XSD 1.0 has 39,410 applicable tests and 2,325 not applicable; XSD 1.1 has 41,614 and 121. All fail as "not implemented", all expected. Other suites are unchanged.

## Phase 7, slice 2: schema documents of simple types

`XmlZoat.Schema` now reads a schema document and checks it against the schema component constraints of simple types, so the `schemaTest` entries of the W3C XML Schema suite get a verdict. The entry point is `SchemaChecker.Check` (internal); `XsdEngine` calls it for every `schemaTest`.

**What it checks.** The schema-for-schemas structure of `xs:schema`, `xs:simpleType`, `xs:restriction`, `xs:list`, `xs:union`, the facets, `xs:annotation`, `xs:notation` and top-level `xs:element` and `xs:attribute` declarations of simple type: element order, allowed attributes, ids, QName resolution, name clashes and circular definitions. For simple types it checks the derivation constraints (`final`, list and union item rules, NOTATION rules) and the facets: which facets apply to which primitive type, facet values in the base type's lexical space, length, digit, whiteSpace, bound and `explicitTimezone` consistency against the base type, and that a `pattern` parses.

**What it does not decide.** A schema that uses anything else (complex types, groups, attribute groups, identity constraints, substitution groups, `xs:include`, `xs:import`, `xs:redefine`, `xs:override`, `xs:assertion`, element defaults, `vc:` conditional inclusion, XML 1.1 documents, several documents in one test) reports "not implemented" instead of a guess. A violation found in the parts it does model still makes the schema invalid. Instance tests report "not implemented" until slice 3.

**Decisions to review.**

| Decision | Effect |
| --- | --- |
| A dangling `type` on a top-level element or attribute declaration is valid; a dangling `itemType` is valid in XSD 1.0 and invalid in 1.1; a dangling `base` or member type is invalid | This follows the suite's `Missing` tests (XSD 1.0 §5.3, "missing sub-components"). |
| `xs:NOTATION` may not be the type of an element or attribute or a list item, and a type restricting it needs an `enumeration` of declared notations; it may be a union member | Matches the suite (`simple090` to `simple095`, `particlesZ007`). `simple093` still disagrees (listed below). |
| Facet values are checked against the nearest built-in ancestor of the base type | Facets that intermediate user-defined types add are not applied to a facet value yet, so a value a user-defined base rejects is accepted. Slice 3 closes this with the validator. |
| `pattern` values are checked with the F&O regular expression translator | It accepts some forms the XSD pattern dialect rejects (`simple041`, `simple042`). |
| `xs:anyURI` accepts every string | XSD 1.0 rejects some (`anyURI_a003_1338`); XSD 1.1 accepts all. |
| `xs:simpleType` `final` rejects `extension` in XSD 1.0 | XSD 1.0 has no such token there. |

**Result.** XSD 1.0: 4,565 of 39,410 applicable tests pass, XSD 1.1: 4,685 of 41,614. Every `schemaTest` the checker decides is right except the four listed in `tests/expected-failures.txt`. The wildcards stay for the rest, so `SuiteTests` now also asserts a floor on the number of passing tests (4,565 and 4,685); raise it with each slice. Other suites are unchanged.

## Phase 7, slice 3: validating elements of simple type

`SimpleTypeValidator` validates a lexical value against any simple type (XSD 1.1 Part 2 §3 and §4.3): whiteSpace normalisation, the lexical mapping of the nearest built-in ancestor (the Core caster), then the facets of every derivation step. `InstanceValidator` uses it for a document whose root element is declared at top level with a simple type; `XsdEngine` runs it for every `instanceTest` whose schema the checker accepts. This covers the NIST datatype tests (about 19,000 per run).

**Supported.** Atomic, list and union types; `length`, `minLength`, `maxLength` (characters as code points, octets for the binary types, items for lists), `pattern` (alternatives within a derivation step, steps ANDed), `enumeration`, the four bounds, `totalDigits`, `fractionDigits`, `explicitTimezone`. An element of simple type must have no element children and no attributes other than `xsi:schemaLocation` and `xsi:noNamespaceSchemaLocation`, which are ignored as hints.

**Not decided yet (reported as "not implemented").** `xsi:type` and `xsi:nil`; a root element with no declaration when the instance carries `xsi:` attributes (a location hint may name its schema); enumeration of `xs:QName`, `xs:NOTATION` and lists of them; elements with complex types or attributes beyond name and type; `xs:assertion`.

**Decisions to review.**

| Decision | Effect |
| --- | --- |
| The date, time, Gregorian and duration types are ordered by the XSD relations, not by F&O (`XsdOrdering`) | F&O defines no order for the Gregorian types and for durations; XSD does (Part 2 §3.3.6.2, §3.3.7.2). Durations are compared at the four reference dates and are indeterminate if they disagree; a value with a timezone against one without is ordered only if every offset in ±14:00 agrees. An indeterminate comparison fails a bound facet. |
| `xs:QName` and `xs:NOTATION` values are checked lexically (NCName, bound prefix) and not cast | F&O 1.0 §17.1 forbids casting untyped text to `xs:QName`. They have no typed value, so `enumeration` is not decided. |
| A `pattern` facet on a union or list applies to the value normalised by the member type that accepted it | Matches `simple085` (Saxonica issue 2247). |
| `xs:anyAtomicType` as an element type is not decided | It is abstract; the suite's `simple050` is valid. |
| `xs:decimal` values beyond 28 digits | The Core caster uses `decimal` (design §5), so a longer value fails the lexical mapping. No suite test hit this. |

**Result.** XSD 1.0: 23,489 of 39,410 applicable tests pass, XSD 1.1: 23,689 of 41,614. The only wrong verdicts are the four already listed in `tests/expected-failures.txt`. The remaining tests need complex types, element features, `xsi:type` or `xs:import`/`xs:include` (slices 4 to 7). The `SuiteTests` floors are now 23,489 and 23,689.

## Phase 7, slice 4: complex types and content models

`SchemaDocumentChecker` now builds elements, attributes, attribute groups, named groups and complex types (XSD 1.1 Part 1 §3.2 to §3.9), and `InstanceValidator` validates whole documents against them.

**Content models.** A model compiles to an immutable tree (`CmElement`, `CmSequence`, `CmChoice`, `CmAll`, `CmRepeat`) and is matched by derivatives: one step per child element, with `minOccurs`/`maxOccurs` carried as counters in `CmRepeat`, so `maxOccurs="100000"` costs no more than `maxOccurs="2"`. Derivatives are nondeterministic (`MakeChoice` flattens and de-duplicates the union), and a state that grows past 64 alternatives gives "not implemented" instead of an answer. Unique Particle Attribution (`cos-nonambig`) is checked by a bounded search over derivative states, treating two particles as ambiguous if they are different particles that accept the same name from one state; a model needing more than 300 states is accepted unchecked. The validator walks the document with an explicit frame stack, so nesting depth cannot overflow the call stack (a 20,000-deep test covers it).

**Supported.** `xs:element` (global, local, `ref`, `default`, `fixed`, `nillable` read but not applied), `xs:attribute` and `use` (`optional`, `required`, `prohibited`), `xs:attributeGroup`, `xs:group`, `xs:sequence`, `xs:choice`, `xs:all`, occurrence ranges, empty, simple, element-only and mixed content, `xs:simpleContent` and `xs:complexContent` extension, `ID` uniqueness and `IDREF` resolution (XSD 1.1 allows several `ID` attributes and duplicate `ID` values on one element). Circular groups and attribute groups are errors (an attribute group may refer to itself in XSD 1.1), but a group may contain itself through an element's type.

**Still "not implemented" (slices 4b to 7).** `xs:any` and `xs:anyAttribute`, `substitutionGroup`, restriction of complex types and simple content, extension of `xs:anyType` or of an `xs:all` group, elements of type `xs:anyType` (no type given), `xsi:type`, `xsi:nil`, identity constraints, `block` and `final` on use, XSD 1.1 `openContent`, `defaultAttributes`, type alternatives, assertions and `targetNamespace` on a local element or attribute.

**Decisions to review.**

| Decision | Effect |
| --- | --- |
| UPA compares particles, not iterations | `(e+){2,}` is accepted, as the suite's `ctZ006` expects. |
| A complex content extension with no content of its own takes the base type's content type, including simple content | Matches `complex023`, `particlesZ031` and §3.4.2. |
| `length` with `minLength` or `maxLength` in one derivation step is an error in XSD 1.0 and 1.1 (slice 98), unless the facet repeats the base type's own value | `IDREFS_length006` and `NMTOKENS_length006` expect it valid (slice 36 makes them pass; see that section). |

**Known wrong verdicts.** About 120 in XSD 1.0 and 210 in XSD 1.1, all covered at the time by wildcard lines (listed by id since slice 98). The largest group, about 80 tests, is `MS-Regex`: the XSD pattern dialect differs from the F&O one (`^` and `$` are literals, no back-references, no reluctant quantifiers) and `XsdRegex` has no XSD mode yet. The rest are restriction and derivation checks (slice 4b), identity constraints, and ID and `xsi:` edge cases.

**Result.** XSD 1.0: 33,735 of 39,410 applicable tests pass, XSD 1.1: 34,323 of 41,614. The `SuiteTests` floors are 33,700 and 34,300.

## Phase 7, slice 4b-1: the pattern facet dialect

`XsdRegex.GetSchema(pattern, xsd11)` compiles a `pattern` facet in the XML Schema dialect (XSD 1.1 Part 2 Appendix G), reusing the F&O translator rather than forking it. It differs from the XPath dialect in four ways: `^` and `$` are ordinary characters, back-references and reluctant quantifiers (`*?`) are errors, and the match is anchored to the whole string by the compiled pattern itself. In XSD 1.0 only, a `-` inside a character class must be first, last, escaped or start a subtraction, so `[a-c-1-4]` is an error; XSD 1.1 allows it (`reG26` to `reG33`, `reH19` to `reH21`). `SchemaDocumentChecker` and `SimpleTypeValidator` use it.

**Result.** XSD 1.0: 33,817 of 39,410 pass (was 33,735); XSD 1.1: 34,390 of 41,614 (was 34,323). Known wrong verdicts drop from about 120 to 40 (1.0) and from about 210 to 141 (1.1). The `SuiteTests` floors are 33,800 and 34,380. Left over in `MS-Regex`: `\d` against Ethiopic and Tamil digits (`reS17`, `reS38`, `reT51`, `reZ004v`), which the suite classifies by an older Unicode version than the runtime's, and a few block-name and subtraction edge cases.

## Phase 7, slice 4b-2: wildcards and xs:anyType

`xs:any` and `xs:anyAttribute` are modelled as `Wildcard` (XSD 1.1 Part 1 §3.10). A namespace constraint is a kind (`Any`, `Not`, `Set`) and a set of namespace names, which keeps union and intersection exact: `##other` is `Not {targetNamespace, ""}`, as in both versions of the spec. `xs:anyType` is now a real type (mixed content of `xs:any` processed laxly, and `xs:anyAttribute` laxly), so an element with no `type` validates instead of being "not implemented".

**Content models.** A wildcard is a particle (`CmWildcard`) next to `CmElement`. The matcher steps by name over every particle that accepts it, so an ambiguous model is followed along all its paths. XSD 1.0 still checks Unique Particle Attribution, including element against wildcard and wildcard against wildcard. XSD 1.1 skips it, as Part 1 §3.8.6 no longer has it, and keeps Element Declarations Consistent. An element declaration is preferred to a wildcard when picking the declaration to validate against (§3.4.4).

**Attribute wildcards.** A type's complete wildcard is the intersection of its `xs:anyAttribute` and those of the attribute groups it uses (the local one's `processContents` wins); an extension unions it with its base's (§3.4.2.5.3). A `prohibited` attribute use is not among a type's uses, so a wildcard may still match that attribute, as `test71818` expects.

**Process contents.** `skip` leaves the element's subtree and an attribute unvalidated. `lax` validates against a global declaration if there is one. `strict` needs a declaration: with none, the instance is invalid, unless the document carries `xsi:schemaLocation` or `xsi:noNamespaceSchemaLocation`, which may name the schema that declares it, so the verdict is "not implemented".

**Still "not implemented".** `notNamespace` and `notQName` (XSD 1.1), `xsi:type`, `xsi:nil`, restriction of complex types, identity constraints, substitution groups, `xs:import`, `xs:include`, `xs:redefine`.

**Result.** XSD 1.0: 35,433 of 39,410 pass (was 33,817); XSD 1.1: 36,049 of 41,614 (was 34,390). Known wrong verdicts: 86 in 1.0 and 207 in 1.1, nearly all of them "expected invalid" for derivation checks and identity constraints that come later. The `SuiteTests` floors are 35,400 and 36,040.

## Phase 7, slice 6a: xs:include and xs:import

A schema is now assembled from several documents (XSD 1.1 Part 1 §4.2). `SchemaChecker.Check` reads every document, including those named by `schemaLocation`, through an `IResourceResolver`; the conformance harness allows only the suite's `xsd` directory, and without a resolver the checker allows only the directories of the documents it was given. It no longer opens files itself.

**Per-document context.** Each document has a `DocContext` holding its target namespace, `finalDefault`, `elementFormDefault`, `attributeFormDefault` and the namespaces it imports. A reference may name only the document's own namespace, an imported namespace or a built-in one (`src-resolve`). `xs:id` values are unique per document, not per schema.

**include.** The included document must have the includer's target namespace, or none: a document with none takes the includer's (a chameleon include, §4.2.3), and its unprefixed references follow. A document reached twice (include cycles) is read once. **import.** The document's namespace must equal the import's `namespace` (`src-import.3`) and may not be the importer's own (`src-import.1.1`). An import with no readable document leaves its namespace "unloaded": a reference into it is "not implemented", not an error, because an instance's `xsi:schemaLocation` may supply the schema.

**Still "not implemented".** `xs:redefine` and `xs:override` (the next slice), which also leave their namespace unloaded; `xsi:schemaLocation` hints.

**Result.** XSD 1.0: 35,783 of 39,410 pass (was 35,433); XSD 1.1: 36,404 of 41,614 (was 36,049). Known wrong verdicts: 90 in 1.0 and 213 in 1.1. The `SuiteTests` floors are 35,750 and 36,370.

## Phase 7, slice 6b: xs:redefine

`xs:redefine` (XSD 1.0 Part 1 §4.2.2) loads its document as an include does, then each redefining child replaces the component of that name in the symbol tables. A reference inside a redefinition to its own name denotes the component it replaces (`Original`), found by the nearest enclosing redefinition of that name, so redefinitions chain through several documents (`stZ033`). A redefinition must restrict or extend itself (`src-redefine.5`); a group or attribute group refers to itself at most once, with `minOccurs` and `maxOccurs` 1 for a group. A redefined group or attribute group with no self-reference must be a valid restriction of its original: that check is not written, so such a schema is "not implemented". Redefining something that does not exist is an error. `xs:override` (XSD 1.1) is still "not implemented".

**Result.** XSD 1.0: 35,877 of 39,410 pass (was 35,783); XSD 1.1: 36,498 of 41,614 (was 36,404). Known wrong verdicts: 90 and 214. The `SuiteTests` floors are 35,840 and 36,460.

## Phase 7, slice 7a: complex type restriction

`xs:complexContent` with `xs:restriction` (XSD 1.1 Part 1 §3.4.2.2) is modelled, with the constraints of §3.4.6 "Derivation Valid (Restriction, Complex)":

- **Base.** It must not be `final` for restriction, and must not have simple content. A restriction of `xs:anyType` needs no further check.
- **Attributes.** Each own use matches a base use (type validly derived, not less required, base `fixed` kept) or is allowed by the base wildcard; a required base use may not be dropped; the wildcard is a subset of the base's with the same or a stronger `processContents`. A base use the restriction does not mention is inherited; a `prohibited` use removes it.
- **Content.** The content type empty, mixed or element-only must fit the base's (a mixed restriction needs a mixed base). The particles are compared by **language inclusion**: `ContentModel.CheckRestriction` explores the derived and base models together, name by name, and fails if the derived model accepts a sequence the base does not (a wildcard stands for the names the base mentions in its namespaces and one name nothing declares). For each element name both models accept, the derived element's type must derive from the base's (simple types by `IsValidlyDerivedFrom`, which follows unions), `fixed` must be kept, it may not be nillable unless the base's is, and its `block` set must contain the base's. A model whose comparison needs more than 400 states or 200,000 characters of state is "not implemented".
- **Zero-occurrence particles.** A particle with `maxOccurs="0"` in a choice is dropped, not an empty alternative.

**Differences from XSD 1.0.** XSD 1.0 defines "Particle Valid (Restriction)" structurally (recursion over groups with cardinality rules), which rejects some restrictions whose language is contained in the base's, for example `particlesHb008` and `particlesZ023`. The check here is the language test that XSD 1.1 states. XSD 1.0 tests that expect such schemas to be invalid are wrong verdicts, listed by id in `tests/expected-failures.txt`. (Since slice 100 XSD 1.0 also applies the structural rules.)

**Substitution groups.** A restriction that fails the check in a schema with any `substitutionGroup` is "not implemented", because a base element may be restricted by a member of its group.

**Still "not implemented".** `xs:simpleContent` restriction, `xs:openContent`, assertions.

**Result.** XSD 1.0: 37,052 of 39,410 pass (was 35,877); XSD 1.1: 37,724 of 41,614 (was 36,498). Known wrong verdicts: 115 in 1.0 and 234 in 1.1 (up from 90 and 214; the increase is the structural-rule cases above). The `SuiteTests` floors are 37,000 and 37,670.

## Phase 7, slice 8: xsi:type and xsi:nil

**Types by name.** `CompiledSchema` now records the named top-level simple and complex types (the ones left in the symbol table after `xs:redefine`), so `xsi:type` can find them. A complex type remembers how it derives from its base (`DerivedBy`) and its `block` (`Block`, with `blockDefault`).

**xsi:type** (XSD 1.1 Part 1 §3.3.4.3 "Type Derivation OK"). The QName is resolved in the element's scope: the built-in types, the schema's named types and `xs:anyType`. The type must be derived from the declared type: a complex type by walking `Base`, a simple type by `IsValidlyDerivedFrom`. A derivation step is blocked if the element's `block` or the declared type's `block` contains its method (the intermediate types' `block` is not consulted; `combined/005` expects this). An abstract type named is invalid. An element with no declaration, in a wildcard or at the root, is validated against the type `xsi:type` names. A name that no type of the schema has is invalid, unless the document has `xsi:schemaLocation`, which may supply the schema.

**xsi:nil** (§3.3.4.3 clause 3). The value must be a boolean. An element that is not nillable may not carry `xsi:nil` at all, even `xsi:nil="false"` (`nillable00201m2_n`); a nil element has no character or element children and no `fixed` value constraint. The type's attributes are still checked.

**Abstract elements** matched by name in a content model are now invalid (`elemO001`); before, only a root was checked.

**Still "not implemented".** Substitution groups (an abstract head's members), identity constraints, type alternatives.

**Result.** XSD 1.0: 37,241 of 39,410 pass (was 37,052); XSD 1.1: 37,934 of 41,614 (was 37,724). Known wrong verdicts: 120 and 244. The `SuiteTests` floors are 37,200 and 37,890.

## Phase 7, slice 9: substitution groups

A global element may name a head in `substitutionGroup` (XSD 1.0 one name, XSD 1.1 a list; XSD 1.1 Part 1 §3.3.2). The head is filled in first, so a cycle through the heads is an error (`e-props-correct.3`); an element with no type takes its head's. `ComputeSubstitutionGroups` checks each member's type against its head's, honouring the head's `final` (`e-props-correct.4`, `TypeDerivation.Check` with `useTypeBlock` off), and then gives every head its `Members`: every element that reaches it through any chain of heads, unless the head's `block` has `substitution`, or its `extension` or `restriction` forbids the member's type (with the head type's own `block`) (§3.3.6).

**Content models.** An element particle accepts its own name and its members' (`ElementDeclaration.Matches`), the matcher finds the member's declaration to validate against, Unique Particle Attribution compares the whole name sets, and the restriction check compares by them too. An abstract head is never itself valid in an instance, but its members are. The "restriction in a schema with substitution groups" caveat from slice 7a is gone.

**TypeDerivation** now holds "Type Derivation OK" for both `xsi:type` and substitution. A complex type with simple content stands for the simple type it extends or restricts; for `xs:anyType`, a blocked `restriction` rules out every simple type.

**Missing head.** A head that no document declares is not an error until used, as for a missing type (`missing001`): the element is just left unmodelled.

**Known wrong verdicts.** `stZ047` and `stZ055` report `e-props-correct.4` because the member's type restricts simple content, which is not modelled yet (it will be "not implemented" once it is).

**Result.** XSD 1.0: 37,602 of 39,410 pass (was 37,241); XSD 1.1: 38,348 of 41,614 (was 37,934). Known wrong verdicts: 123 and 263. The `SuiteTests` floors are 37,550 and 38,300.

## Phase 7, slice 10: simple content restriction

`xs:simpleContent` with `xs:restriction` (XSD 1.1 Part 1 §3.4.2.2) restricts the simple content of a complex base. `BuildRestriction` takes the base's simple content as its base (`contentBase`) and reads the optional `xs:simpleType` child and the facets as for a simple type restriction; the attribute children are read as for a complex content restriction, and `CheckAttributeRestriction` applies the same attribute rules (§3.4.6 clause 2 to 4). The base must be a complex type with simple content; a base that is a simple type is an error, and one with mixed content and an emptiable particle is "not implemented". A restriction of `xs:anySimpleType` is still "not implemented" (as for simple types), so the type is left with simple content that is not modelled; `TypeDerivation` says nothing about such a type, which fixes `stZ047` and `stZ055`.

**Result.** XSD 1.0: 37,684 of 39,410 pass (was 37,602); XSD 1.1: 38,439 of 41,614 (was 38,348). Known wrong verdicts: 126 and 268. The `SuiteTests` floors are 37,640 and 38,390.

## Phase 7, slice 11: identity constraints

`xs:unique`, `xs:key` and `xs:keyref` (XSD 1.1 Part 1 §3.11). Schema side: `selector` and `field` are parsed by `IdentityXPath` into the XPath subset of §3.13.1 (`.//` prefix, child steps, `.`, `*`, `prefix:*`, a final `@name`, unions with `|`, the `child::` and `attribute::` axes, whitespace between tokens). Names, `refer` and field counts are checked, and `xpathDefaultNamespace` is honoured in 1.1. `xs:key ref` and so on (XSD 1.1 `ref`) is still "not implemented".

Instance side: each constraint is evaluated when its element ends (keyrefs after keys and uniques). Selected elements are those that were assessed; elements inside a skip wildcard are ignored, and any other selected element that was not assessed makes the instance undecided. A field with several nodes is invalid (duplicate nodes from a union count once). Defaulted attributes contribute their default. Values are compared by value in the same primitive type (QNames by expanded name; in XSD 1.1 a one-item list equals its item). Differences from the specification: descent into undeclared lax content is not modelled, and a keyref only sees keys of scopes that enclose or equal its own.

**Result.** XSD 1.0: 38,855 of 39,410 pass (was 37,684); XSD 1.1: 39,690 of 41,614 (was 38,439). Known wrong verdicts: 130 and 273. Floors: 38,800 and 39,640.

## Phase 7, slice 12: wildcard notNamespace and notQName

XSD 1.1 `notNamespace` is a "not" namespace constraint; `notQName` is a set of disallowed expanded names kept on `Wildcard.DisallowedNames`. `Allows(ns, local)` applies both. Union keeps a name disallowed only when neither wildcard allows it, intersection keeps both sets, and subset needs every name the other disallows to be disallowed here (§3.10.6). The restriction check tests each disallowed name as its own symbol. `namespace` with `notNamespace`, `##other` in `notNamespace`, and a `notQName` name the namespace constraint excludes anyway (§3.10.6.1 rule 4) are errors. `##defined` and `##definedSibling` are still "not implemented".

**Known wrong verdicts.** `wild047`, `wild049` and `wild050` (a sequence restricting an `xs:all` that has an element and a wildcard) are called invalid: the restriction check pairs a derived wildcard with the base's element when a name matches both.

**Result.** XSD 1.1: 39,850 of 41,614 pass (was 39,690); XSD 1.0 is unchanged at 38,855. Known wrong verdicts: 130 and 275. The XSD 1.1 floor is 39,800.

## Phase 7, slice 13: xs:override and dangling type references

`xs:override` (XSD 1.1 Part 1 §4.2.5). The overridden document and the documents it includes are registered with the overriding components' names held back (`_overridden`); each override child is then indexed in their place, but only when it replaced something (`_overrideMatched`), so a child that overrides nothing is ignored and a reference to it dangles (`over026`). With nested overrides the outer one wins. An override of a document that is loaded another way as well is "not implemented". Redefinition's self-reference rules do not apply.

A type reference on an element or attribute that names no component is now an error (`src-resolve`); it used to be tolerated, which made `over026` and `idB005` wrong.

**Result.** XSD 1.0: 38,857 of 39,410 pass (was 38,855); XSD 1.1: 39,926 of 41,614 (was 39,850). Known wrong verdicts: 126 and 268. The XSD 1.1 floor is 39,880.

## Phase 7, slice 14: open content

`xs:openContent` and `xs:defaultOpenContent` (XSD 1.1 Part 1 §3.4.2, §3.4.6). A complex type has an optional `Open` (mode and wildcard). It comes from the explicit `xs:openContent` (`mode="none"` removes it) or, failing that, from the schema document's `defaultOpenContent` when the type has content or the default has `appliesToEmpty`; a type declared in an `xs:override` sees the overridden document's default. An extension's open content is the union of its own and its base's, and it is an error to extend interleave open content with a suffix one. A restriction's open content must be a subset of its base's; the suffix-to-interleave rule is waived when the restriction has an empty particle. A restriction that adds open content to a type with none, or restricts a type that has some, is "not implemented" (the content-model comparison does not model open content).

Instance validation: a child the content model does not accept, but the open wildcard allows, is open content. Regular particles take precedence, so overlap between the model and the wildcard is not an error. In suffix mode open content is accepted only once the model is complete, and no model element may follow it.

**Result.** XSD 1.1: 40,066 of 41,614 pass (was 39,926); XSD 1.0 is unchanged. Known wrong verdicts: 126 and 268. The XSD 1.1 floor is 40,020.

## Phase 7, slice 15: type alternatives

`xs:alternative` (XSD 1.1 Part 1 §3.12). The tests are XPath 2.0, compiled once by `SchemaXPath` on the shared expression engine (`XmlZoat.Expressions`; the schema layer already sits above it) against the in-scope namespaces of the `xs:alternative` and its `xpathDefaultNamespace`. A static error makes the schema invalid; a compile failure that is not an XPath static error is "not implemented". Each alternative's type must derive from the declared type (`xs:error` derives from everything), and only the last alternative may omit `test`.

At validation, when an element is entered, the first alternative whose test holds gives its type, else the default alternative, else the declared type. `xsi:type` is then checked against that type. The tree a test sees is the element and its attributes without children, as a parentless element annotated `xs:untyped`, with its base URI; a dynamic error in a test counts as false, and any other failure leaves the instance undecided. Inheritable attributes (`inheritable` on a declaration, overridden by the use; a non-inheritable attribute does not hide an inherited one) are added to the tree when the element does not carry one itself. A restriction must keep a use's inheritability, and `inheritable` must be a boolean.

**Known wrong verdicts.** Element Declarations Consistent is not checked for type tables (`wild078`, `wild079`, `wild081`), the conditional type substitutable rule for substitution group members (`cta0043`) is not checked, and `cta0021`, `cta0022` and `cta0024` need the instance's base URI, which the harness does not give the validator.

**Result.** XSD 1.1: 40,200 of 41,614 pass (was 40,066); XSD 1.0 is unchanged. Known wrong verdicts: 126 and 275. The XSD 1.1 floor is 40,150.

## Phase 7, slice 16: assertions

`xs:assert` on complex types and the `xs:assertion` facet (XSD 1.1 Part 1 §3.13, Part 2 §4.3.13), on the same `SchemaXPath` as type alternatives. `$value` is declared in every assertion.

- **Facet.** `$value` is the typed value of the simple type; for a list it is the sequence of item values. A QName, NOTATION or union-of-list value cannot be passed yet, so the instance is "not implemented" rather than guessed.
- **`xs:assert`.** A type's assertions are those of its base types (base first) then its own, run when the element is complete. The context is the element and its whole subtree as a parentless tree whose root is annotated `xs:anyType`; descendants carry the built-in type code of their simple type, so `@min le @max` compares numbers. `$value` is the typed value for simple content, and the empty sequence otherwise. A subtree with a list, union, QName or NOTATION typed node, or a nilled element, makes the instance "not implemented". Attributes added by defaults are not in the tree. A dynamic error in a test is false.
- **Core change.** Atomizing an element or attribute that carries a built-in atomic type annotation now casts its string value to that type (`Sequences.Atomize`); before, only ID, IDREF and ENTITY attributes did. Only schema-validated trees carry such annotations.
- **Also.** A list item type or union member of `xs:anyAtomicType` is an error in 1.1 (`simple052`, `simple053`), and two element particles of one name must have alike type tables (`cta9009err`, `cta9010err`; the tests are compared as text).

**Known wrong verdicts.** A wildcard matching a global element with a different type table (`wild078`, `wild079`, `wild081`) is not checked.

**Result.** XSD 1.1: 40,470 of 41,614 pass (was 40,200); XSD 1.0 unchanged. Known wrong verdicts: 126 and 275. The XSD 1.1 floor is 40,420.

## Phase 7, slice 17a: references to xml and xsi attributes

`ref="xml:lang"` and the other attributes of the `xml` and `xsi` namespaces no longer stop the schema as "not implemented" (XSD 1.1 Part 1 §3.2). When a schema imports a document that declares the attribute, that declaration is used; otherwise `BuiltInAttributes` supplies one: `xml:lang` (`xs:language`), `xml:space` (`xs:NCName`), `xml:base` (`xs:anyURI`), `xml:id` (`xs:ID`), `xsi:type` (`xs:QName`), `xsi:nil` (`xs:boolean`), `xsi:noNamespaceSchemaLocation` (`xs:anyURI`) and `xsi:schemaLocation` (`xs:anySimpleType`). A use of `xsi:type` or another `xsi` attribute that is `required` is now satisfied by the attribute on the instance (`complex009`, `complex010`).

**Approximations.** `xml:lang` is `xs:language` only: the real declaration is also a union with the empty string, and `xml:space` omits its `default`/`preserve` enumeration. `xsi:schemaLocation` is not a list of `xs:anyURI`. None of the suite tests tell these apart yet.

**Harness fixtures.** `xsts.xsd`, which the 92 `introspection` tests validate the suite catalogs against, imports `xlink.xsd` and `xml.xsd` from W3C URLs that the suite does not ship. `MappedResourceResolver` in the XSD harness serves those two URLs from `tests/XmlZoat.Conformance/Fixtures/xlink.xsd` and `xml.xsd`, and passes every other request to the file-system resolver, so the tests need no network and the library resolver is unchanged. **The fixtures are hand-written, modelled on the W3C documents, and are not part of the pinned suite.** `xlink.xsd` declares only the global attributes (not the attribute groups or element types), and `xml.xsd` declares `lang`, `space`, `base`, `id` and the `specialAttrs` group; compare them with the originals before reading too much into a pass.

## Phase 7, slice 17b: schema location hints

`xsi:schemaLocation` and `xsi:noNamespaceSchemaLocation` on an instance (XSD 1.1 Part 1 §4.3.2). `InstanceSchemaHints.Collect` gathers the locations from every element, in document order and resolved against the instance's URI, and `SchemaChecker.CheckForInstance` reads each `file:` document through the `IResourceResolver` and checks it together with the test's own schema documents. The namespace half of a `schemaLocation` pair is not compared with the document's target namespace: the pair is a hint, and the document's own `targetNamespace` decides.

- **Followed.** When every hint names a document the resolver opened (or one the schema already has), `CompiledSchema.HintsFollowed` is set, and an element, attribute or `xsi:type` with no declaration is then invalid; before, it was "not implemented" because a hint might have declared it. A hint the resolver cannot open (a missing file, or a non-`file:` URI) leaves the old behaviour.
- **Hints ignored.** If the schema with the hints is not valid, the result is the schema without them, because a processor may ignore hints. The exception is an instance whose only schema comes from hints: then an invalid hinted schema makes the instance invalid (`addB063`, a hint to a document that is not well-formed).
- **XSD 1.0 and conflicting hints.** In XSD 1.0 an instance whose hints give one namespace two different documents (a later xsi:schemaLocation for a namespace already in use) is invalid; XSD 1.1 merges them. ddB156 and ddB158 expect exactly this. **The rule is inferred from those two tests; it has not been checked against the XSD 1.0 text**, so read it as provisional (CompiledSchema.ConflictingHintNamespace).
- **No schema at all.** An instance with no schema documents and no hints is assessed against the built-in types alone, so its root element has no declaration and is invalid unless `xsi:type` names a built-in type.
- **Also.** `xsi:nil` on an element that is validated by `xsi:type` alone, with no element declaration, has no effect and no longer makes the element invalid (`elemZ033b`). The root-element check for undeclared names now asks whether the instance has hints, not whether it has any `xsi:` attribute, which cleared the `attMd` tests that carry a mis-cased `xsi:Type`.

**Known gaps.** Hints with a non-`file:` URI are not fetched (nothing is fetched without a resolver that allows it), and one strict-wildcard test (`A schema location hint may decide this element`) is still undecided.

**Result.** XSD 1.1: 40,683 of 41,614 pass (was 40,602 after 17a); XSD 1.0: 39,032 of 39,410 (was 38,955). Slice 17 as a whole: +213 in XSD 1.1 and +175 in XSD 1.0. Known wrong verdicts: 126 in XSD 1.0 (unchanged) and 273 in XSD 1.1 (was 275). The floors are 40,630 and 38,980.

## Phase 7, slice 18: `notQName` with `##defined` and `##definedSibling`

XSD 1.1 Part 1 §3.10.1 ({disallowed names} keywords `defined` and `sibling`), §3.10.4.1 (Item Valid (Wildcard)) and §3.10.6.2 (Wildcard Subset, items 2 and 3).

- **`##defined`.** A wildcard that carries it disallows every name with a top-level declaration in the schema: element declarations for `xs:any`, attribute declarations for `xs:anyAttribute`. The wildcard looks the name up in the compiled schema at match time, so declarations in any schema document of the set count.
- **`##definedSibling`.** Allowed on `xs:any` only (an error on `xs:anyAttribute`). It disallows every element declared in the content model of the type that holds the wildcard, directly, in nested model groups or as a substitution group member. A type that extends another has its own model, so the base's wildcards see the added elements too. `ContentModel.Build` gives each such wildcard the list of declarations. The wildcard of a type's open content gets the same list (`ContentModel.EffectiveOpenWildcard`).
- **Derivation.** A restricting or extending wildcard must disallow each keyword that its base's wildcard disallows (§3.10.6.2 items 2 and 3). The restriction check compares the keywords directly, since the names it tests do not include every top-level declaration.
- **Union and intersection.** I did not read §3.10.6.3 item 2 or §3.10.6.4 (the text was cut off in the copy I fetched), so these follow from the meaning of the operation and are provisional. An intersection keeps a keyword if either wildcard has it, because a name is allowed only when both allow it. A union keeps a keyword only if both do. I have not checked which suite tests exercise them.
- **Not modelled.** Unique Particle Attribution and the overlap test treat a wildcard as if the keywords were absent (the spec text for these constraints does not mention them), so a model can be reported ambiguous that a processor using the keywords would accept.

**Result.** XSD 1.1: 40,780 of 41,614 pass (was 40,683); XSD 1.0 is unchanged at 39,032 (the keywords are XSD 1.1 only). No test that passed before fails now. Known wrong verdicts are unchanged: 126 in XSD 1.0 and 273 in XSD 1.1. No `notQName` failures are left in either suite. The XSD 1.1 floor in `SuiteTests` is now 40,730.

## net48 conformance fixes

Two tests behaved differently on net48 and net8.0.

- **`xslt/xslt20/format-number/format-number-044`.** `ExactDecimal.FromDouble` formatted with `ToString("R")`, which on .NET Framework gives 17 significant digits where the shortest round-trip has 16 (`1E100 div 3`). It now uses the `FloatingPoint.ToShortestRoundTrip` shim. This was a bug, not a deviation, and the test passes on both runtimes.
- **`xinclude/xinclude10/Elliotte-Rusty-Harold/harold-79`.** EBCDIC needs a code page encoding. .NET Framework includes it and net8.0 does not (design.md Section 1: no runtime dependency for it), so the test passes on net48 and fails on net8.0. This is a platform difference. `tests/expected-failures.txt` lists it as `@net8.0 …`: the optional `@net8.0` or `@net48` prefix makes an entry apply only on that runtime, so net48 does not report an unexpected pass.

`Grouping.cs` and `Keys.cs` also call `ToString("R")` directly, to build grouping and key strings. They were left alone, since only equality of the strings matters there.

## Phase 7, slice 19: `defaultAttributes` and `defaultAttributesApply`

XSD 1.1 Part 1 §3.4.2.4 (Mapping Rule for Attribute Uses Property) and §3.4.2.5 (Mapping Rule for Attribute Wildcard Property).

- **Rule.** When the schema document has `defaultAttributes`, a complex type gets that attribute group as if it had an `xs:attributeGroup` reference to it after its other attribute children, unless the type has `defaultAttributesApply="false"`. This holds for simple content, complex content (extension and restriction) and the shorthand form alike. The group's uses and its wildcard are collected like any other group reference, so the wildcard joins the type's complete wildcard and an extension or restriction combines the result with the base type as before. `AddDefaultAttributeGroup` does this at the five places that collect a type's attribute children.
- **`xs:override`.** A type that an `xs:override` replaces uses the `defaultAttributes` of the overridden document, not the overriding one (`open045`, `s3_4_2_4ii08`). The code reuses `DefaultsContext`, which already does this for `defaultOpenContent`.
- **Checks.** `defaultAttributesApply` must be a boolean. Both attributes are XSD 1.1 only.
- **Not modelled.** I could not read the spec's definition of `defaultAttributes` on `xs:schema` (§3.17.2) or the `ct-props-correct` rule on duplicate attribute uses, so how it behaves with `xs:redefine` is inferred. A `defaultAttributes` name that is not an attribute group is reported only when a complex type in the document uses it.

**Result.** XSD 1.1: 40,737 of 41,614 pass (was 40,683); XSD 1.0 is unchanged at 39,032. No test that passed before fails now, and the known wrong verdicts are unchanged (126 in XSD 1.0, 273 in XSD 1.1). No `defaultAttributes` failures are left. The XSD 1.1 floor in `SuiteTests` is now 40,730.

## Phase 7, slice 20: conditional inclusion (`vc:` attributes)

XSD 1.1 Part 1 §4.2.2. `ConditionalInclusion.Apply` runs at the start of `RegisterDocument`, so it is the first pre-processing step of every schema document (the primary documents, includes, imports, redefines and overrides). A document of the caller's that uses the versioning namespace is copied first, so the caller's `XDocument` is not changed.

- **Version.** The processor's version V is 1.1 for an XSD 1.1 check and 1.0 for an XSD 1.0 check. The suite expects this (`vc001`: an `xs:assert` under `vc:minVersion="1.1"` is ignored in 1.0). `vc:minVersion` is inclusive, `vc:maxVersion` exclusive.
- **Lists.** `vc:typeAvailable` and `vc:facetAvailable` remove the element if any listed name is unknown; `vc:typeUnavailable` and `vc:facetUnavailable` remove it only if every listed name is known, so an empty `Unavailable` list always removes it. Prefixes resolve in the scope of the element that carries the attribute.
- **Known names.** Types are the built-in types of the version (so `xs:error`, `xs:dateTimeStamp` and the two duration types are XSD 1.1 only, and `xs:precisionDecimal` is left out of XSD 1.0), plus `xs:anyType`. A type in any other namespace is never known. Facets are the twelve of XSD 1.0, plus `xs:assertion` and `xs:explicitTimezone` in XSD 1.1.
- **Root.** If the `xs:schema` element's own condition fails it keeps only `targetNamespace`, `vc:minVersion` and `vc:maxVersion`, and loses its children.
- **Errors.** In XSD 1.1 a malformed value (not an `xs:decimal`, or a list that is not QNames in scope) is a schema error; the element stays. XSD 1.0 does not detect it (`vc902`, `vc903`) and leaves the element in place. Retained elements keep their `vc:` attributes.
- **Unverified.** The spec does not say which types and facets a processor "automatically knows", so the lists above follow the suite's tests and the datatypes this library implements. Unknown `vc:` attributes are ignored.

**Result.** XSD 1.1: 40,745 of 41,614 pass (was 40,683); XSD 1.0: 39,047 of 39,410 (was 39,032). No test that passed before fails now, and the known wrong verdicts are unchanged (126 in XSD 1.0, 273 in XSD 1.1). The 8 `VC-saxonica` tests left in XSD 1.1 now fail on a different gap, assertions that need typed values the validator cannot annotate yet. The floors in `SuiteTests` are now 39,000 (XSD 1.0) and 40,730 (XSD 1.1).

## Phase 7, slice 21: restriction check for redefined groups and attribute groups

A redefined `xs:group` or `xs:attributeGroup` that does not refer to itself used to report "not implemented". It must instead restrict the component it replaces (XSD 1.0 Part 1 §4.2.2, src-redefine.6.2.2 and 7.2.2).

- **Groups.** The redefinition and the original are each wrapped as a particle with `minOccurs` and `maxOccurs` 1 and compared with `ContentModel.CheckRestriction`, the check that complex type restriction uses (slice 7a), with the same `PairRestricts` for element and wildcard pairs.
- **Attribute groups.** `CheckAttributeRestriction` now takes the base uses and wildcard directly, so complex types and attribute groups share it. A restricted complex type inherits the base attributes it does not mention; an attribute group does not, so a required attribute the original has must be repeated as required in the redefinition.
- **One redefinition per name.** Redefining the same name twice in one `xs:redefine` is an error (`sch-props-correct.2`). Before, the second silently replaced the first.

**Known wrong verdict.** `MS-Schema2006-07-15/schL5` in XSD 1.0 now reports "valid" where the suite expects "invalid". It redefines an `xs:all` group with the same elements in a different order. XSD 1.0 compares `xs:all` particles by an order-preserving mapping, while the comparison here is by accepted sequences, which is the XSD 1.1 rule (the suite marks the test valid in 1.1). I have not checked how many of the existing XSD 1.0 wrong verdicts share this cause. It is listed by id in `tests/expected-failures.txt`.

**Not covered.** `schU3.i`, `schU4.i` and `schU5.i` are instance tests whose schema is now correctly found invalid, and they still report "not implemented" because the instance harness does not decide an invalid schema. The 10 or so tests of `xs:redefine` whose document cannot be read stay undecided (slice 6).

**Result.** XSD 1.1: 40,939 of 41,614 pass (was 40,896 on `develop`); XSD 1.0: 39,089 of 39,410 (was 39,047). Wrong verdicts: 273 in XSD 1.1 (unchanged) and 127 in XSD 1.0 (was 126, the `schL5` above). The floors in `SuiteTests` are now 39,080 (XSD 1.0) and 40,930 (XSD 1.1). Measured on net8.0 only.

## Phase 7, slice 22: extension that involves an `xs:all` group

A complex content extension whose base or extension content is an `xs:all` group used to report "not implemented". It follows XSD 1.1 Part 1 §3.4.2.3.3 clause 4.2.3 and XSD 1.0 Part 1 §3.8.6 (All Group Limited).

- **XSD 1.1, `xs:all` extends `xs:all`.** The two groups combine into one `xs:all` with the base's particles followed by the extension's, and the extension's `minOccurs` and `maxOccurs` 1 (clause 4.2.3.2). The names of the two groups must not overlap: elements, substitution group members and wildcards are all compared, so `all302`, `all303` and `all305` are invalid. The check is deferred until substitution groups are computed.
- **Mixed.** The existing rule that both types are mixed or both are element-only still applies.
- **Any other mix is invalid.** An `xs:all` cannot sit inside the sequence that an extension otherwise makes, so a sequence extending an `xs:all`, an `xs:all` extending a sequence and, in XSD 1.0, an `xs:all` extending an `xs:all` are all errors (cos-all-limited).
- **Empty groups.** A base group with no particles counts as empty content (§3.4.2.3.3 "explicit content is empty"). A mixed base with empty content has an empty sequence as its particle, so an `xs:all` extension of it is invalid (`all308`, which the suite marks invalid; the test's own comment says Saxon accepts it).

**Inferred, not read.** The spec fetch could only quote 125 characters per passage, so the clause text is partly paraphrased. Two details come from the tests, not the text: that the base's and the extension's `minOccurs` must be equal (`all313` is invalid, `all314` valid, with 1 and 0 against 0 and 0), and that `maxOccurs` must be 1 on both. Whether an extension with a smaller `minOccurs` than the base, or the reverse, is valid in other cases, I have not established.

**Result.** XSD 1.1: 40,994 of 41,614 pass (was 40,939); XSD 1.0: 39,102 of 39,410 (was 39,089). No test that passed before fails now, and the wrong verdicts are unchanged (273 in XSD 1.1, 127 in XSD 1.0). No test reports "extension involving an xs:all group" any more. The floors in `SuiteTests` are now 39,095 (XSD 1.0) and 40,985 (XSD 1.1). Measured on net8.0 only.

## Phase 7, slice 23: restriction of a type with open content

A restriction whose base or own type has open content used to report "not implemented". It is now compared by what each type accepts, as XSD 1.1 Part 1 §3.4.6.4 (Content Type Restricts) does, with the open content part of what is accepted (§3.4.4.3).

- **Suffix open content** is added to the content model as a trailing `wildcard*`.
- **Interleaved open content** may take any element at any point without moving the model on. `ContentModel.CheckRestriction` takes an optional interleaved wildcard for each side, adds it to the particles that can come next, and keeps the old state as an alternative after an element it accepts.
- **Added open content.** A restriction that adds open content to a base without it is judged the same way, so it is invalid unless the base's content already covers it (`open016.bad` against `open022`). The old "not implemented" for this case is gone.
- **`processContents`** of the open wildcards is compared by the existing wildcard-pair check.
- **Mode and namespace rules.** The two checks from the earlier slice (a suffix base may not become interleaved unless the content is empty, and the derived wildcard must be a subset) stay as they were.

**Known wrong verdict.** `Complex/complex018` (XSD 1.1) now reports "valid" where the suite expects "invalid". The base has `##any` open content and an optional element; the restriction has `##other` open content and no content model. The suite's note is "See spec bug 16786". I read the spec's content-type clauses (through a summary that could only quote short passages) and found nothing that makes this invalid, so I do not know the rule. It is covered by the `xsd/xsd11/*` wildcard in `tests/expected-failures.txt`.

**Approximations.** For a derived wildcard that the base can match both as a particle and as interleaved open content, the pair check uses the base's open wildcard (otherwise `s3_4_1v05` is wrongly invalid). A derived element that could also be taken by the derived open wildcard is checked only against the element. Suffix open content is a plain trailing `wildcard*`, so the "no path in the particle" condition of §3.4.4.3 clause 2 is not enforced.

**Result.** XSD 1.1: 41,022 of 41,614 pass (was 40,994); XSD 1.0 is unchanged at 39,102. No test that passed before fails now. Wrong verdicts: 274 in XSD 1.1 (was 273, `complex018`) and 127 in XSD 1.0. No test reports "restriction of a type with open content" any more. The XSD 1.1 floor in `SuiteTests` is now 41,015. Measured on net8.0 only.

## Phase 7, slice 24: `enumeration` of QNames and NOTATIONs

The instance validator reported "a constraint the validator does not model yet" for any value of a type whose `enumeration` facet lists `xs:QName` or `xs:NOTATION` values, or lists of them. Such a value is now compared by expanded name (`{namespace}local`, XSD 1.1 Part 2 §3.3.18 and §4.3.5).

- **Facet values** are resolved when the schema is compiled, against the namespaces in scope at the `xs:enumeration` element: `SchemaDocumentChecker.ExpandedNames` stores the result in the new `FacetSet.EnumerationQNames`, one array per enumeration value. An unprefixed name takes the default namespace in scope there; an unbound prefix is a null entry that matches nothing.
- **Instance values** are resolved against the instance's own namespaces, so the prefix does not matter, only the namespace and local name.
- **Lists** compare item by item, in order.
- **Not covered.** Unions with a QName member are not handled by this change (the facet is only recorded for atomic and list types), and I have not tested what they report.

**Result.** XSD 1.1: 41,092 of 41,614 pass (was 41,022); XSD 1.0: 39,168 of 39,410 (was 39,102). No test that passed before fails now, and the wrong verdicts are unchanged (274 in XSD 1.1, 127 in XSD 1.0). No test reports the "does not model yet" message any more. The floors in `SuiteTests` are now 39,160 (XSD 1.0) and 41,085 (XSD 1.1). Measured on net8.0 only.

## Phase 7, slice 25: `targetNamespace` on local elements and attributes (XSD 1.1)

A local `xs:element` or `xs:attribute` with a `targetNamespace` attribute used to report "not implemented". It now takes that value as the namespace of the declaration, in place of the schema's target namespace and the `form` rules (XSD 1.1 Part 1 §3.3.2 and §3.2.2).

- **Allowed when** `ref` and `form` are absent (a `form` is a schema error), and either the value equals the schema's own `targetNamespace`, or the declaration is inside an `xs:restriction` (complex or simple content) whose `base` is not `xs:anyType`. Anything else (an extension, a bare complex type, an attribute group, a restriction of `xs:anyType`) is a schema error. The two rules are inferred from the suite's descriptions (`s3_2_3si01` to `si09`, `target002`, `target004`), because the spec could only be read through a short-quote summary. They agree with every test in the suites.
- **Restriction checking** needed no change: the derived particle and attribute carry the new namespace and are compared with the base's wildcard as before.
- **XSD 1.0** still rejects the attribute as an unknown attribute.

**Result.** XSD 1.1: 41,124 of 41,614 pass (was 41,092), and wrong verdicts fall from 274 to 272. XSD 1.0 is unchanged (39,168; 127). No test that passed before fails now, and no test reports "targetNamespace (Phase 7" any more. The XSD 1.1 floor in `SuiteTests` is now 41,115. Measured on net8.0 only.

## Phase 7, slice 26: `ref` on `xs:unique`, `xs:key` and `xs:keyref` (XSD 1.1)

An identity constraint with a `ref` used to report "not implemented". The reference now adds the named constraint to the referring element declaration (XSD 1.1 Part 1 §3.11.3).

- **Resolved late.** References are resolved at the start of keyref resolution, once every named constraint of every loaded document is known, so a reference may come before the constraint it names.
- **Same constraint, new scope.** The referring element evaluates the one constraint object against its own subtree. The validator keeps its key tables per scope element and constraint, so the original element and the referring one do not share rows.
- **Errors.** A `ref` with a `name`, a `refer`, a selector or a field, or any child but an annotation; a name that no constraint has; and a constraint of another kind (`<key ref>` naming a unique or a keyref, and so on) are schema errors (`src-identity-constraint.2.1`, `.2.2`, `src-resolve`). The error codes are my labels; the suite checks only the verdict.
- **Not covered.** A reference to a constraint in a document that is not loaded is reported as not supported. I have not tested a reference across `xs:import`.

**Result.** XSD 1.1: 41,155 of 41,614 pass (was 41,124). XSD 1.0 is unchanged (39,168). No test that passed before fails now, the wrong verdicts are unchanged (272 and 127), and no test reports "ref (XSD 1.1" any more. The XSD 1.1 floor in `SuiteTests` is now 41,145. Measured on net8.0 only.

## Phase 7, slice 27: restriction of `xs:anySimpleType`

A restriction whose base was `xs:anySimpleType` used to report "not implemented". It now has a verdict.

- **A simple type** (`<xs:simpleType><xs:restriction base="xs:anySimpleType">`, with or without facets) is a schema error in both versions: `xs:anySimpleType` has no variety, so cos-st-restricts.1 cannot hold (`stZ005`, `stZ006`, `stZ011`, `addB110`, `addB111`).
- **The simple content of a complex type** that extends `xs:anySimpleType`:
  - XSD 1.0: a restriction with no facets is valid and keeps `xs:anySimpleType` as the content type (`stZ007`, `stZ047`, `stZ055`, with instances). A restriction with a facet is a schema error (`stZ010`).
  - XSD 1.1: any such restriction is a schema error (`stZ007`, `stZ047`, `stZ055`).
  - **Inferred.** I could not read the clause behind the XSD 1.1 verdict through the spec summaries I can get, so the rule is inferred from those tests, and the error codes in the messages are my labels. The code comment says so.
- **Still not implemented.** Restriction of `xs:anyAtomicType` and of `xs:error` (XSD 1.1) are unchanged.

**Result.** XSD 1.0: 39,180 of 39,410 pass (was 39,168). XSD 1.1: 41,165 of 41,614 (was 41,155). No test that passed before fails now, the wrong verdicts are unchanged (127 and 272), and no test reports "restriction of xs:anySimpleType" any more. The floors in `SuiteTests` are now 39,172 (XSD 1.0) and 41,155 (XSD 1.1). Measured on net8.0 only.

## Phase 7, slice 28: `xs:simpleContent` restriction of a mixed type

A simple-content restriction whose base is a mixed complex type used to report "not implemented". It is now built the same way as a restriction of simple content (XSD 1.1 Part 1 §3.4.2).

- **Allowed** when the base's content model is emptiable (`ContentModel.IsNullable`). A base with element-only or empty content, or with mixed content that needs an element, is a schema error (`src-ct.2.1`, as before for the first two).
- **Content.** The new type has simple content. Its simple type is the restriction's `xs:simpleType` child, with the restriction's facets on it; with no child, the base for the facets is `xs:anySimpleType`, so the rules of slice 27 apply (XSD 1.0 accepts it without facets, XSD 1.1 rejects it). That last case is inferred, not read from the specification, and no test in the suites exercises it.
- **Attributes** are the restriction's own plus those of the base it does not redeclare, checked against the base as for other simple-content restrictions.

**Result.** XSD 1.1: 41,179 of 41,614 pass (was 41,165); XSD 1.0 is unchanged (39,180). No test that passed before fails now, the wrong verdicts are unchanged (272 and 127), and no test reports "restriction of a mixed type" any more. The XSD 1.1 floor in `SuiteTests` is now 41,170. Measured on net8.0 only.

## Phase 7, slice 29: restriction of models with large occurrence bounds

The restriction check explores the two content models together, one element at a time, and gave up ("restriction of a content model too large to compare") at 400 states. A range such as `maxOccurs="9999999"` is one state per count, so every such model gave up, valid or not.

- **Fallback.** When the exact check gives up, `ContentModel.CheckRestriction` replaces each finite occurrence bound above 16, in both models, by 17, 18, ... in the order of the originals (`CompressBounds`), and checks again. Equal bounds stay equal and smaller bounds stay smaller, so "the derived range lies inside the base's range" gives the same answer.
- **Approximation.** The answer is exact while one bound at a time decides a count. It is not exact where the bounds of adjacent repeats add up (`a{1000}` twice against `a{1500,2500}`). It declines when a repeat with a large bound contains another one, and then still reports "not implemented". The rule that the compression is safe is my own reasoning, not the specification's; the suites agree with it (15 tests in each version change from "not implemented" to the expected verdict, and none changes to a wrong one).
- **Still giving up.** `particlesHb011`, `particlesT014`, `particlesV001` (both versions), and in XSD 1.1 `all225`, `all226` and `wild030`. These have a different cause (a choice repeated without limit around ranges, for example) and are untouched.

**Result.** XSD 1.0: 39,195 of 39,410 pass (was 39,180). XSD 1.1: 41,194 of 41,614 (was 41,179). No test that passed before fails now, and the wrong verdicts are unchanged (127 and 272). The floors in `SuiteTests` are now 39,185 and 41,185. Measured on net8.0 only.

## Phase 7, slice 30: `xs:include` and `xs:redefine` of a document that does not exist

An `xs:include` or `xs:redefine` whose document could not be read made the whole schema "not implemented". The suites expect a schema whose include points at a missing file to be valid (`schB8`, `schD7`, `annotA014`, `schH9`), as long as nothing needs what the file might have held. `IResourceResolver.Open` returns null both for a file that does not exist and for one the resolver will not open, and the second must not be taken as "nothing there" (a blocked include would then pass as a complete schema), so the contract grew an optional interface:

- **`IMissingResourceDetector.IsMissing(request)`** (new public API). A resolver that implements it says whether a resource is absent as against refused. `FileSystemResourceResolver` implements it: true only for a `file:` URI inside an allowed directory whose file does not exist. A resolver that does not implement it, a blocked path and a non-`file:` URI are all "not known to be missing".
- **Missing include.** Adds no components, and the target namespace is recorded as not fully loaded, so a reference to a name the file might have declared still reports "not implemented" where it is resolved. A schema that does not use the file is valid.
- **Missing redefine.** The redefine's children are checked on their own: an element that is not allowed in `xs:redefine` (a notation, an element), and a group or attribute group that is wrong in itself (`xs:all` with `maxOccurs` above 1), are errors (`mgO020`, `mgP041`, `mgP050`, `notatF055`). A redefine with only an annotation is valid. One with a well-formed redefinition stays "not implemented", because it needs the original.
- **Not known to be missing** (blocked, no resolver, a resolver without the interface): still "not implemented", as before.
- **Harness.** The XSD runner's `MappedResourceResolver` implements the interface and treats any unmapped `http` or `https` address as missing, because the harness has no network. That is how `schB8` and `schD8` (an include of `http://foo/foo`) become valid. It is the harness's statement, not the library's.
- **Known wrong verdict.** `anyURI_a001_1336` (XSD 1.0) is now reported valid where the suite expects invalid (bugzilla 15865; the same schema is valid in 1.1). The schema has an unreadable `xs:include`, `xs:import` and `xs:redefine` side by side; I do not know which of them XSD 1.0 rejects. It is listed by id in `tests/expected-failures.txt`. (Corrected in slice 99: it passes now, and the cause was the `source` attributes.)
- **Not covered.** Instance validation against a schema with a missing include: only `schD7.v` exercises it. I have not tested an instance whose elements only the missing file could declare.

**Result.** XSD 1.0: 39,211 of 39,410 pass (was 39,195). XSD 1.1: 41,212 of 41,614 (was 41,194). No test that passed before fails now. Wrong verdicts: 128 in XSD 1.0 (was 127, `anyURI_a001_1336`) and 272 in XSD 1.1. No test reports an `xs:include` or `xs:redefine` that could not be read. The floors in `SuiteTests` are now 39,205 and 41,205. Measured on net8.0 only.

## Phase 7, slice 31: ambiguous content models in instance validation

The instance validator follows an ambiguous content model (one where several particles can accept the same element) through every state it can be in, and gave up ("the content model of doc is too ambiguous to follow") when that set passed 64 alternatives. A model such as `(a+){1,100} b (a+){1,100}` has about one state per element `a` read, so 65 elements in a row were enough.

- **Change.** The bound is now `MaxFollowedAlternatives` = 1,024 in `InstanceValidator`. Equal states were already merged (`ContentModel.MakeChoice`), so the set holds only distinct states. The verdict past the bound is still "not implemented", as before. The figure is a size cap chosen from the suites, not from the specification, which sets no limit.
- **Cost.** The work per element is proportional to the number of states, so a heavily ambiguous model is slower to validate; the cap bounds it.
- **Still giving up.** `particlesZ035_a`, `particlesZ036_b1`, `particlesZ036_b2` and `particlesZ036_c` (both versions): their models have nested ranges with bounds in the thousands or millions, so the state set grows past the cap, not just past 64. Making them pass needs a counted-automaton representation instead of expanding each count, which this slice does not attempt.

**Result.** XSD 1.0: 39,217 of 39,410 pass (was 39,211). XSD 1.1: 41,218 of 41,614 (was 41,212). Six tests in each version change from "not implemented" to the expected verdict, none that passed before fails now, and the wrong verdicts are unchanged (128 and 272). The floors in `SuiteTests` are now 39,211 and 41,212. Measured on net8.0 only.

## Phase 7, slice 32: missing types and substitution group heads in XSD 1.0

An element declaration whose `type` names a type that no schema document declares made the whole schema invalid (`src-resolve`). XSD 1.0 does not require that: a schema with a missing component is usable, and the error appears only when an instance needs the component (XSD 1.0 Part 1 §5.3, "Missing Sub-components"). The Saxon `Missing` tests (`missing001` to `missing006`) expect this. XSD 1.1 is unchanged, and those tests do not apply to it.

- **Missing type (XSD 1.0).** The schema is valid. The element declaration is marked `ElementDeclaration.IsUnresolved`, and an instance element that uses it is invalid ("refers to a type or substitution group head that is not declared"). This applies to global and local element declarations alike, because they share one code path.
- **Missing substitution group head (XSD 1.0).** The declaration stands on its own, with its own type, or `xs:anyType` if it has none (`missing002.n1` expects `<bad>3</bad>` to be valid). In XSD 1.1 it is still left undecided.
- **A namespace that is not imported** is an error in both versions, as before (`elemZ006`, `schZ004`, `schG9`, `schG10`, `addB009`). The resolver used to hide that error for list item types in XSD 1.0 as well, and no longer does.
- **Known wrong verdict.** `idB005` (XSD 1.0) is now reported valid where the suite expects invalid. It passed before by accident: its `keyElement` has `type="keyinfo"` (the declared type is `keyInfo`), and the missing type was the only error the checker found. The test intends the repeated `id="foo123"` across the redefining and redefined documents, which the checker does not reject. It is listed by id in `tests/expected-failures.txt`.
- **`notQName` and `notNamespace` on `xs:any` and `xs:anyAttribute` in XSD 1.0** (`s3_10_6ii01`, `s3_10_6ii02`, `s3_10_6ii04`, `s3_10_1ii08`, `s3_10_1ii09`) are not fixable here. The suite lists those XSD 1.1 schemas in test groups with no version, so the XSD 1.0 run expects them valid, but they use XSD 1.1 attributes that XSD 1.0 does not allow. I have not touched the expectations.

**Result.** XSD 1.0: 39,224 of 39,410 pass (was 39,217): eight tests that failed now pass and `idB005` fails. Wrong verdicts: 127 (was 128; `missing001.xsd` and `missing003.xsd` are gone, `idB005` is new). XSD 1.1 is unchanged (41,218; 272). The XSD 1.0 floor in `SuiteTests` is now 39,220. Measured on net8.0 only.

## Phase 7, slice 33: the context of a type alternative's test

Three XSD 1.1 tests (`cta0021`, `cta0022`, `cta0024`) select a type with an alternative whose `test` reads the base URI. The validator picked the `xs:error` alternative in each, because the XPath context lacked three things:

- **Instance base URI.** `InstanceValidator.ValidateFile` read the instance without recording its base URI, so `base-uri(.)` was empty. It now loads with `LoadOptions.SetBaseUri`.
- **Static base URI.** `SchemaXPath.Compile` takes the base URI of the schema document that holds the expression, and the alternative's `test` and the assertion's `test` pass it, so `static-base-uri()` returns the document's address. It is the document's URI, not one adjusted by `xml:base` on enclosing elements, which I have not modelled. A schema loaded from a string has no URI, and the function then returns the empty sequence.
- **Default collection.** `collection()` with no argument returns the empty sequence in the schema XPath context (before, it raised `FODC0002`, which made the test false). A collection with a URI still raises `FODC0002`. That the default collection is empty is inferred from `cta0022`, which tests `empty(collection())`; I have not read it in the specification.

**Result.** XSD 1.1: 41,221 of 41,614 pass (was 41,218): `cta0021.v01`, `cta0022.v01` and `cta0024.v01`. Wrong verdicts: 269 (was 272). XSD 1.0 is unchanged (39,224; 127). No test that passed before fails now. The XSD 1.1 floor in `SuiteTests` is now 41,218. Measured on net8.0 only.

## Phase 7, slice 34: an ID in element content belongs to the parent (XSD 1.1)

In XSD 1.1 the same ID value may appear more than once if every use is on one element. The validator already tracked the owner of each ID for attributes, but it took the owner of an element of simple type `xs:ID` to be that element, so two `<id>a</id>` siblings, or an attribute and a child element holding the same value, reported a duplicate.

- **Change.** An ID found in the content of an element is now owned by that element's parent (the element itself, if it is the root). XSD 1.0 is unchanged: any repeat is a duplicate.
- **Inferred, not read from the specification.** The parent rule comes from three tests and fits all of them: `elemZ016` ("two child elements of type xs:ID are permitted if the ID is the same"), `idConstrDefs00301m2_n` (four sibling elements with one value), and `id003`, whose valid instance repeats a value among the children and attribute of one element, while its two invalid instances put the value on different parents. I have not checked how the specification words it, and a case the suites do not hold (an ID in the content of an element with simple content inside a complex type, for example) may differ.

**Result.** XSD 1.1: 41,224 of 41,614 pass (was 41,221): `elemZ016.i`, `id003.v01.xml` and `idConstrDefs00301m2_n`. Wrong verdicts: 266 (was 269). XSD 1.0 is unchanged (39,224; 127). No test that passed before fails now. The XSD 1.1 floor in `SuiteTests` is now 41,222. Measured on net8.0 only.

## Phase 7, slice 35: an element takes a name before a wildcard in the base of a restriction

The restriction check follows the derived and the base content models together, one name at a time. A base model in which an element and a wildcard accept the same name (an `xs:all` holding `name` and `<xs:any namespace="##local">`) was followed down every path, including one where the wildcard takes the first `name` and the element is still waiting. A derived wildcard then met that waiting element, and the pair was rejected ("a wildcard cannot restrict an element"), although the derived model was a restriction.

- **Change.** In `CheckRestrictionExact` the base is stepped on an element before a wildcard: when exactly one element among the base's first particles accepts the name, the base moves on by that element alone (`StepWithInterleave`, `elementFirst`). With several accepting elements, or with interleaved open content, every path is still followed. Instance validation is unchanged.
- **Inferred, not read from the specification.** The rule that an element wins over a wildcard comes from `wild047`, `wild049` and `wild050` (valid) and `wild069` (invalid, because the derived wildcard would validate `e` against the global `e` and the base against its own local one). I have not checked it against the wording of XSD 1.1 Part 1.
- **Also fixed.** `wild030` (all four tests) gave up as "restriction of a content model too large to compare"; the smaller set of paths now fits in the bound.

**Result.** XSD 1.1: 41,233 of 41,614 pass (was 41,224): `wild030` (4 tests), `wild047` (3), `wild049` and `wild050`. Wrong verdicts: 263 (was 266). XSD 1.0 is unchanged (39,224; 127). No test that passed before fails now. The XSD 1.1 floor in `SuiteTests` is now 41,230. Measured on net8.0 only.

## Phase 7, slice 36: prohibited attributes in a group, and `length` beside a repeated `minLength`

Two unrelated checks that the suites showed to be too strict.

- **A prohibited attribute in an attribute group** (`attZ015`, both versions). A restriction that refers to an attribute group holding `<xs:attribute name="a" use="prohibited"/>` removed the base type's `a`, so `<doc a="a"/>` was invalid. The suite says "a prohibited attribute should not be in the attribute uses of an attributeGroup" and expects the instance valid. A reference to an attribute group now leaves its prohibited uses out. A prohibited attribute written directly in the restriction still removes the inherited one. I have not read this against the specification.
- **`length` with `minLength` or `maxLength` in one XSD 1.0 derivation step** (`IDREFS_length006`, `NMTOKENS_length006`). The checker rejected every such step, as XSD 1.0 Part 2 §4.3.1.4 reads. These two tests expect it valid, with the suite's note "the specification has a special case which allows this". They are the only ones that repeat the base's own `minLength` (`xs:IDREFS` and `xs:NMTOKENS` have `minLength` 1), so the rule is now: in XSD 1.0 the combination is an error unless the `minLength` or `maxLength` equals the base type's. That is a guess from two tests, and a wider special case may exist. This reverses the earlier decision in the table above, and the two entries are gone from `tests/expected-failures.txt`.

**Result.** XSD 1.0: 39,227 of 39,410 pass (was 39,224): `attZ015.v`, `IDREFS_length006_395` and `NMTOKENS_length006_438`. XSD 1.1: 41,234 (was 41,233): `attZ015.v`. Wrong verdicts: 124 in XSD 1.0 (was 127) and 262 in XSD 1.1 (was 263). No test that passed before fails now. The floors in `SuiteTests` are now 39,225 and 41,232. Measured on net8.0 only.

## Phase 7, slice 37: wildcard `namespace` tokens and a second `xs:anyAttribute`

Two schema-syntax checks the suites showed were missing.

- **A `namespace` or `notNamespace` token that starts with `##` and is not a keyword** (`wildC035`, `wildC036`, `wildK002`, `wildK006`, `wildK007`, `wildK021`, `wildK022`, `wildK028`, `wildN001`, `wildN007`, `wildN008`, `wildN014`, `wildN016`). The attribute is a list of `xs:anyURI` values plus the keywords `##any`, `##other`, `##local` and `##targetNamespace`. Tokens such as `##target`, `##all` and `##anyAttribute` were taken as namespace names. They are now a `s4s-att-invalid-value` error. The test is narrow on purpose: only a leading `##` is refused, because a fragment cannot start with `#`. Other malformed URI references are still accepted, as they were.
- **More than one `xs:anyAttribute` in a content** (`wildQ001`, and 21 `MS-ComplexType` tests such as `ctB044`, `ctG012` and `ctH081`). Each content allows at most one, and the second was silently ignored. It is now a `s4s-elt-invalid-content.1` error.
- **Not read from the specification.** Both rules come from the test names and descriptions. I have not checked the error codes against the schema for schemas.

`wildZ013` (XSD 1.0 only: attribute wildcard intersection under the errata) is still a wrong verdict.

**Result.** XSD 1.0: 39,262 of 39,410 pass (was 39,227). XSD 1.1: 41,269 of 41,614 (was 41,234). Wrong verdicts: 89 in XSD 1.0 (was 124) and 227 in XSD 1.1 (was 262). No test that passed before fails now. The floors in `SuiteTests` are now 39,260 and 41,267. Measured on net8.0 only.

## Phase 7, slice 38: IDREF resolution in XSD 1.1, and IDs from lists, unions and defaults

The validator resolved an `IDREF` only in XSD 1.0, so a dangling reference was valid in XSD 1.1 (about 50 `ID_IDREF` and `Id` tests expected invalid). Turning the check on for XSD 1.1 exposed three places where an ID or IDREF was not recorded, so all four changes belong together.

- **IDREF resolution** now runs in both versions.
- **Lists.** Every item of a list is recorded as an ID or an IDREF of its own, whatever the item type (before, only a list of `xs:IDREF` was). `s3_3_4v10`, `v14` and others.
- **Unions.** A union value counts as an ID or IDREF when the first member type that accepts it is one. A value an earlier member takes (`123` against `xs:integer xs:ID`) is not an ID. Members are tried without a namespace resolver, so a `QName` member never picks up a value that needs a prefix.
- **Defaults.** A default or fixed value that stands in for an empty element, or for an absent attribute, is recorded as an ID or IDREF like a written one (`s3_3_4v11`, `v26`).
- **An ID in the content of the root element** (slice 34 made it belong to the parent) has no parent, so it denotes no element and no `IDREF` resolves to it. It still counts for uniqueness. This is inferred from `s3_3_4ii26` and `s3_3_4ii27` ("ID on root does not denote any element") and applies to both versions. I have not read it against the specification.

The remaining `ID_IDREF` and `Id` wrong verdicts are the `ENTITY` and `ENTITIES` default tests (`id017` to `id021`), which are about entity declarations and not IDs.

**Result.** XSD 1.0: 39,263 of 39,410 pass (was 39,262). XSD 1.1: 41,319 of 41,614 (was 41,269). Wrong verdicts: 88 in XSD 1.0 (was 89) and 177 in XSD 1.1 (was 227). No test that passed before fails now. The floors in `SuiteTests` are now 39,261 and 41,317. Measured on net8.0 only.

## Phase 7, slice 39: child order in complex types, an empty mixed extension, and a fixed value on a mixed type

Three syntax and validation checks the `MS-ComplexType` tests showed were missing (21 of them were wrong verdicts in each version).

- **Attributes after `xs:anyAttribute`** (`ctB121` to `ctB124`, `ctE016`, `ctG077` to `ctG080`, `ctH077` to `ctH080`). The content is attributes and attribute groups, then at most one `xs:anyAttribute`, then (XSD 1.1) assertions. An `xs:attribute` or `xs:attributeGroup` after an `xs:anyAttribute`, or after an `xs:assert`, is now a `s4s-elt-invalid-content` error, in a complex type, an extension, a restriction and an attribute group.
- **Children after the derivation in `xs:simpleContent`** (`ctC010`, `ctC011`). Only an annotation may come first; an annotation or anything else after the extension or restriction is now an error. (`xs:complexContent` already had this check for an extension.)
- **A facet after an attribute in a simple content restriction** (`ctD042`, `ctD043`). The facets come before the attributes.
- **An empty extension with `mixed="true"` of an element-only base** (`ctF008`). `mixed="true"` makes the explicit content type mixed even when there is no particle, so it has to match the base's: `cos-ct-extends.1.4.3.2.2.1`, which was checked only when the extension added a particle.
- **A fixed value on an element of mixed type** (`ctZ013c` to `ctZ013e`). The element may have no element children, and its text is empty or equals the fixed value (cvc-elt, "fixed" with mixed content). The text is compared as written, not as a typed value, since a mixed type has no simple type.
- **Not read from the specification.** The orders come from the schema-for-schemas grammar as I remember it and the tests' descriptions. The fixed-value rule is inferred from `ctZ013a` to `ctZ013e` (empty and `abc` valid, `def` and any child element invalid).

**Result.** XSD 1.0: 39,289 of 39,410 pass (was 39,263). XSD 1.1: 41,345 of 41,614 (was 41,319). Wrong verdicts: 62 in XSD 1.0 (was 88) and 151 in XSD 1.1 (was 177). No test that passed before fails now. The floors in `SuiteTests` are now 39,287 and 41,343. Measured on net8.0 only.

## Phase 7, slice 40: no value constraint on an ID element in XSD 1.0, and a default checked against the `xsi:type`

- **A default or fixed value on an element of type ID** (XSD 1.0 only; `valueconstraint01001m2`, `m3`, `m5`, `m6`, `dtZ107447_a`, `elemZ032a` and `elemZ032b`). XSD 1.0 Part 1 §3.3.6 (e-props-correct.5) forbids a value constraint on an element whose type is ID, derived from ID, or has simple content of that kind. The check mirrors the one already made for attributes. XSD 1.1 allows it (the suite titles say "invalid schema in 1.0, becomes valid in 1.1"). A list or union that contains ID is not covered, because I have no test that does.
- **An empty element takes its default or fixed value, and the value must be valid for the type in use** (`valueconstraint00501m3` and `m6`, `valueconstraint01101m2` and `m4`, both versions). The validator skipped the check, since the schema checker had already tried the value against the declared type. An `xsi:type` makes the type in use a different one, and the value has to suit it: `1.0E-3` against a type with another pattern, `-1` against `minInclusive` 0. The value is now validated like written content. A non-empty element is unchanged.

**Result.** XSD 1.0: 39,300 of 39,410 pass (was 39,289). XSD 1.1: 41,349 of 41,614 (was 41,345). Wrong verdicts: 51 in XSD 1.0 (was 62) and 147 in XSD 1.1 (was 151). No test that passed before fails now. The floors in `SuiteTests` are now 39,298 and 41,347. Measured on net8.0 only.

**(Corrected in slice 98: XSD 1.1 has the same constraint as 1.0, and these tests now pass.)** **Known suite quirk, not fixed.** About 24 XSD 1.1 tests named `*_length006` and `*_length007` (for example `string_length006_5`) put `length` beside `minLength` or `maxLength` in one step with consistent values. The suite lists them without a version and expects the XSD 1.0 error, but XSD 1.1 allows the combination, so the XSD 1.1 run keeps them as wrong verdicts. The same holds for the XSD 1.0-only `notQName` cases in slice 32.

## Phase 7, slice 41: the content of an attribute group reference, and one ID attribute per element in XSD 1.0

- **An `xs:attributeGroup` reference holds at most one annotation** (`attgD037`, `attgD038`, `attgD039`, `annotB010`, both versions). A reference with an `xs:attribute`, another `xs:attributeGroup`, an `xs:anyAttribute` or a second annotation inside it is now a `s4s-elt-invalid-content` error. The check already existed for a group reference (`xs:group ref`).
- **At most one attribute of type ID per element in XSD 1.0** (`attZ014a.i`, `attZ014b.i`; XSD 1.0 only). cvc-complex-type.5 counts the attributes an element is validated with, declared or matched by a wildcard, and XSD 1.0 allows one of type ID. The count covers both ways of validating an attribute and starts again on each element. XSD 1.1 lifts the limit (the suite says "multiple ID attributes on an element become legal in XSD 1.1").
- **Not read from the specification.** Both rules come from the test descriptions and the grammar as I remember it.

**Still wrong in XSD 1.0 and left alone.** `addB118`, `schL5` and `groupH021v` are restrictions the suite calls invalid in XSD 1.0 and valid in 1.1 (the particle derivation differences). Their expectations carry no version, so the XSD 1.1 run is unaffected, and the XSD 1.0 rules for them (an occurrence range that a restriction narrows in a choice, and a redefined group's order) are not modelled.

**Result.** XSD 1.0: 39,306 of 39,410 pass (was 39,300). XSD 1.1: 41,353 of 41,614 (was 41,349). Wrong verdicts: 45 in XSD 1.0 (was 51) and 143 in XSD 1.1 (was 147). No test that passed before fails now. The floors in `SuiteTests` are now 39,304 and 41,351. Measured on net8.0 only.

## Phase 7, slice 42: the occurrence limits of `xs:all` in XSD 1.1, and the dynamic EDC constraint

- **`xs:all` that may occur more than once** (`mgC013`, `mgP039`, `mgP042`, `mgP043`, `mgO003`, `mgAb004`, `mgAb006`, `mgAb007`; XSD 1.1 only). The check ran only for XSD 1.0, so XSD 1.1 took `<xs:all maxOccurs="2">`. In XSD 1.1 the group's `minOccurs` is 0 or 1 and its `maxOccurs` is 0 or 1 (an element in the group can still have a larger `maxOccurs`). XSD 1.0 is unchanged: `maxOccurs` must be 1, and `0` is an error (`mgO001`, `mgO018`).
- **Dynamic Element Declarations Consistent** (`wild061`, `wild062`, `wild063`, `wild064`, `wild067`, `wild075`, `wild076` and `s3_8_6v01`; XSD 1.1 only). When a wildcard in a content model matches an element, and the same content model declares an element of that name, the type that governs the matched element (its `xsi:type`, or else the type of its global declaration) must be that declared type or validly derived from it, which includes a member of a union and a restriction. Otherwise the element is invalid. This is the check the suite calls the "dynamic EDC constraint" (Element Locally Valid (Complex Type), clause 5). It looks at the type's own content model and not at those of its base types, and it ignores a wildcard with `processContents="skip"`. XSD 1.0 has no such check, and its instances are still valid.
- **Not read from the specification.** The rule is inferred from the saxon `wild06x` tests and their comments. The derivation test reuses the one `xsi:type` already uses, so a blocked derivation is not special-cased. `wild068` (a restriction whose base declares the element) is still a wrong verdict.

**Corrected in slice 44.** This note said the other `MS-ModelGroups` cases (`mgA018` to `mgA020`, `mgQ*`, `mgS*`) were suite quirks. They were not: slices 43 and 44 fix them.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,371 of 41,614 (was 41,353): 8 from the `xs:all` limits and 10 from the dynamic EDC check. Wrong verdicts: 45 in XSD 1.0 (unchanged) and 125 in XSD 1.1 (was 143). No test that passed before fails now. The XSD 1.1 floor in `SuiteTests` is now 41,369. Measured on net8.0 only.

## Phase 7, slice 43: substitution groups in Element Declarations Consistent, and Unique Particle Attribution between elements in XSD 1.1

- **Substitution group members count as particles.** An element that heads a substitution group stands for its members as well, so a member must agree in type with any same-named declaration elsewhere in the model (`subsgroup901`, `sg-abstract-edc`; both versions, since `subsgroup901` says it is really an XSD 1.0 test). Abstract heads count (XSD 1.1 Part 1 §3.8.6, and the note in `sg-abstract-upa`).
- **Unique Particle Attribution between elements in XSD 1.1.** XSD 1.1 was treated as having dropped the constraint. The suite says otherwise: `subsgroup902`, `subsgroup903`, `sg-abstract-upa`, `sg-abstract-upa2`, `elemZ028c` to `f3`, `mgQ*`, `mgS*`, `all240` to `all242` and others expect two elements that can both accept one name (directly or through a substitution group) to be an error in both versions. The check now runs in XSD 1.1 too, but it ignores any pair in which a wildcard takes part, because XSD 1.1 lets an element and a wildcard overlap (the element wins) and two wildcards overlap. XSD 1.0 is unchanged.
- **Not read from the specification.** The element-only rule is inferred from the tests, and no test that was valid in either run broke. The earlier unit test `Xsd11_AllowsAnAmbiguousModelAndFollowsEveryPath` used two same-named elements, which this rule rejects, so it now uses an element beside a wildcard. The runtime still follows a model through every path it allows.
- **Corrects slice 42.** The note that the `MS-ModelGroups` Unique Particle Attribution cases are suite quirks was wrong for the element-only ones. `mgA018` to `mgA020` and `mgQ010` to `mgQ013` still fail in XSD 1.1; I have not investigated them since slice 42 and do not know whether they are suite quirks.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,399 of 41,614 (was 41,371): 3 from the substitution group check and 25 from the element-only ambiguity check (`all240` to `all242`, `addB113`, `addB178`, `elemZ028c`, `d`, `f1` to `f3`, `mgQ001`, `004`, `005`, `021`, `mgS002` to `005`, `particlesZ033_e`, `f`, `particlesZ037`, `schN10`, `subsgroup902`, `903`, `sg-abstract-upa`). Wrong verdicts in XSD 1.1: 97 (was 125). No test that passed before fails now. The XSD 1.1 floor is 41,397.

## Phase 7, slice 44: where an `xs:all` group may sit in XSD 1.1

- **`xs:all` is only the whole content model.** An `xs:all` inside a `xs:sequence` or `xs:choice`, a `xs:sequence` or `xs:choice` inside an `xs:all`, and a reference to an `xs:all` group inside a sequence or choice are errors in XSD 1.1 as in XSD 1.0 (`mgQ010` to `mgQ013`, `mgA018` to `mgA020`, `particles00103m1`, `particles00105m1`, `addB005`). The checks were skipped for XSD 1.1. XSD 1.1 still lets an `xs:all` hold elements, wildcards and group references, which XSD 1.0 does not.
- **A group reference inside `xs:all`.** It must name an `xs:all` group and have `minOccurs` and `maxOccurs` 1 (`all008` to `all011`; the second rule is from the comment in `all009` and `all010`, not from the specification text).
- **Overlapping wildcards in one `xs:all`.** Two wildcards of the same `xs:all` group may not accept the same name (`all243`). An element and a wildcard may still overlap, and so may wildcards in a sequence or a choice (slice 43).
- **Corrects slices 42 and 43.** They called `mgA018` to `mgA020` and `mgQ010` to `mgQ013` suite quirks that XSD 1.1 dropped on purpose. They were not; the slice 42 note is wrong.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,414 of 41,614 (was 41,399): 15 tests. Wrong verdicts in XSD 1.1: 82 (was 97). No test that passed before fails now. The XSD 1.1 floor is 41,412.

## Phase 7, slice 45: overlapping wildcards in XSD 1.1

- **Two wildcards may not compete.** Slice 43 let a wildcard overlap anything in XSD 1.1. Now only an element and a wildcard may compete; two wildcards that can accept the same name are a Unique Particle Attribution error, as in XSD 1.0 (`wildI009`, `wildI010`, `wildI013`, `wildI014`, `addB177`, `particlesZ022`). `all243` already needed this for `xs:all`.
- **Not read from the specification.** The rule is inferred from these tests, and no test that passed before fails. Their expectations carry no version, so a version-specific reading of the specification could still differ.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,420 of 41,614 (was 41,414): 6 tests. Wrong verdicts in XSD 1.1: 76 (was 82). No test that passed before fails now. The XSD 1.1 floor is 41,418.

## Phase 7, slice 46: four schema rules that differ in XSD 1.1

- **A prohibited attribute use with a `fixed` value** is an error in XSD 1.1 only (`attKb009`, `attKc009`, `attP029`, `attP031`; the suite cites bug 14245). `default` was already an error with any use but optional.
- **`xs:anySimpleType` as a union member** is an error in XSD 1.1 only (`stE053`; the suite's note says "xs:simpleType" but the schema uses `xs:anySimpleType`, and that is what is rejected).
- **A complex content extension of a simple content type** is an error in XSD 1.1 only (`particlesZ031`), even when the extension adds nothing but attributes. XSD 1.0 accepts it, as the suite expects.
- **`xs:openContent` in a restriction with no content model** is an error, as the schema for schemas has it (`complex018`, spec bug 16786). The same shape in an extension is left alone because no test covers it.
- **Not read from the specification.** All four are taken from the suite's expectations and notes.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,427 of 41,614 (was 41,420): 7 tests. Wrong verdicts in XSD 1.1: 69 (was 76). No test that passed before fails now. The XSD 1.1 floor is 41,425.

## Phase 7, slice 47: hyphen ranges in a pattern, and a union with `xs:NOTATION` in XSD 1.1

- **An unescaped `-` cannot start or end a range in an XSD 1.1 pattern** (`simple041`, `simple042`: `[--z]` and `[!--]`). A hyphen first, last, before a subtraction, or escaped is still a literal. XSD 1.0 keeps its stricter rule about hyphens inside a class. Only the schema pattern facet is affected; the F&O regex functions are not.
- **A union with `xs:NOTATION` itself as a member cannot be the type of an element or attribute** in XSD 1.1 (`simple093`), the same rule as for `xs:NOTATION` used directly. The union alone is still allowed, because `particlesZ007` (a union of just `xs:NOTATION`, never used) is valid. The suite never says which of the two a "union with `xs:NOTATION` is invalid" refers to, so this is the reading that satisfies both tests.
- **Not read from the specification.** Both rules come from the suite's expectations.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,430 of 41,614 (was 41,427): 3 tests. Wrong verdicts in XSD 1.1: 66 (was 69). No test that passed before fails now. The three tests are out of `tests/expected-failures.txt`. The XSD 1.1 floor is 41,428.

## Phase 7, slice 48: Element Declarations Consistent for wildcards, and the dynamic check through base types

- **Type tables against a wildcard** (`wild078`, `wild079`, `wild081`; XSD 1.1 only). When a strict or lax wildcard in a content model could match a global element, and the model also has an element of that name, the two must have the same type table (the same alternatives in order, and the same default). A wildcard with `processContents="skip"` is ignored. Only the type table is compared here; the type itself is still checked against the instance's governing type (slice 42).
- **The declared type may come from a base type** (`wild068`). The dynamic check of slice 42 looked only at the type's own content model. It now walks up through the base types and takes the nearest local declaration of the name, which matters for a restriction that drops the element and keeps the wildcard.
- **Not read from the specification.** Both rules come from the suite's expectations and the comments in the schemas. A wildcard that matches only substitution group members is not considered.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,434 of 41,614 (was 41,430): 4 tests. Wrong verdicts in XSD 1.1: 62 (was 66). No test that passed before fails now. The XSD 1.1 floor is 41,432.

## Phase 7, slice 49: a member type does not stand for a narrowed union

- **The rule** (`simple014`, `simple015`, `simple016`, and `stZ073b` as a side effect). A type derived from a member of a union may stand for the union (as the declared type of a restriction, or as an `xsi:type`) only while no restriction between the union and its declaration has narrowed it with a facet. A union restricted with no facets counts as the union itself (`simple012`, which already passed). Before, the walk went up the union's base types and accepted the members of any union above it, whatever facets sat between.
- **Facets that count** are length, minLength, maxLength, totalDigits, fractionDigits, the four bounds, explicitTimezone, pattern, enumeration and assertion. `whiteSpace` is not counted because a union has none.
- **Both versions.** The check is in the shared derivation test, so XSD 1.0 gets it too; no XSD 1.0 test changed.
- **Not read from the specification.** The rule is inferred from the saxon tests and their titles.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,438 of 41,614 (was 41,434): 4 tests (`simple014`, `simple015`, `simple016.n01`, `stZ073b.i`). Wrong verdicts in XSD 1.1: 58 (was 62). No test that passed before fails now. The XSD 1.1 floor is 41,436.

## Phase 7, slice 50: `xs:ENTITY` values, and time zones in key equality

- **An `xs:ENTITY` value must name an unparsed entity of the document** (`id017` to `id021`). The names come from the `<!ENTITY name SYSTEM|PUBLIC ... NDATA ...>` declarations in the internal subset of the document type. An external subset is not read, so an entity that only an external subset declares counts as undeclared. A document with no document type has none. `xs:ENTITIES`, and any type derived from either, follow the same rule through their items.
- **How the subset is read.** The instance is still loaded with DTDs ignored, which drops the document type. `InstanceValidator.ValidateFile` makes a second pass over the file's first nodes with `DtdProcessing.Parse`, `XmlResolver` null and a cap on entity expansion, and reads only the document type node. No external resource is fetched. `Validate(schema, document, version)` reads the subset from the `XDocument` instead, when one is present.
- **A default is checked again.** A defaulted attribute of an ENTITY type is validated against the document's entities when the default is supplied, since the schema could not know them. Other defaults are not re-validated: a QName default is resolved in the schema's scope, not the element's (`complex004`).
- **Not read from the specification.** Both rules are inferred from the saxon tests. Only `id017` to `id021` exercise the entity rule, so a union with an ENTITY member and an element default of an ENTITY type are not covered by any test and the latter is not re-checked.
- **A time zone decides equality in keys** (`zone206`). In `xs:key`, `xs:unique` and `xs:keyref`, a date or time value with a time zone is never equal to one without, for `dateTime`, `time`, `date` and the `g...` types. The comparison used the XPath rules, which treat a missing zone as UTC.

**Result.** XSD 1.0: 39,306 of 39,410 pass (unchanged). XSD 1.1: 41,448 of 41,614 (was 41,438): 10 tests (`id017.n01`, `id018.n01`, `id018.n02`, `id019.n01`, `id019.n02`, `id020.n01`, `id020.n02`, `id021.n01`, `id021.n02`, `zone206.n01`). Wrong verdicts in XSD 1.1: 48 (was 58). No test that passed before fails now. The XSD 1.1 floor is 41,446.

## Phase 7, slice 51: content limits on all-group references and simple content restrictions

- **A reference to an `xs:all` group needs `maxOccurs` 1 as the whole content model** (`particlesEa025`, both versions). The direct `xs:all` form already had this limit; a `xs:group ref` to an all group, used as a complex type's content, now has the same one. `minOccurs` may be 0 or 1.
- **The `simpleType` child of a simple content restriction derives from the base's simple content** (`particlesZ018`, both versions). A list of `xs:int` cannot restrict a base whose content is `xs:decimal`. A restriction with only facets, or one whose base content is `xs:anySimpleType`, is not affected.
- **Not read from the specification.** Both rules are inferred from the two tests and their schema comments.

**Result.** XSD 1.0: 39,308 of 39,410 pass (was 39,306): 2 tests. XSD 1.1: 41,450 of 41,614 (was 41,448): 2 tests. Wrong verdicts: 43 in XSD 1.0 (was 45) and 46 in XSD 1.1 (was 48). No test that passed before fails now. The floors are 39,306 and 41,448.

## Phase 7, slice 52: type tables in a restriction

- **A restricted element keeps the base element's type table** (`cta0043`; XSD 1.1 only). When the base type's element has type alternatives, the restricting element must have the same number of alternatives with the same test text in the same order, and each alternative's type must be validly derived from the base alternative's type. A default alternative on both sides is compared the same way. A base element with no alternatives is not checked.
- **Not read from the specification.** The rule is inferred from `cta0043`, where a restriction replaces a `dateTimeStamp`-based alternative with a looser `dateTime`-based one. The test and the comparison of the default alternative are provisional; the XPath tests are compared as text, not by equivalence.

**Result.** XSD 1.0: 39,308 of 39,410 pass (unchanged). XSD 1.1: 41,451 of 41,614 (was 41,450): `cta0043`. Wrong verdicts in XSD 1.1: 45 (was 46). No test that passed before fails now. The XSD 1.1 floor is 41,449.

## Phase 7, slice 53: the conformance suites on net48

A check, not a feature: the whole conformance project was run on net48 (Release) after slice 52, since CI runs the suites on net8.0 only. No source changed.

| Suite | Passed on net48 | Unexpected failures | Unexpected passes |
| --- | --- | --- | --- |
| QT3 XPath 2.0 | 15,307 | 0 | 0 |
| QT3 XQuery 1.0 | 21,505 | 0 | 0 |
| XInclude 1.0 | 168 | 0 | 0 |
| XML Schema 1.0 | 39,308 | 0 | 0 |
| XML Schema 1.1 | 41,451 | 0 | 0 |
| XSLT 1.0 | 1,894 | 0 | 0 |
| XSLT 2.0 | 5,531 | 0 | 0 |

- **XSD results are the same as on net8.0.** The per-test status of every XSD 1.0 and 1.1 test matches the net8.0 run of slice 52.
- **XInclude passes one test more on net48** (168 against 167): `harold-79` needs an EBCDIC code page that net8.0 does not include, and is listed with `@net8.0` in `tests/expected-failures.txt`.
- **QT3 XQuery 1.0 passes 21,505 locally on both runtimes**; CI's net8.0 run before slice 51 reported 21,508. The same figure came from `develop` before slice 51, so the difference is in the machine, not the code. Slice 77 explained it: see "Phase 7, slice 77".

## Phase 7, slice 54: XSD 1.0 maps restricted particles in order

- **XSD 1.0 only** (`particlesS002`, `particlesT002`, `particlesT009`). A restriction was compared with its base by language containment, which is how XSD 1.1 defines it. XSD 1.0 maps the particles of a restricting group onto the base group's in order, so a reordered `xs:all`, or a reordered choice inside a sequence, is not a restriction even when the languages match. After the language check, two groups of the same kind must now list the particles they share in the base's order, and this goes down through nested groups of the same kind. A particle with no counterpart in the base group is left to the language check.
- **XSD 1.1 is unchanged**, as these three tests expect it to accept the reordering.
- **Not read from the specification.** The rule is inferred from the three tests. Groups of the same kind are paired greedily, so a restriction that needs a different pairing than the first fitting group could be rejected wrongly; no suite test does this.

**Known wrong verdicts left.** `particlesHb008` (a restricting sequence inside a choice with a narrower element count), `particlesHa161`, `particlesZ023`, `particlesZ024`, `particlesZ028`, `particlesIj008`, `particlesK006` and `particlesZ033_c`.

**Result.** XSD 1.0: 39,311 of 39,410 pass (was 39,308): 3 tests. XSD 1.1: 41,451 of 41,614 (unchanged). Wrong verdicts in XSD 1.0: 40 (was 43). No test that passed before fails now. The XSD 1.0 floor is 39,309.

## Phase 7, slice 55: entities in the internal subset of a schema document

- **Schema documents are read with their internal DTD subset** (`iri-001` and its 12 instance tests; XSD 1.1 suite, but the loader is shared). The loader used `DtdProcessing.Ignore`, so a schema that declares pattern pieces as entities (`<!ENTITY URI "...">`, then `value="&URI;"`) failed as not well-formed. It now uses `DtdProcessing.Parse` with `XmlResolver = null` and `MaxCharactersFromEntities = 1000000`, for the root documents and for documents reached through `xs:include`, `xs:import` and `xs:redefine`.
- **Still no external access.** An external subset (`<!DOCTYPE ... SYSTEM "x.dtd">`) is not read, so an entity declared only there is undeclared and the schema is invalid, as before. An expansion past the character limit is a not-well-formed schema, not a hang. Instance documents were already read this way in slice 50.
- **Duplicate declarations.** The first declaration of an entity wins, as XML requires; the suite's type library declares some entities twice.

**Result.** XSD 1.0: 39,311 of 39,410 pass (unchanged). XSD 1.1: 41,464 of 41,614 (was 41,451): `iri-001` and its 12 instance tests. Wrong verdicts in XSD 1.1: 44 (was 45). No test that passed before fails now. The XSD 1.1 floor is 41,462.

## Phase 7, slice 56: finalDefault of extension on simple types, and redefined group order

- **`finalDefault="extension"` reaches simple types in XSD 1.1** (`simple005`). XSD 1.0 left `extension` out of a simple type's defaulted `final`, because a simple type cannot be extended. XSD 1.1 keeps it (spec bug 2074), so a `xs:simpleContent` extension of a top-level simple type with no `final` of its own is an error under such a default. An explicit `final="extension"` already worked in both versions.
- **A redefined group keeps the original's order in XSD 1.0** (`schL5`). The order rule of slice 54 now applies to a redefined group too, since `xs:redefine` checks the new group as a restriction of the original. XSD 1.1 accepts a reordering.
- **Not read from the specification.** The first rule follows the test's comment on spec bug 2074; the second follows `schL5`.

**Result.** XSD 1.0: 39,312 of 39,410 pass (was 39,311): `schL5`. XSD 1.1: 41,465 of 41,614 (was 41,464): `simple005`. Wrong verdicts: 39 in XSD 1.0 (was 40) and 43 in XSD 1.1 (was 44). No test that passed before fails now. The floors are 39,310 and 41,463.

## Phase 7, slice 57: assertions on untyped attributes and elements

- **`xs:anySimpleType` can be annotated** (27 tests: `assert001` to `assert005`, `assert012`, `assert023`, `vc001`, `vc008`, `vc009`, `vc024-11` and others; XSD 1.1 only, as assertions are). An attribute or element declared with no type has the type `xs:anySimpleType`. The validator gave such a node no type annotation, so any assertion on a type with one in its subtree reported "an assertion needs a typed value the validator cannot annotate yet". The node now carries `xs:anySimpleType`, and its value is untyped, so `@x > 300` compares the number 300 with the attribute's text as a double.
- **Still not annotated:** list, union, QName and NOTATION types. The remaining "needs a typed value" case is `assert024.v1`. Four `d4_3_15*` tests and `assert_035_2` and `_3` report that an assertion could not be evaluated, which is a different gap.
- **Not read from the specification.** The annotation follows XSD 1.1 Part 1 §3.13.4.1 as the suite uses it; the cases come from the saxon tests.

**Result.** XSD 1.0: 39,312 of 39,410 pass (unchanged). XSD 1.1: 41,492 of 41,614 (was 41,465): 27 tests. Wrong verdicts in XSD 1.1: 43 (unchanged), "not implemented" down by 27. No test that passed before fails now. The XSD 1.1 floor is 41,490.

## Phase 7, slice 58: extension of xs:anyType

- **A complex type can extend `xs:anyType`** (`annotZ002`, `ctZ010`, `ctZ012a`; both versions). The checker stopped at such an extension with "not implemented". `xs:anyType` already has a content model (a lax `any` repeated, mixed) and an attribute wildcard, so the general extension code applies unchanged: the type keeps the base's mixed content of any elements, the wildcard stays open to any attribute, and the attributes the extension declares are added. An extension that adds its own element content follows the same rules as for any mixed base.
- **Not read from the specification.** The behaviour is the general extension rule applied to `xs:anyType` as XSD 1.1 Part 1 §3.4.7 defines it; the three tests only check that these schemas are valid.

**Result.** XSD 1.0: 39,315 of 39,410 pass (was 39,312): 3 tests. XSD 1.1: 41,495 of 41,614 (was 41,492): 3 tests. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The floors are 39,313 and 41,493.

## Phase 7, slice 59: type alternatives on a substitution group member

- **A member with no type of its own may have type alternatives** (`cta0040`, `cta0041`; XSD 1.1 only; 6 tests with their instances). The checker reported "not implemented" for an element that names a substitution group head, has no `type` and no local type, and declares `xs:alternative` children. Such an element takes the head's type as its default type, as before, and its alternatives are its own type table, so they are read like any other element's. An instance element of the member picks among the member's alternatives, not the head's.
- **Not checked.** Conditional Type Substitutable (XSD 1.1 Part 1 §3.3.6): that each of a member's alternatives is derived from the head's, so a member whose alternatives are unrelated to its head's is accepted. `cta0041` passes without it.
- **Not read from the specification.** The behaviour follows the two tests and their descriptions.

**Result.** XSD 1.0: 39,315 of 39,410 pass (unchanged). XSD 1.1: 41,501 of 41,614 (was 41,495): `cta0040` and `cta0041`, each with its schema and two instances. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The XSD 1.1 floor is 41,499.

## Phase 7, slice 60: an xs:override of a document that is already loaded

- **Circular overrides are valid, and a second override with replacements is not** (`over022`, `over023`; XSD 1.1 only; 5 tests). The checker reported "not implemented" whenever `xs:override` named a document already part of the schema. Two rules now cover it. An override that replaces nothing adds nothing, so two documents may override each other with no replacements (`over023`, where the second document overrides the root). An override that has replacements, for a document already loaded, is an error (`over022`, which overrides the same document twice with different elements).
- **The rules are wider than the suite.** The document may be already loaded as the root, through `xs:include` or `xs:import`, or by an earlier override. The suite tests the no-replacements case for the root (`over023`) and the replacements case for an earlier override (`over022`); a document loaded through an include or import and then overridden with replacements follows the same code path and no suite test covers it.
- **Not read from the specification.** The rules are inferred from the two tests' titles and schemas.

**Result.** XSD 1.0: 39,315 of 39,410 pass (unchanged). XSD 1.1: 41,506 of 41,614 (was 41,501): 5 tests. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The XSD 1.1 floor is 41,504.

## Phase 7, slice 61: xs:all restricting xs:all, compared by particle

- **A large xs:all restriction is decided** (`all225`, `all226`; XSD 1.1 only). The restriction check explores the two content models together, a state for every count of every element, and gives up past 400 states ("too large to compare"). An `xs:all` with several counted elements needs far more, so those restrictions were left undecided. When the exploration gives up and both models are `xs:all` groups of plain element declarations, they are now compared by particle instead:
  - each derived element maps to the base element that accepts its name, including a member of the base element's substitution group, and the pair must pass the usual element checks (type, nillable, fixed, block);
  - derived elements that map to the same base element add up: their minimums together must reach the base's minimum, and their maximums together must stay within the base's maximum;
  - a base element that nothing maps to must be optional, and an empty derived group (`minOccurs="0"`) needs the base to allow empty content.
- **Left undecided as before** when either group holds a wildcard or a group reference, when a derived element heads a substitution group of its own, or when open content is involved.
- **Not read from the specification.** The rule is inferred from `all225`, `all226` and their titles ("all:all subsumption involving substitution group").

**Result.** XSD 1.0: 39,315 of 39,410 pass (unchanged). XSD 1.1: 41,508 of 41,614 (was 41,506): `all225` and `all226`. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The XSD 1.1 floor is 41,506.

## Phase 7, slice 62: `$value` for list and anySimpleType content

- **`$value` of a list type is its items** (`assert_035_2`, `assert_035_3`; XSD 1.1 only). The assertion on a complex type with simple content of a list type sees the typed value as the sequence of the list's items, so `count($value) le 5` and `every $x in $value satisfies ...` work. The simple type validator already built the item values for the list's own assertions and for enumerations; it now hands them back on the result (`ValidationResult.Items`) when every item has a typed value, and the instance validator uses them. QName and NOTATION items have none, so such a list still leaves the assertion undecided.
- **`$value` of `xs:anySimpleType` content is the untyped text** (`d4_3_15v18i`, `d4_3_15ii18i`). A complex type that extends `xs:anySimpleType` has no typed value in the validator, and every assertion on it (even `true()`, since `$value` is declared for simple content) was left undecided. The typed value is now the element's text as `xs:untypedAtomic`.
- **Still undecided.** `d4_3_15v19i` and `d4_3_15ii19i` extend `xs:anyAtomicType`, which is a different gap, and `assert024.v1` needs the typed value of a type the validator does not annotate.
- **Not read from the specification.** Both follow XSD 1.1 Part 1 §3.13.4.1 as the tests use it.

**Result.** XSD 1.0: 39,315 of 39,410 pass (unchanged). XSD 1.1: 41,512 of 41,614 (was 41,508): 4 tests. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The XSD 1.1 floor is 41,510.

## Phase 7, slice 63: a lax wildcard assesses an undeclared element against xs:anyType

- **An undeclared element that a lax wildcard matches is validated as `xs:anyType`** (`idc006.nogen.v00`, `idc006.nogen.n01`; both versions). The validator left such an element and everything inside it unassessed, so an identity constraint that selected a declared descendant (`.//keys/a/*/b`, where `a` has no declaration and `b` is global) answered "an identity constraint selects an element that is not assessed". The element is now entered with `xs:anyType`, as it is when `xsi:type="xs:anyType"` names it, so its lax wildcard in turn assesses each descendant that has a declaration. Descendants with no declaration are still left alone, and a `skip` wildcard still skips its whole subtree.
- **A behaviour change beyond the suite.** A declared descendant of an undeclared lax element is now checked against its declaration, so an instance with one that breaks its type is invalid where it was accepted before. This is how I read the lax rule for wildcards (an element with no declaration is assessed against `xs:anyType`), and no suite test that passed before now fails.
- **Not read from the specification.** The rule is inferred from the test's description (".//a/*/b") and its expected results.

**Result.** XSD 1.0: 39,317 of 39,410 pass (was 39,315): 2 tests. XSD 1.1: 41,514 of 41,614 (was 41,512): 2 tests. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The floors are 39,315 and 41,512.

## Phase 7, slice 64: xs:anyAtomicType

- **An element of type `xs:anyAtomicType` allows any text** (`simple050.v01`; XSD 1.1 only). The simple type validator found no built-in ancestor for it and left the verdict undecided. The value is now valid and untyped, so an assertion on a simple content extension of it sees the text as `xs:untypedAtomic` (`d4_3_15v19i`, `d4_3_15ii19i`; `$value` and `@attr` alike).
- **No simple type restricts `xs:anyAtomicType`** (`simple051`). A `xs:restriction` whose base is `xs:anyAtomicType` is an error. A simple content restriction of a complex type whose content is `xs:anyAtomicType` is unaffected, and so is a complex content extension.
- **Not read from the specification.** Both rules follow the tests' titles ("anyAtomicType allows anything" and "cannot use xs:anyAtomicType as the base type of a restriction").

**Result.** XSD 1.0: 39,317 of 39,410 pass (unchanged). XSD 1.1: 41,518 of 41,614 (was 41,514): 4 tests. Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The XSD 1.1 floor is 41,516.

## Phase 7, slice 65: identity-constraint fields on wildcard attributes

- **A field that selects a skipped attribute is an error** (`idZ015.i`; both versions). An attribute matched by a wildcard with `processContents="skip"`, or by a lax wildcard with no declaration for it, has no simple type, and a field needs one. The validator answered "a field selects an attribute whose type is not known" (undecided); such an attribute is now remembered as untyped and the field is invalid, for key, unique and keyref alike.
- **A wildcard attribute that has a declaration now has its declared type for a field.** Before, only attributes matched by a declared use had one, so a field on a lax or strict wildcard attribute was undecided. Its value is also compared by that type.
- **Not read from the specification.** The "no type is an error" rule is inferred from the expected result of `idZ015.i`; I have applied it to every identity-constraint category, and no suite test that passed before fails.

**Result.** XSD 1.0: 39,318 of 39,410 pass (was 39,317). XSD 1.1: 41,519 of 41,614 (was 41,518). Wrong verdicts unchanged (39 and 43). No test that passed before fails now. The floors are 39,316 and 41,517.

## Phase 7, slice 66: an instance of an invalid schema is invalid

- **The conformance driver now reports an instance test as invalid when its schema documents are invalid.** No instance is valid against a schema that is itself invalid. Before, the driver reported such an instance as "not implemented: the instance's schema is not decided yet", although the schema checker had already given a firm verdict. This is a driver change only; no library behaviour changes. It applies only when the checker answers Invalid; a schema it cannot decide (Unsupported) is still undecided.
- **Instances that move** (all expected invalid): XSD 1.0 `particlesZ026.v`, `schU3.i`, `schU4.i`, `schU5.i`, `ste110.i`, `s3_10_6v01i`, `s3_10_6v02i`, `s3_10_6v04i`, `s3_10_1ii08i`, `s3_10_1ii09i`. XSD 1.1 `schU3.i`, `schU4.i`, `schU5.i`, `ste110.i`, `over027.n01`.
- **One undecided test becomes a wrong verdict.** XSD 1.1 `reK88.v` expects a valid instance, but our regex parser rejects the schema's pattern `\p{IsaA0-a9}`. It was "not implemented" and is now an honest wrong verdict; the cause is the regex engine, not this change. The `xsd/xsd11/*` line in `tests/expected-failures.txt` covers it.
- **The suite metadata is not edited.** `schU3`, `schU4` and `schU5` list their schema test as `indeterminate`, and the schema test already passes either way.

**Result.** XSD 1.0: 39,328 of 39,410 pass (was 39,318), 39 wrong verdicts. XSD 1.1: 41,524 of 41,614 (was 41,519), 44 wrong verdicts (was 43, because of `reK88.v`). No test that passed before fails now. The floors are 39,326 and 41,522.

## Phase 7, slice 67: a not-well-formed instance is invalid

- **An instance document that is not well-formed XML is invalid** (`pscontents00201m1`, `pscontents00301m2`, `pscontents00302m2`, "Negative"; both versions). Such a document has no information set to be valid. The validator reported "the instance is not readable" and left the verdict undecided; it now answers Invalid, with the parser's message. The three tests mismatch tags or begin a name with `-`, and their suite expectation is invalid.
- **Scope.** Only a well-formedness error from the XML parser counts. A file the process cannot open still fails with an exception, as before. The change is in the internal file-based entry point, `InstanceValidator.ValidateFile`; an `XDocument` has already been parsed.
- **XML 1.1 documents** are not affected here: the suite's XML 1.1 tests are still held back separately (Phase 10).
- **Not read from the specification.** The rule is inferred from the tests' description ("the item must simply be well-formed XML") and expected results.

**Result.** XSD 1.0: 39,331 of 39,410 pass (was 39,328). XSD 1.1: 41,527 of 41,614 (was 41,524). Wrong verdicts unchanged (39 and 44). No test that passed before fails now. The floors are 39,329 and 41,525.

## Phase 7, slice 68: xs:QName attributes in assertions

- **An assertion sees an `xs:QName` attribute as a QName** (`assert024.v1`; XSD 1.1 only). The tree an assertion runs on carried no annotation for QName attributes, so any assertion on an element with one was left undecided ("needs a typed value the validator cannot annotate yet"). The annotation is now `xs:QName`. A list, union or NOTATION type is still not annotated.
- **The typed value is read against the namespaces in scope at the attribute's element.** `@name eq xsd:QName('xsd:element')` is true when the prefix is bound to the schema namespace there, whatever prefix the instance uses, and false when it is bound elsewhere. Atomization of a QName-annotated node casts its string value with the in-scope namespaces of the node; this is the one place that cast is not "from untyped", since the XPath cast from `xs:untypedAtomic` to `xs:QName` is an error and a typed value is not a cast. Nodes with any other annotation are atomized as before.
- **Not read from the specification.** Inferred from the test ("the subtree being validated must include copies of in-scope namespaces") and the XDM description of typed values.

**Result.** XSD 1.0: 39,331 of 39,410 pass (unchanged). XSD 1.1: 41,528 of 41,614 (was 41,527): 1 test. Wrong verdicts unchanged (39 and 44). No test that passed before fails now. The XSD 1.1 floor is 41,526.

## Phase 7, slice 69: a hint that conflicts with the given schema is dropped

- **With schema documents given, a hinted document that cannot combine with them is dropped, and the other hints are still used** (`schA7.i`; both versions). The test gives a schema for `ns-a`; its instance's `xsi:schemaLocation` names a second `ns-a` document, which redeclares what the first declares, and a `ns-b` document. Combining all three was invalid, so the checker fell back to the given schema alone and the `ns-b` element was left undecided ("a schema location hint may decide this element"). The hinted documents are now added one at a time, each kept if the schema is still valid and dropped if not. The suite lists this instance as `indeterminate`, so either verdict passes; the instance is now valid.
- **Scope.** Only when schema documents are given. An instance whose hints are its only schema keeps the old rules (a hinted document that is not a valid schema leaves it with none). A conflict between two hints that name one namespace with different documents is still reported (addB156, addB158).
- **A judgement, not a rule from the specification.** Hints are advisory, and the given documents win a clash; I have not checked that against the specification text.

**Result.** XSD 1.0: 39,332 of 39,410 pass (was 39,331). XSD 1.1: 41,529 of 41,614 (was 41,528). Wrong verdicts unchanged (39 and 44). No test that passed before fails now. The floors are 39,330 and 41,527.

## Phase 7, slice 70: huge occurrence bounds in an ambiguous model

- **A bound the element cannot reach is treated as unbounded** (`particlesZ035_a.i`, `particlesZ036_b1.i`, `particlesZ036_b2.i`, `particlesZ036_c.v`; both versions). These models are ambiguous and have huge counters, for example `(sequence(a{1..100000000}){1..100000000} | b)*`: every `a` may continue the inner run or start a new one. The validator follows an ambiguous model by keeping every alternative; with counters that large the alternatives differ by count, so after a thousand elements the exploration bound was hit and the verdict was left undecided ("too ambiguous to follow").
- **How.** When an element's content frame starts, the model's finite `maxOccurs` values that exceed the element's number of child elements are replaced by unbounded. Those bounds cannot be reached by that element, so the element is accepted or rejected exactly as before, but the states that differed only in a count now coincide. The cap is made only when the type has a finite `maxOccurs` above 1, and the model itself is not changed (the cap is per element). `minOccurs` is never touched, so a minimum above the number of children is still never met.
- **Exploration bound unchanged.** The cap of 1,024 alternatives stays as the guard for a model that is ambiguous without huge counters.
- **Not read from the specification.** This is an equivalence on finite input, not a rule of the specification; the four tests' expected results (valid or invalid) agree with it.

**Result.** XSD 1.0: 39,336 of 39,410 pass (was 39,332). XSD 1.1: 41,533 of 41,614 (was 41,529). Wrong verdicts unchanged (39 and 44). No test that passed before fails now. The floors are 39,334 and 41,531.

## Phase 7, slice 71: triage of the wrong verdicts

This slice changes no code. It sorts the 39 (XSD 1.0) and 44 (XSD 1.1) tests that fail with a wrong verdict, from the net8.0 reports after slice 70, by cause. "Wrong verdict" means the message contains "Expected". Causes were read from each test's description and schema in the suite; no specification text was read, so a rule named below is the one the suite description names.

**Not worth fixing, or not fixable by us (50 results).**

| Cause | XSD 1.0 | XSD 1.1 | Tests |
| --- | --- | --- | --- |
| `length` beside `minLength` or `maxLength` in one step; the suite has no version and expects the XSD 1.0 error | 0 | 30 | `*_length006_*` and `*_length007_*` (see slice 40). Corrected in slice 98: XSD 1.1 does not allow it, and these pass now |
| Regular-expression results that depend on the Unicode version or on the engine | 8 | 2 | `reS17`, `reS38`, `reS51`, `reT17`, `reT38`, `reT51`, `reU6`, `reZ004v`; XSD 1.1 `reK88`, `reK88.v` Corrected since: `reK88` passes (slice 98) and the rest too (slice 99). |
| XSD 1.1 `notQName` / `notNamespace` run without a version, so XSD 1.0 rejects them | 5 | 0 | `s3_10_6v01s`, `s3_10_6v02s`, `s3_10_6v04s`, `s3_10_1ii08s`, `s3_10_1ii09s` |
| XSD 1.0 reading that a schema holds an invalid `anyURI` (the XSD 1.0 run only) | 4 | 0 | `anyURI_a001`, `anyURI_a003`, `anyURI_b004`, `anyURI_b006` Corrected in slice 99: three pass, and `b006` is a disagreement with the suite. |
| XSD 1.0 attribute-wildcard intersection erratum | 1 | 0 | `wildZ013` |

**Fixable, grouped by the slice that would fix them (33 results).**

| Slice | Tests | XSD 1.0 | XSD 1.1 |
| --- | --- | --- | --- |
| Datatype consistency: an `enumeration` value must be valid for its base type (an empty `IDREFS` list, an empty `QName`); a derived `minExclusive` must not reach the base `maxExclusive`; a `QName` whose prefix is `xmlns` is not a QName | `IDREFS_enumeration001_409`, `NMTOKENS_enumeration001_452`, `QName_enumeration001_298`, `int_minExclusive006i_723`, `QName009_2092.v` | 5 | 5 |
| Identity constraints: a schema whose `unique` precedes `complexType` in an element (`idZ003`); a `unique` over nilled elements (`idF018.i`); a `redefine` case to inspect (`idB005`); `attP031.i` (a prohibited attribute with a fixed value, valid in XSD 1.0) | `idZ003`, `idF018.i`, `idB005`, `attP031.i` | 4 | 2 (`idZ003`, `idF018.i`) |
| Element restriction checks in both versions: the restricting element's type derived by extension (`particlesIj008`), an `all` restricted to a `sequence` with a changed minimum (`particlesK006`), `block` on a restricted element (`particlesIg003.v`; cause not yet confirmed) | `particlesIj008`, `particlesK006`, `particlesIg003.v` | 3 | 3 |
| Large `maxOccurs` and the unique-particle rule (`particlesZ033_c`; also `particlesZ033_g` in XSD 1.1) | `particlesZ033_c`, `particlesZ033_g` | 1 | 2 |
| XSD 1.0 structural restriction rules: the suite calls these "invalid restriction which becomes valid in XSD 1.1", and we accept them under XSD 1.0 | `addB118`, `groupH021v`, `particlesHa161`, `particlesHb008`, `particlesZ001.i`, `particlesZ023`, `particlesZ024`, `particlesZ028` | 8 | 0 See slice 100. |

The counts check: XSD 1.0 is 5 + 4 + 3 + 1 + 8 = 21 fixable plus 18 not fixable (8 + 5 + 4 + 1) = 39; XSD 1.1 is 5 + 2 + 3 + 2 = 12 fixable plus 32 not fixable (30 + 2) = 44.

**Suggested order.** Datatype consistency first (the smallest and the most self-contained, 10 results), then identity constraints, then the element restriction checks. The XSD 1.0 structural restriction rules are the largest group and need the XSD 1.0 particle-derivation rules rather than the XSD 1.1 language check we use for both versions; do them last. Tests classified above stay in the reports as wrong verdicts; `tests/expected-failures.txt` is unchanged.

**Result.** No change to the pass counts: XSD 1.0 is 39,336 of 39,410 and XSD 1.1 is 41,533 of 41,614. The floors are unchanged.

## Phase 7, slice 72: datatype consistency

- **An enumeration value of a list type must satisfy the length facets inherited from the base** (`IDREFS_enumeration001_409`, `NMTOKENS_enumeration001_452`). An empty value is a list of no items, which `xs:IDREFS` and `xs:NMTOKENS` do not allow (their `minLength` is 1). The same check covers `length` and `maxLength`.
- **An enumeration value of an `xs:QName` type must be a QName** (`QName_enumeration001_298`): an empty value, or one that is not an NCName with an optional NCName prefix, is a schema error. Whether the prefix is bound is not checked at this point.
- **Two exclusive bounds that meet across derivation steps are an error** (`int_minExclusive006i_723`). A restriction whose `minExclusive` equals the `maxExclusive` it inherits (or the reverse) leaves no value. When both bounds are written in the same step they may still be equal, as before; the suite has no test either way.
- **The prefix `xmlns` is never bound** (`QName009_2092.v`): an element value such as `xmlns:p` is not a valid `xs:QName`, even when `p` is declared.
- **Not read from the specification.** All four rules are inferred from the suite's expected results; the exclusive-bounds rule in particular is chosen to fit the cases the suite lists (base `maxExclusive` 10 with a derived `minExclusive` of 9, 10 and 11).

**Result.** XSD 1.0: 39,341 of 39,410 pass (was 39,336), 34 wrong verdicts (was 39). XSD 1.1: 41,538 of 41,614 (was 41,533), 39 wrong verdicts (was 44). No test that passed before fails now. The floors are 39,339 and 41,536.

## Phase 7, slice 73: identity constraints and the order inside an element declaration

- **A type or an `alternative` after an identity constraint is an error** (`idZ003`; both versions). The suite's schema puts `unique` and `keyref` before the `complexType` of an element. The accepted order is the annotation, then the type, then the alternatives (XSD 1.1), then the constraints. Before, the checker accepted the children in any order.
- **A field that selects a nilled element is invalid when the element's type has no simple value** (`idF018.i`; both versions). The element `uid` is declared without a type, so its type is `xs:anyType`; `.` selects a complex-typed element and that is an error whether or not it is nilled. A nilled element of a simple type still has no field value and is left out of a `unique` table, as before. The check order in the validator changed: the type is looked up first and the nil check follows.
- **Not read from the specification.** Both rules are inferred from the suite. For `idF018.i` the description says only "instance member (a)=nil, string; instance member (b)=nil"; the reading above is the one that makes the first element (typed `xs:string` by `xsi:type`) valid and the second invalid, which is what the test needs.
- **Looked at and left alone.**
  - `attP031.i` (XSD 1.0): a prohibited attribute with a fixed value, present in the instance. The suite expects valid in XSD 1.0 and invalid in XSD 1.1. We report it invalid in both. No rule that gives "valid" was found, so it is a known wrong verdict.
  - `idB005` (XSD 1.0): see slice 32. The test intends a repeated `id` across a redefining and a redefined document; the checker does not compare `id` values across documents. XSD 1.1 passes it because a missing type is an error there.

**Result.** XSD 1.0: 39,343 of 39,410 pass (was 39,341), 32 wrong verdicts (was 34). XSD 1.1: 41,540 of 41,614 (was 41,538), 37 wrong verdicts (was 39). No test that passed before fails now. The floors are 39,341 and 41,538.

## Phase 7, slice 74: element types in a restriction, and block up to `xs:anyType`

- **A restricted element's type may not be reached through an extension step** (`particlesIj008`; both versions). In a restriction, an element whose type is derived from the base element's type by extension is an error, whatever the rest of the chain. A type that is the base element's type, or is derived from it by restriction only, is still accepted. The test that was already passing (`particlesIj007`, the base type derived by extension and the restricting type its base) is unchanged.
- **`block` on an element covers every step up to `xs:anyType`** (`particlesIg003.v`; both versions). An element with no type has the type `xs:anyType`, and a type named by `xsi:type` is checked step by step up to it. Before, only a simple type was checked against a blocked `restriction`. A complex type with no explicit base derives from `xs:anyType` by restriction, so `block="restriction"` now rejects an `xsi:type` of a type that extends such a type.
- **Looked at and left alone.** `particlesK006` (both versions): an `all` group with `minOccurs="0"` whose element `a1` is required, restricted to a sequence in which `a1` is optional. Compared by what each accepts, the restriction is valid (both accept the empty sequence). The suite expects an error; that matches a rule that compares the particles one by one (the XSD 1.0 structural rules in the slice 71 triage), not the language comparison used here. It stays a wrong verdict.
- **Not read from the specification.** Both rules are inferred from the suite's expected results.

**Result.** XSD 1.0: 39,345 of 39,410 pass (was 39,343), 30 wrong verdicts (was 32). XSD 1.1: 41,542 of 41,614 (was 41,540), 35 wrong verdicts (was 37). No test that passed before fails now. The floors are 39,343 and 41,540.

## Phase 7, slice 75: a clash behind huge occurrence bounds

- **The unique-particle check retries with small counters when it was cut short** (`particlesZ033_c`; both versions). The check follows the content model state by state and stops after 300 states. A model such as `(e1{7922..10000}, e2){56..100}` has a state for every count, so the check stopped long before it reached the clash `e1{1..5}` followed by `e1`, and the model was accepted. When no clash is found and the check was cut short, it now runs again on a copy of the model in which each minimum above two is two and each range wider than two is two wide (unbounded stays unbounded). The copy keeps whether an element may repeat and whether it may stop, which is what a clash needs, without a state for every count.
- **Only used after a cut-short check.** A model whose first check finishes is judged exactly as before.
- **Not proved.** That a counter above two behaves as two for this check is a reasoning step of mine, not a rule from the specification; no model in the suite behaves differently with it, and the unit tests cover a clash and a clash-free model with huge bounds.
- **Looked at and left alone.** `particlesZ033_g` (XSD 1.1 only): the suite expects an error and XSD 1.0 gives one. The model has an element followed by a wildcard that accepts the same name, which XSD 1.1 allows, so this looks like another no-version test that expects the XSD 1.0 answer. I did not confirm that no other error is intended.

**Result.** XSD 1.0: 39,346 of 39,410 pass (was 39,345), 29 wrong verdicts (was 30). XSD 1.1: 41,543 of 41,614 (was 41,542), 34 wrong verdicts (was 35). No test that passed before fails now. The floors are 39,344 and 41,541.

## Phase 7, slice 76: XSD 1.0 compares the occurrence ranges of a restriction

- **XSD 1.0 maps each particle of a restriction onto one of the base's and compares occurrence ranges** (`addB118`, `particlesHa161`, `particlesHb008`; XSD 1.0 only). XSD 1.1 compares what the two types accept, which is why an optional element could restrict a required one inside an optional group: both accept the empty content. XSD 1.0 rejects it. After the language comparison passes, a second check runs for XSD 1.0 only, on the elements and the sequence and choice groups of the two content models:
  - a derived element maps onto a base element with a matching name, and its `minOccurs` and `maxOccurs` must lie within the base element's;
  - a derived element against a base group is taken as a group of the base's kind that holds only that element;
  - a derived group against a base element is an error, unless the base element heads a substitution group;
  - two sequences map in order, and the base particles skipped between must be emptiable; two choices map in order, with the skipped ones free;
  - the two groups themselves must have occurrence ranges within each other's (only for two groups of the same kind);
  - particles with `maxOccurs="0"` are dropped first, and the check passes if either the particles as written or the particles with pointless groups removed map.
- **Answers yes when it cannot tell.** All groups, a sequence against a choice, wildcards and elements it does not model are not judged here, so the check only ever adds errors that the rules above name.
- **Not read from the specification.** The rules are written from the suite's cases; the specification was not read. A derived particle that finds no counterpart is left to the language check.
- **A pair of tests that cannot both pass** (`particlesZ001` and `particlesZ001.i`; XSD 1.0). The schema test expects the schema valid and the instance test expects the instance invalid, for a restriction the suite calls invalid in XSD 1.0 and valid in XSD 1.1. Before this slice the schema test passed and the instance test failed; now the reverse. No rule separates it from `particlesHa161`, which is the same pattern and expects an error.
- **Not fixed.** `groupH021v` (restricting a choice of two group references to one of them), `particlesZ023`, `particlesZ024` and `particlesZ028` (restrictions involving groups after pointless groups are removed) are still accepted. A stricter version that also removed pointless groups first rejected them but also rejected valid restrictions (`particlesHa165`, `particlesV003`, `particlesV009`, `mgH014`, `elemZ027_a`), so it was loosened as described.

**Result.** XSD 1.0: 39,349 of 39,410 pass (was 39,346), 26 wrong verdicts (was 29): three tests fixed and one trade, `particlesZ001.i` fixed and `particlesZ001` now failing. XSD 1.1 is unchanged at 41,543. The floors are 39,347 and 41,541.

## Phase 7, slice 77: cleanup and verification

No library code changes in this slice.

- **The 3-test XQuery difference between local and CI is explained.** Compared test by test with the CI report of the run for PR #140, `qt3/xq10/prod-DirElemContent.whitespace/Constr-ws-genenclexpr-2`, `qt3/xq10/prod-Literal/K2-Literals-28` and `qt3/xq10/prod-Literal/K2-Literals-39` fail locally (21,505 passed) and pass on CI (21,508). They depend on the line endings of the checked-out catalog: a Windows checkout with `autocrlf` gives CRLF and they fail, a Linux checkout gives LF and they pass. `tests/expected-failures.txt` already carried that reason. QT3 XPath 2.0 matches exactly (15,307 on both).
- **XSD suites on net48.** The XSD 1.0 and 1.1 runs on net48 give the same totals as net8.0 (39,349 and 41,543 passed, 26 and 34 wrong verdicts), with no per-test difference against the net8.0 results. Slices 54 to 76 had not been run on net48 before.
- **Full Release conformance run on net8.0.** 27 of 27 harness and suite tests pass.
- **`tests/expected-failures.txt`.** The reason text on the `xsd/xsd10/*` and `xsd/xsd11/*` lines no longer says "slices 3 to 8". It now points at the remaining wrong verdicts and "not implemented" results documented in this file.

## Phase 7, slice 78: restrictions between content models with many counter states

The restriction check explores the two content models together, one element name at a time, and gave up after 400 pairs of states ("restriction of a content model too large to compare"). Three tests hit that limit in both suites: `particlesHb011`, `particlesT014` (schema and instance test) and `particlesV001`.

- **Two more tries before giving up.** After the existing tries (the exact comparison, then the comparison with bounds above 16 replaced by small ones that keep their order), `ContentModel.CheckRestriction` now tries (1) the exact comparison again with 5,000 pairs of states, and (2) the compressed comparison with every bound above 8 replaced, also with 5,000 pairs. The first of these is exact. `particlesHb011` and `particlesV001` are decided by it (XSD 1.0 invalid and XSD 1.1 valid for `Hb011`, valid for `V001`).
- **The last try is an approximation.** `particlesT014` needs it: its base repeats a choice of elements counted up to 100, and the exact comparison needs more than 5,000 pairs. The compression keeps equal bounds equal and smaller bounds smaller, but it can misjudge bounds that add up (for example two adjacent repeats against one larger one), as the first compression can. It runs only when the tries before it have failed, so a verdict that was reached before is unchanged. A model that is still too large after it is reported as not supported, as before.
- **Cost.** The deciding try takes about 1 to 2 seconds for `particlesT014` and well under a second for the other two.
- **Not read from the specification.** The slice follows the suite's expectations; the specification was not read.

**Result.** XSD 1.0: 39,353 of 39,410 pass (was 39,349), 26 wrong verdicts. XSD 1.1: 41,547 of 41,614 pass (was 41,543), 34 wrong verdicts. No test that passed before fails. The "not implemented" results that remain in both suites are the XML 1.1 documents of Phase 10. The floors are 39,351 and 41,545. New unit tests are in `LargeRestrictionComparisonTests` (4 tests, 3 of which fail without the change).

## Phase 7, slice 79: remaining XSD 1.0 rule gaps

Two XSD 1.0 rules, each written from one suite case; the specification was not read for either.

- **An attribute wildcard union XSD 1.0 cannot state** (`wildZ013`; code `cos-aw-union`). An extension unions its attribute wildcard with its base type's. In XSD 1.0, `##other` leaves out the target namespace and the absent namespace. When one wildcard is `##other` and the other is a set that holds the absent namespace but not the target namespace (for example `##local b c`), the union leaves out only the target namespace, and the extension is an error. XSD 1.1 states that union, so the same schema is valid there, as the suite expects. The error is raised for XSD 1.0 only, in `ExtendWildcard`, using `Wildcard.UnionNotExpressibleIn10`. A set with the target namespace and no absent namespace, or with both, is still valid.
- **A restriction of an `xs:all` group, element by element** (`particlesK006`). In the second pass of slice 76 (XSD 1.0 only), a sequence restricting an `xs:all` group, and a single element restricting one, map each element onto the group's element of the same name, in any order, and the element's occurrence range must lie within that element's. `particlesK006` restricts an optional group holding a required `a1` by a sequence with an optional `a1`; the language comparison accepts it (and XSD 1.1 is right to), but XSD 1.0 does not. Anything the rule does not model is left to the language comparison. (Since slice 100 the XSD 1.0 rules of §3.9.6 do this, and the earlier mapping is gone.)

**Left as they are.**
- `particlesK006` in XSD 1.1: the suite expects "invalid" with no version, and the restriction is valid by the language comparison XSD 1.1 uses, so this is a suite quirk of the same kind as the XSD 1.1 length tests.
- `idB005` in XSD 1.0: the schema declares `type="keyinfo"` where the redefined type is `keyInfo`, and it repeats the `id` `foo123` of the redefined document. the checker tolerates an element whose type is missing in XSD 1.0 (earlier slices kept that for other tests), so the schema is valid. The suite's reason ("a redefined object with ID='foo123'") and the missing type cannot be told apart, and no change was made.
- `particlesZ033_g` in XSD 1.1: the test needs a wildcard overlap that XSD 1.1 allows, and the suite gives no version; a suite quirk.
- `attP031.i` in XSD 1.0: the suite expects the instance valid although its only attribute is `use="prohibited"`; no rule separates it.

**Result.** XSD 1.0: 39,355 of 39,410 pass (was 39,353), 24 wrong verdicts (was 26). XSD 1.1: unchanged at 41,547, 34 wrong verdicts. No test that passed before fails. The floors are 39,353 and 41,545. New unit tests are in `Xsd10WildcardUnionAndAllRestrictionTests` (8 tests, 2 of which fail without the change).

## Phase 7, slice 80: the results that stay

This slice changes no code. It lists every XSD result that is not a pass after slice 79, from the net8.0 reports, with the cause of each, and so replaces the tables of slice 71, which counted tests that later slices fixed. "Wrong verdict" means the message contains "Expected". Causes were read from each test's description and schema in the suite and from the slices named; the specification was not read for any of them.

**XSD 1.0: 55 of 39,410 are not passes (24 wrong verdicts and 31 "not implemented").**

| Cause | Tests | Why it stays |
| --- | --- | --- |
| Regular expressions that depend on the Unicode version or the engine (8) | `reS17.v`, `reS38.v`, `reS51.i`, `reT17.i`, `reT38.i`, `reT51.v`, `reU6.i`, `reZ004v.v` | The suite marks the expectation by Unicode version (`reS17` expects `\d` to match U+1369, an Ethiopic digit, with a `Unicode_4.0.0` variant); the character data of the platform's `Regex` is not the version the expectation names. Corrected in slice 99: the run claimed the wrong Unicode version, and these pass or no longer apply. |
| XSD 1.1 wildcard keywords run without a version (5) | `s3_10_6v01s`, `s3_10_6v02s`, `s3_10_6v04s`, `s3_10_1ii08s`, `s3_10_1ii09s` | `notQName` and `notNamespace` are XSD 1.1; the suite gives no version, so the XSD 1.0 run correctly rejects them. |
| An `anyURI` that XSD 1.0 reads as invalid (4) | `anyURI_a001`, `anyURI_a003`, `anyURI_b004`, `anyURI_b006` | XSD 1.0 rejects, for example, an `anyURI` that starts or ends with a colon. The Core caster accepts every string, as XSD 1.1 does (F&O 1.0 §17.1.1 leaves the check implementation-defined), and the Core caster is shared with XPath. |
| XSD 1.0 structural restriction rules left unfixed (4) | `groupH021v`, `particlesZ023`, `particlesZ024`, `particlesZ028` | Slice 76 compares occurrence ranges of a restriction in XSD 1.0. A stricter version rejected these four, but it also rejected five valid restrictions (`particlesHa165`, `particlesV003`, `particlesV009`, `mgH014`, `elemZ027_a`), and no rule that separates them was found. See slice 100. |
| A pair that cannot both pass (1) | `particlesZ001` (schema test) | The suite expects the schema valid and `particlesZ001.i` invalid for one restriction, the same shape as `particlesHa161` (expected an error). Slice 76 keeps `.i` and `Ha161` correct and lets the schema test fail. See slice 100. |
| A repeated `id` across a redefine (1) | `idB005` | The schema also holds a missing type (`keyinfo` for `keyInfo`), which the checker tolerates in XSD 1.0; the two causes cannot be told apart. See slice 79. See slice 100. |
| A prohibited attribute in an instance (1) | `attP031.i` | The suite expects valid for an attribute with `use="prohibited"` and a fixed value; no rule was found. See slice 100. |
| XML 1.1 documents (31) | 9 schema documents that are XML 1.1, and 22 instance tests whose schema is one of them | Phase 10 reads XML 1.1. |

**XSD 1.1: 67 of 41,614 are not passes (34 wrong verdicts, 31 "not implemented" and 2 without an expectation).**

| Cause | Tests | Why it stays |
| --- | --- | --- |
| `length` beside `minLength` or `maxLength` in one step (30) | `*_length006_*` and `*_length007_*` of `string`, `normalizedString`, `token`, `language`, `Name`, `NCName`, `ID`, `IDREF`, `IDREFS`, `NMTOKEN`, `NMTOKENS`, `QName`, `NOTATION`, `anyURI`, `hexBinary` and `base64Binary` | (Corrected in slice 98: XSD 1.1 does not allow it; these pass now.) |
| An `xs:all` restricted to a `sequence` (1) | `particlesK006` | The suite has no version and expects the XSD 1.0 error. XSD 1.1 compares what the two types accept, and they accept it; XSD 1.0 gives the expected error since slice 79. |
| Large occurrence bounds and a wildcard overlap (1) | `particlesZ033_g` | Probably a suite quirk: the schema has an element and a wildcard that overlap, which XSD 1.1 allows, and the suite has no version. Not confirmed. |
| Regular expressions (2) | `reK88`, `reK88.v` | The suite expects XSD 1.0 to reject `\p{IsaA0-a9}` and XSD 1.1 to accept it (an unknown Unicode block name); the regex translation rejects it in both, and the suite has no version here. Corrected in slice 98: XSD 1.1 accepts it, and these pass. |
| XML 1.1 documents (31) | as above | Phase 10. |
| No expectation for XSD 1.1 (2) | `attP029.v`, `attP031.i` | The test gives no expected outcome for XSD 1.1. |

**What is left of Phase 7.** The two wrong-verdict groups that could still be fixed are the four structural restriction tests and `idB005`; each needs the text of the XSD 1.0 rules, or an expectation from the suite that tells the cases apart. The XML 1.1 results wait for Phase 10. Nothing else in the XSD suites is "not implemented". (Corrected in slice 100: the structural restriction tests pass, and `idB005` has no rule to implement.)

**Result.** No change to the pass counts: XSD 1.0 is 39,355 of 39,410 and XSD 1.1 is 41,547 of 41,614. The floors are unchanged.

## Phase 7, slice 81: type annotations on validated trees

The validator (slices 3 to 80) decides whether a document is valid; it produced no tree, so nothing downstream could see a type. Phase 8 needs trees whose nodes carry their types, which design.md Section 7 lists as an output of the validator ("type annotation code, nilled property"). This slice adds that output. It changes no verdict, so the XSD pass counts and floors are unchanged.

- **Where annotations live.** The tree already held a type code per element and attribute. A tree now also holds, when it was validated, the registry that resolves its codes (`TinyTree.Types`) and the set of nilled elements (`TinyTree.IsNilled`), in a `TreeAnnotations` object that is null for trees that were not validated. `TreeBuilder` and `TreeReplay` pass them on through a new `IXdmAnnotationSink` (`UseTypes`, `Nilled`), so copying a validated tree keeps its types.
- **Types of a schema.** `CompiledSchema.TypeCodes` registers the types of one schema in a `TypeRegistry` of its own, the first time each is needed, base type first: a user-derived atomic type becomes an `AtomicType`, a list of an atomic type a `ListSchemaType`, other lists and unions a `SimpleSchemaType`, and a complex type a `ComplexSchemaType` whose base is its base type (or `xs:anyType`). Built-in simple types keep their fixed codes. Codes of two schemas are not comparable; a tree resolves its codes through its own registry.
- **A later type of the same name takes the name over.** `TypeRegistry.Register` used to refuse a second type with a name already registered. A redefinition registers after the type it redefines, so the later user type now replaces the earlier one in the by-name table, and both keep their codes. A built-in name still cannot be taken over.
- **`InstanceValidator.ValidateAnnotated`.** Validates an `XDocument` and, when it is valid, returns it as a tree. An element carries the code of its complex type, or of its simple type when it has none; an attribute the code of its simple type; an element with `xsi:nil` true is nilled. Elements the validation did not assess (skipped wildcard content) are annotated `xs:anyType` and such attributes `xs:untypedAtomic`. These choices follow design.md Section 7 and the PSVI-to-XDM mapping as I know it; the specification was not read, and the unit tests state them.
- **Not in this slice.** Typed values (atomisation of a node of a user-defined type), `is-id` and `is-idrefs` (they follow from the type chain and need no storage), attributes a schema would default, and a streaming validator: the tree is still built from a validated `XDocument` afterwards. Nothing is public yet; there is no `PublicApiAnalyzers` change.

**Result.** XSD 1.0: 39,355 of 39,410 and XSD 1.1: 41,547 of 41,614, unchanged. New unit tests: `TypeAnnotationTests` (12) and two registry tests in `TypeSystemTests`.

## Phase 7, slice 82: a validating pipeline stage

`ValidatingSink` (internal, in `XmlZoat.Schema.Validation`) is an `IXdmEventSink` that validates the document sent to it. It collects the events of one document, validates the result with `InstanceValidator.ValidateAnnotated` when `EndDocument` arrives and, if the document is valid, replays it to the next stage with its type annotations (the next stage receives the schema's type registry when it is an `IXdmAnnotationSink`, as `TreeBuilder` is). A document that is not valid is not passed on; `Result` holds the verdict.

What this is and is not:

- **It buffers the document.** The validator works on a whole tree, so memory is not bounded by the depth of the document. The slice provides the event interface, so validation can sit behind a transformation's result or a parser, not a streaming algorithm.
- **One document per sink.** A second `StartDocument` raises `InvalidOperationException`, as do attributes or namespaces after content.
- **The base URI is not kept** through the buffered document.
- **No verdict changes.** Only a new class and unit tests were added; the conformance suites are untouched.

Still to do for Phase 7: a public `SchemaSet` API, typed values for annotated nodes, and `xsl:import-schema`, `import schema` and `validate` wiring.

## Phase 7, slice 83: the public schema API

`SchemaSet` (namespace `XmlZoat`, in the Schema assembly) is the first public schema type. It is a thin, tracked surface over the checker and validator that already exist:

- `SchemaSet.Compile(paths, resolver, version)` assembles schema documents; `SchemaSet.Parse(xml, version, baseUri, resolver)` compiles one document given as text. A schema that is not well-formed, breaks a component constraint or uses a construct the checker does not support raises `XmlZoatStaticException`. The error's name is in the XSD namespace and its local name is the constraint code of the first error (for example `src-resolve`), or `schema-not-supported`.
- `Validate(XDocument)` and `Validate(string)` return a `SchemaValidationResult`: `Validity` (`Valid`, `Invalid`, or `Unknown` when the validator does not model a construct the document uses), a `Message`, and, for a valid document, `Document`, the tree with its type annotations from slice 81. A document that is not well-formed raises `XmlZoatDynamicException`.
- A set is immutable once compiled and is validated from many threads in a unit test.

Decisions:

- **No file access by default.** `Compile` has no overload without a resolver, and `Parse` follows no `xs:include` or `xs:import` unless a resolver is given. A path is passed to the resolver as a `file:` URI. `xsi:schemaLocation` hints are not followed by the public API.
- **A document is parsed with its DTD's internal subset only** (nothing external is read), the same as for schema documents.
- **One message, no line numbers yet.** The validator reports the first violation as text; constraint codes with line and column on the validation result come later with the streaming rework.
- **Not yet in the API:** validating an `XdmNode` or an `XmlReader`, `ValidationMode` (strict, lax, skip), typed values on the result tree, and the `XmlProcessor` entry point of `docs/design.md` Section 12, which will own a `SchemaSet` factory. These are listed here so they are not read as done.

## Phase 7, slice 84: typed values on validated trees

A validated tree now holds the typed value (XDM 1.0 §5.15) of its elements and attributes, and atomization uses it.

- **Stored in the tree.** `TreeAnnotations` keeps the atoms the validator derived for an element or an attribute, and the elements with element-only content. `IXdmAnnotationSink` gained `TypedValue`, `AttributeTypedValue` and `ElementOnlyContent`, so `TreeBuilder` records them and `TreeReplay` copies them with the tree.
- **What the validator gives.** For a node of a simple type (or an element with simple content) the value is annotated with that type: a derived atomic type, the member type that matched for a union, or one value per item for a list. A nilled element and an element with empty content have no atoms. A mixed element, and an `xs:anySimpleType` node, keep the string value as `xs:untypedAtomic`. An element with element-only content has no typed value, and atomizing it raises `FOTY0012`.
- **Atomization.** `Sequences.Atomize` over a sequence yields every atom of a validated node, so an empty element contributes none and a list contributes several. The single-item form `Sequences.Atomize(Item)` raises `XPTY0004` for a node whose typed value is not exactly one atom; the callers that use it expect one value, so an empty or list-valued node is an error there rather than an empty sequence (a difference from the specification for arithmetic on an empty typed value; no schema-aware expression reaches it until the wiring slices).
- **A fix on the way.** A node annotated with a user-defined complex type used to fall into the built-in lookup in `Sequences.Atomize` and index outside the built-in table. Only built-in codes take that path now.
- **Cost.** The value is derived by validating the text a second time when the annotated tree is built, so annotated validation is slower than plain validation. Plain validation is unchanged.

Not in the slice: a default or fixed value the schema would supply for empty content is not applied (the node keeps its untyped text), values of list items whose item type is a union are not annotated with a member type, and `is-id` / `is-idrefs` are still read from the type chain. The mapping to typed values follows my reading of XDM, not the specification text.

## Phase 7, slice 85: `import schema` and `validate` in XQuery

The first slice where a schema reaches an evaluator.

- **Import.** The compiler sits below the schema processor, so it knows schemas through two internal interfaces (`ISchemaProvider`, `IImportedSchema`, in `XmlZoat.Expressions.Compilation`). `import schema` asks the provider for the schemas that serve the namespace, binds the prefix or the default element namespace the import names, and keeps the schemas for `validate`. Without a provider it is `XQST0009` as before; a namespace no schema serves is `XQST0059`; two imports of one namespace are `XQST0058`; a prefix bound to the empty namespace is `XQST0057`. The prefix and default-namespace rules are those of a module import. These error codes were not read from the specification.
- **The host supplies the schemas.** `XQueryOptions.Schemas` (public) takes `SchemaSet`s; a location hint is not read, so only supplied sets can be imported. `SchemaSet.TargetNamespaces` says which namespaces a set serves. The conformance harness compiles the `<schema>` elements of a test's environment and supplies them.
- **`validate`.** The operand must be one element or document node (`XQTY0030`); a document node needs exactly one element child and no text children (`XQDY0061`). An imported schema with a top-level declaration for the element validates it, through the validating stage of slice 82, and the result is a new node carrying the types and typed values of slices 81 and 84; an invalid node is `XQDY0027`. With no declaration, `strict` is `XQDY0084`, and `lax` gives a copy as before (the copy is not annotated `xs:anyType`, and the children of an undeclared element are not validated: a difference from `lax`).
- **Validated sources.** A `<source validation="strict|lax">` of a QT3 environment is replaced by the validated document when a schema of the environment can assess it, so typed paths are reached by `fn:data`, comparisons and `element(E, T)`. A source that no schema can assess stays as read.
- **`element(E, T)`.** A node of a validated tree is matched against its own registry's types, so a node of a user-defined type no longer falls into the built-in table, and a nilled element matches `element(E, T)` only when the type name ends in `?` (fn-nilled-44 and 45 depend on it).

Results: QT3 `XQ10` passes 21,721 of 21,994 (+216), and `XP20` 15,315 of 15,332 (+8), with no test that passed before failing. `tests/expected-failures.txt` lost the 224 tests that now pass, and the 199 `XQ10` entries that still fail say what they need.

What still fails, from the harness messages:

- **User-defined types by name** in `cast as`, `instance of`, `treat as`, constructor functions and sequence types (`XPST0051`, `XPST0008`): the static context only knows the built-in types. This is the next slice.
- **`schema-element()` and `schema-attribute()`** (`XPST0008`): the static context has no element or attribute declarations.
- **`fn:id`, `fn:idref` and `is-id`** on validated trees (33 `fn-id` and `fn-idref` entries): not wired to the annotations yet.
- **Static errors about schema components** (`XQST0036` and the like) come out as `XPST0008` or `XPST0051` for the same reason, and `misc-CombinedErrorCodes/XQST0058` expects the duplicate import to be found before the missing schema (`XQST0059`).
- **XSLT is not wired**: `xsl:import-schema` and `validation=` are still unsupported, and the XSLT 2.0 entries are unchanged.

## Phase 7, slice 86: schema types and declarations in the static context

The types and declarations of an imported schema are now in scope in a query.

- **Types by name.** `IImportedSchema` answers `FindType`, so an atomic type of an imported schema works in `cast as`, `castable as`, `instance of`, `treat as`, sequence types and as a constructor function (`t:Small('7')`), and any type works in `element(E, T)` and `attribute(A, T)`. A list or union type is not an atomic type (`XPST0051`).
- **Facets on a cast.** A user-defined atomic type now has an `IAtomicRestriction`, which `AtomicCaster` checks on every step of the derivation after the value is cast to the primitive type. The schema layer implements it with the validator's own facet checks, run on the canonical lexical form of the value (an `xs:decimal` always has a fraction part, so `12` is `12.0`; an `xs:double` or `xs:float` is `9.37E1`; this is how the pattern tests CastableAs653 to 658 want it, the last four from slice 87). A type whose facets the validator cannot decide is accepted. QName-based types are not covered (their value needs the namespaces in scope).
- **`schema-element(E)` and `schema-attribute(A)`.** A top-level declaration in an imported schema gives the test. An element matches if its name is E or a member of E's substitution group, its type is that of its own declaration or derived from it, and it is nilled only if the declaration is nillable. An attribute matches by name and declared type. A node of a tree that was not validated by the schema never matches. These rules are my reading of XPath 2.0 §2.5.4, not the specification text. An undeclared name is still `XPST0008`.
- **`fn:nilled`** returns the nilled property of a validated element; it was always false.

Results: QT3 `XQ10` passes 21,804 of 21,994 (+83 over slice 85) and `XP20` 15,319 of 15,332 (+4), with no test that passed before failing. `tests/expected-failures.txt` lost 87 entries; the 116 XQuery entries that remain are mostly:

- `fn:id` and `fn:idref` on typed IDs (26 tests whose result is not the expected element), and `is-id`.
- `XQST0036` (18 tests that expect a static error when an imported module uses schema components its own prolog did not import): not checked.
- Sources the validator cannot assess, so `element(E, T)` and `for $x as element(...)` find an untyped node (about 15 tests, `SpecialTypes`-style environments).
- `op-NOTATION-equal`, `xs:NOTATION` casts from QNames, and QName-based user types.

XSLT is still not wired.

## Phase 7, slice 87: `fn:id` and `fn:idref` on validated trees

`fn:id` and `fn:idref` already read the type annotations of a tree (an attribute or element typed `xs:ID`, `xs:IDREF` or `xs:IDREFS`), so a tree validated by a schema needed no new code in the functions. The failures were in the harness and in the facet check.

- **Harness.** A QT3 environment lists its `<source>` before its `<schema>`, and the context source was validated when it was read, before any schema was known. It stayed unvalidated, so no ID was typed. The context source is now validated on first use, after the whole environment is read. This also helps any other test whose environment lists the source first.
- **Canonical form of a double.** The facet check of a user-defined `xs:double` or `xs:float` type now uses the canonical form (`93.7` is `9.37E1`, zero is `0.0E0`), which settles CastableAs655 to 658.

Results: QT3 `XQ10` passes 21,855 of 21,994 (+51 over slice 86); `XP20` is unchanged at 15,319. No test that passed before fails. `tests/expected-failures.txt` lost 51 entries. The 67 XQuery entries that remain with the schema reason are mostly:

- `XQST0036` (18 tests), as before.
- `fn:idref` over a list or union of IDREF types, and a nillable IDREF (fn-idref-30 to 32).
- `op-NOTATION-equal`, `xs:NOTATION` casts and QName-based user types.
- Sources the validator does not assess, so a type test finds an untyped node (ForExprType038 and 039, with interleave content).

XSLT is still not wired.

## Phase 7, slice 88: `xsl:import-schema`

A stylesheet can now import schemas. The types and declarations they give are in scope in every expression, pattern and `as` attribute of the stylesheet, as they are in a query after slice 86.

- **Where a schema comes from.** An `xsl:import-schema` with an `xs:schema` child compiles it. Without one, the sets of the new public `XsltOptions.Schemas` that serve the `namespace` attribute are used; failing that, `schema-location` is resolved against the base URI of the declaration and compiled through `XsltOptions.Resolver`, so nothing is read unless the host allows it (`design.md` Section 6). No schema found is XTSE0220, a schema that does not compile is XTSE0220, and a child together with `schema-location` is XTSE0215. These codes are my reading, not read from the specification.
- **Scope.** All the declarations in the modules of a stylesheet are read before any other declaration is compiled, so their order does not matter and a schema imported in an included module is visible everywhere. A stylesheet in XSLT 1.0 mode ignores `xsl:import-schema` as before.
- **Not done.** Nothing validates yet: `validation` and `type` attributes, `xsl:validate`, `input-type-annotations` and `schema-element()` against validated source trees need the validating stage wired into the transformer, which is the next slice.

Results: XSLT 2.0 passes 5,603 of 6,298 (+72), XSLT 1.0 passes 1,895 of 1,928 (+1); no test that passed before fails. `tests/expected-failures.txt` lost 73 entries. 168 of the 695 XSLT 2.0 failures that remain say that validation of constructed nodes is not implemented.

## Phase 7, slice 89: typed sources and `input-type-annotations`

A source tree that a schema validated now runs through a stylesheet with its type annotations, and a stylesheet can remove them.

- **`input-type-annotations="strip"`** (on `xsl:stylesheet` or `xsl:transform` of any module; `preserve` and `unspecified` leave the source alone, and two modules that disagree are XTSE0265 as before). The source tree is copied without its annotations before the whitespace rules apply. Documents that `doc()` and `document()` load are never validated, so they need no stripping.
- **One schema, one set.** An `xsl:import-schema` that names a `schema-location` is served first by a host set (`XsltOptions.Schemas`) that was compiled from the same document (`SchemaSet.Compile` now records the full paths it compiled), then by a host set that serves its `namespace`, and only then compiled afresh. Types from two compilations of one document are different objects and never match, so a stylesheet whose source was validated by a host set must see that set's types.
- **Harness.** The XSLT engine compiles every `<schema>` of an environment, offers all of them to the stylesheet as `XsltOptions.Schemas`, and replaces a context source marked `validation="strict"` or `"lax"` by the validated document (the first schema with a matching global declaration). A schema that does not compile is left out. This is the same rule the QT3 engine follows.

Results: XSLT 2.0 passes 5,720 of 6,298 (+117), XSLT 1.0 is unchanged at 1,895; no test that passed before fails. `tests/expected-failures.txt` lost 117 entries. 171 of the 578 XSLT 2.0 failures that remain say that validation of constructed nodes (`validation` and `type` attributes, `xsl:validate`) is not implemented; that is the next slice.

## Phase 7, slice 90: validation of constructed nodes

`xsl:element`, `xsl:attribute`, `xsl:copy`, `xsl:copy-of`, `xsl:document`, `xsl:result-document` and literal result elements (`xsl:validation` and `xsl:type`) take the `validation` and `type` attributes, and the stylesheet takes `default-validation`.

- **`strip` and `preserve`.** `ConstructionSink` carries a strip flag that an instruction sets for the nodes it writes (`ConstructionSink.Strip`, `IConstructionMode`). `strip` gives copied elements and attributes `xs:untyped` and `xs:untypedAtomic`; `preserve` keeps what the nodes have, including the typed values, the nilled flag and the element-only mark, which the sink now forwards (it implements `IXdmAnnotationSink`). `default-validation` of the principal module is the default of every instruction that has no `validation` attribute; it defaults to `strip`.
- **`strict` and `lax`.** The instruction builds its nodes without annotations. `ValidatedConstructExpression` then validates each element or document node against the top-level declarations of the imported schemas (`IImportedSchema.Validate`), and writes the result with its annotations. `lax` keeps a node that no declaration covers. An attribute is checked against its top-level attribute declaration.
- **`type`.** An element is validated against the named type with no declaration (`IImportedSchema.ValidateAs`: the validator is given an `xsi:type` for the outermost element, which is removed from the result). An attribute is checked against the simple type and gets its typed value (`IImportedSchema.AnnotateAttribute`). The built-in types need no `xsl:import-schema`. An unprefixed type name is in the `xpath-default-namespace` in scope, not the default namespace of the stylesheet; that is inferred from the suite, not read from the specification. `xs:untyped` leaves the node as it was built.
- **Errors.** XTSE1505 for `validation` and `type` together, XTSE1520 for a type no schema has, XTSE1660 for `validation="strict"` or `"lax"` with no imported schema, XTTE1510 for an element or attribute that is not valid (or has no declaration under `strict`), XTTE1540 for a value not valid for the `type`, XTTE1535 for an attribute validated against a complex type, XTTE1550 for a document node that does not have exactly one element child and no text child, and XTTE1555 for a duplicate ID or an IDREF with no ID (recognised from the validator's message). The codes were taken from the test expectations, not read from the specification.
- **`string-length()` and `normalize-space()` without an argument** now use the string value of the context node. They atomized it, which is an error for a node of a list type (found by import-schema-066; the rule is from the function descriptions, not re-read from the specification).
- **Harness.** An XSLT assertion may use the prefixes in scope on the assertion element in the catalog (it could not before, so tests that named a type with a prefix declared there failed).
- **Annotations of content.** A node that is added to a parent takes the parent's treatment: under `validation="strip"` (the default) the annotations of the content are removed too, so a stylesheet that builds typed content says `default-validation="preserve"` or gives the parent `validation="preserve"` (match-173 expects the stripping). A node that stands alone, such as an item of a sequence, keeps what its instruction gave it. The document node of a variable with content is made as if by `xsl:document validation="preserve"`; that is inferred from the suite, not read from the specification.
- **Known limits.** `xsl:validate` is not built. QName and NOTATION values, ID and entity checks beyond those the schema layer makes, `xsi:schemaLocation` and the typed values of lists in a few more places are in the remaining failures.

Results: XSLT 2.0 passes 5,953 of 6,298 (+233), XSLT 1.0 is unchanged at 1,895, and QT3 gains four (fn-string-length-24 and fn-normalize-space-25 in both XP20 and XQ10, from the no-argument fix); no test that passed before fails. `tests/expected-failures.txt` lost 237 entries, and the reason of the schema entries that remain says what is left.

## Phase 7, slice 91: the XML namespace, NOTATION values and ID checks by node kind

- **`xsl:import-schema namespace="http://www.w3.org/XML/1998/namespace"`** needs no document: the processor supplies the declarations of `xml:lang` (a `xs:language` or the empty string), `xml:space` (`default` or `preserve`), `xml:base` and `xml:id`. They are used by `validation="strict"` on `xsl:attribute`, and `xml:id` is an ID, so `fn:id` finds it. The schema is a small text in `XsltCompiler.Schemas.cs`, not the W3C `xml.xsd`; the suite imports the namespace with no location (attribute-1501 to 1507).
- **A namespace-only import that finds no schema is not an error.** `xsl:import-schema` with no `schema-location` and no inline schema, and nothing the host has for the namespace, is ignored; a stylesheet that uses nothing from the namespace still runs (import-schema-178, 183, 184). A `schema-location` that cannot be found is still XTSE0220. Inferred from the suite, not read from the specification.
- **No document, no named start: `xsl:initial-template`.** With no source document, no initial mode and no initial template, a template named `xsl:initial-template` is the entry point. XSLT 3.0 defines that name; the XSLT 2.0 suite relies on it (attribute-1501 and others), so it is a deliberate deviation from a 2.0 processor, which reports XTDE0040.
- **ID and IDREF checks apply to a document node.** Validating an element on its own (`xsl:validation`, `xsl:element validation`, `xsl:copy-of` of an element) does not report a duplicate ID or an IDREF with no ID; validating a document node (`xsl:document validation`, a variable's document) does, as XTTE1555 (validation-1602, attribute-1506 and 1507 expect the error; validation-1601, 1603, 1604 and 1605 validate an element with duplicate IDs and expect success). `ValidatingSink.CheckIdentity` switches the checks. Inferred from the suite, not read from the specification.
- **An element with `xsi:type` and no declaration** is validated by the type under `strict` in XSLT (attribute-1506 builds `<doc xsi:type="xs:anyType">`; `IImportedSchema.ValidateByXsiType`). XQuery `validate strict` does not do this: cbcl-validateexpr-5 to 7 expect XQDY0084 for such an element. Both are inferred from the suite.
- **The implicit result document keeps the annotations of the nodes its instructions validated**, so `/*` of the principal result is not `xs:untyped` when its element was validated (validation-1601, 1603, 1604, 1605). An instruction that does not validate has stripped them already.
- **NOTATION and QName constructors.** A value cast to a type derived from `xs:NOTATION` or `xs:QName` is checked against the facets by its expanded name, with the prefix of the value standing for its own namespace; before, `one:not1-NOTATION-enumeration-Type('one:mp3')` was rejected because the prefix could not be resolved (notation-0401 to 0404, import-schema-065).
- **Harness.** The XPath of an XSLT assertion accepts `Q{uri}local`, which XPath 2.0 lacks: each uri gets a generated prefix. The schemas of the environment are in scope for `schema-element()` and `schema-attribute()` in an assertion.
- **Not done.** Unparsed entities of a source document for `xs:ENTITY` values (as-3301, as-3401, match-208, match-209), the rest of NOTATION equality and `instance of` cases (notation-01xx to 07xx), XTTE1545, `xsl:validate`.

Results: XSLT 2.0 passes 5,978 of 6,298 (+25), XSLT 1.0 passes 1,898 (+3), QT3 XQ10 gains notation-cast-3, and no test that passed before fails. XSD and XInclude are unchanged. 	ests/expected-failures.txt lost 29 entries.

## Phase 7, slice 92: typed QName and NOTATION values

- **A QName or NOTATION value has a typed value.** The simple-type validator gave no value for a type derived from `xs:QName` or `xs:NOTATION`, so `data()` of such a node returned its untyped text and `instance of` the schema type or `xs:NOTATION` was false (notation-0101 to 0702 and type-functions-0501). The value is now the expanded name, resolved with the namespaces in scope where the text was written, and carries the schema type.
- **XTTE1545.** A constructed attribute whose `type` or `validation` leads to a type derived from, or built by list or union from, `xs:QName` or `xs:NOTATION` is XTTE1545, whether or not the value is valid (error-1545a and import-schema-123 to 127; the condition is the one quoted in error-1545a, not read from the specification). `AttributeAnnotation.InvolvesQName` carries it.
- **ENTITY values in a tree are not checked.** A node validated by `IImportedSchema.Validate` or `ValidateAs` is built from events and has lost the DTD of its document, so every ENTITY value was reported invalid (as-3301, as-3401, match-208, match-209: the source names a parsed entity, which the suite accepts). `ValidatingSink.CheckEntities` is off for those; the XSD suite still checks entities against the document it reads from disk. This is a leniency inferred from the suite, not read from the specification.
- **Not done.** `xsi:schemaLocation` hints, typed values of lists in a few places, the error codes of several validation failures (XTTE1512, XTTE1515, XTTE0505, XTSE1530) and `xsl:validate`.

Results: XSLT 2.0 passes 6,003 of 6,298 (+25), XSLT 1.0 is unchanged at 1,898, and QT3 XQ10 gains the ten op-NOTATION-equal tests (21,868 of 21,994); no test that passed before fails. XP20, XSD and XInclude are unchanged. `tests/expected-failures.txt` lost 35 entries.

## Phase 7, slice 93: the error codes of validation in XSLT

The comments in the error tests of the suite quote the rules; the codes below follow them, not a reading of the specification.

- **XTTE1510, XTTE1512, XTTE1515.** An element or attribute validated under `strict` that is not valid is XTTE1510; under `strict` with no matching top-level declaration it is XTTE1512 (before, both were XTTE1510); under `lax` and not valid it is XTTE1515. A `type` that the value does not satisfy stays XTTE1540.
- **XTSE1520.** A `type` or `xsl:type` that is not a QName (`your::absent-type`) or uses a prefix that is not declared is XTSE1520 (it was XTSE0280).
- **XTSE1530.** `xsl:attribute` with a `type` that names a complex type is a static error (it was XTTE1535 at run time).
- **XTSE0215.** An `xs:schema` child whose target namespace differs from the `namespace` attribute of `xsl:import-schema` is XTSE0215 (import-schema-154). A schema document found by `schema-location` whose namespace differs stays XTSE0220 (import-schema-200 and 201).
- **XTSE0020.** `default-validation` on the stylesheet takes `preserve` or `strip`; `strict` is XTSE0020 (validation-0110), and `lax` is refused on the same footing. This is inferred from that one test, not read from the specification.
- **Known deviation, import-schema-137.** The test expects XTTE1510 from the outer element, whose content has an element no declaration allows. The reference processor validates while it builds the content in order, so the outer element's error comes first. An element is validated here when it is complete, so the inner `strict` element with no declaration raises XTTE1512 first. The test is listed in `tests/expected-failures.txt` with that reason.
- **Not done.** XTTE0505 for an element validated by a simple `type` that does not match the declared type of a `schema-element()` result (import-schema-138), `xs:untypedAtomic` as the `type` of an attribute or element (validation-0108), `xsl:validate`.

Results: XSLT 2.0 passes 6,011 of 6,298 (+8: nine tests fixed, and import-schema-137 now fails for the reason above); XSLT 1.0, QT3, XSD and XInclude are unchanged, and no other test that passed before fails. `tests/expected-failures.txt` lost nine entries and gained one.

## Phase 7, slice 94: whitespace in validated trees, derived complex types and list-typed values

- **Whitespace in element-only content.** The whitespace-only text between the children of an element whose type has element-only content is not in the tree a validation returns (match-148 to 150, 156, strip-space-007, validation-0202). `AnnotatedTree` leaves it out. This applies to every validated tree, including XQuery `validate`. Inferred from the suite, not read from the specification.
- **A complex type with simple content has its simple type as base.** `SchemaTypeCodes` gave every such type `xs:anyType` as its base, so `element(*, xs:decimal)` did not match an element of a complex type that extends `xs:decimal` (match-144 to 147, 151).
- **List-typed values reach function parameters.** Converting an argument to an atomic type or a sequence of one went item by item, so a node with a typed value of several atoms (an attribute of type `xs:NMTOKENS`) was XPTY0004; it now gives all its atoms, and none for an empty one (import-schema-020, 029, 030, validation-0301).
- **A copied attribute keeps its typed value.** Copying an attribute node into an element kept its type code and dropped its typed value, so a list-typed attribute of an element atomized to its text. `ConstructionSink.CopyNode` now passes the typed value on.
- **Not done.** import-schema-005, 077 and 079 (they give an empty result; the cause is not found yet), validation-0201, XTTE0505 for a simple `type` on an element whose declaration is complex (import-schema-138), `xs:untypedAtomic` as a `type` (validation-0108).

Results: XSLT 2.0 passes 6,026 of 6,298 (+15), XSLT 1.0 1,899 (+1), QT3 XP20 15,324 (+3) and QT3 XQ10 21,877 (+9); no test that passed before fails. XSD and XInclude are unchanged. `tests/expected-failures.txt` lost 28 entries.

## Phase 7, slice 95: ID properties and derived ID types

The rules below are inferred from the tests, not read from the specification.

- **Types derived from `xs:ID`, `xs:IDREF` and `xs:IDREFS` count.** `fn:id` and `fn:idref` compared the type code with the built-in code only, so an attribute of a user-defined type derived by restriction from `xs:ID` was never found (import-schema-077, 079). `TinyTree.AttributeIdProperties` and `ElementIdProperties` now resolve a user-defined type through the tree's registry.
- **The is-id and is-idref properties outlive the annotation.** A node copied or validated with `strip`, or from a source with `input-type-annotations="strip"`, loses its type but stays an ID or IDREF (import-schema-005, strip-type-annotations-021, copy-5034). `IXdmAnnotationSink` gained `AttributeIdProperties` and `ElementIdProperties`; `TreeAnnotations` stores them, `TreeReplay` and `ConstructionSink.CopyNode` pass them on even when the annotations are stripped, and the ID index of `fn:id` reads them.
- **A copied attribute brings its type registry.** `CopyNode` of an attribute did not tell the new tree which registry its user-defined type code belongs to (import-schema-077).
- **`input-type-annotations="strip"` also applies to DTD types.** A source tree with attribute types from its DTD, not from a schema, was not stripped, because the test looked only for schema annotations (strip-type-annotations-026). `TinyTree.HasTypeInformation` covers both.
- **Not done.** The tests listed in earlier slices as needing schema-typed behaviour, apart from the six above.

Results: XSLT 2.0 passes 6,032 of 6,298 (+6); XSLT 1.0, QT3, XSD and XInclude are unchanged, and no test that passed before fails. `tests/expected-failures.txt` lost 6 entries.

## Phase 7, slice 96: validation by type alone, type availability and the sources of the schema-aware tests

The rules below are inferred from the tests, not read from the specification, unless a comment of the test quotes the rule.

- **`xs:untypedAtomic` as a `type`.** An attribute or element built with `type="xs:untypedAtomic"` (or `xsl:type`) gets that annotation, though no schema defines the type (validation-0108). An element with element children cannot be of it: XTTE1540 (validation-0109).
- **A `type` is assessed without the declaration.** An element built by `xsl:element` with a simple `type` while the schema declares an element of that name with a complex type is validated against the `type` alone, not tested against the declaration, so the failure comes later from the `as` of the result as XTTE0505 (import-schema-138). `ValidatingSink.ByTypeOnly` and `InstanceValidator.Run.ByTypeOnly` do this.
- **Types match by name across compiles.** `element(*, T)` compared schema types by reference, so a source validated by one compile of a schema did not match a type the stylesheet imported by `schema-location`, which compiled the same schema again. A type that has a name also matches a type of the same name in the base chain of the node's type. This is why the harness used to see `validation-0201` fail with XTTE0790.
- **`xsl:strip-space` keeps the annotations.** `WhitespaceRules.Apply` copies the source when it removes whitespace, and the copy lost the type registry and typed values of a validated source. `StrippingSink` now passes the annotation events on.
- **`type-available`** also finds the types of the imported schemas (type-available-0149).
- **XTSE0770 for a function with the name of a type constructor.** A stylesheet function of one parameter whose name is that of an atomic type of an imported schema clashes with the constructor function of that type (type-functions-0503).
- **XTTE0950.** `xsl:copy-of` with `validation="preserve"` of an attribute whose typed value contains a QName or NOTATION, or of an element that has one in its subtree when `copy-namespaces="no"`, is a type error; the rule is quoted in the comment of error-0950a and b. `xsl:copy` is not checked.
- **A pattern that starts at the root does not match a node with no document node.** The XPDY0050 of `//element(n, T)` evaluated for a parentless element is taken as no match (match-178, 183 and 190).
- **A type declaration keeps the prefix of its element.** `XsiTypeSink` declared its own prefix first, so an element in the namespace of its type got that prefix back from the validated tree (match-185). The declaration now comes after those of the element.
- **Harness.** A source whose environment has a schema with `role="source-reference"` is validated with that schema, as a schema-aware processor does with `xsi:schemaLocation` (type-functions-0101, select-6101, sequence-0124, sequence-0125). A result file with an XML declaration is read in the encoding it names, not as UTF-8 (the file of validation-0201 is ISO-8859-1).
- **Known deviation, validation-0201.** The output equals the expected serialization apart from the indentation whitespace of `indent="yes"`, which the reference processor lays out differently (8 spaces inside `head`, none after the XML declaration). It cannot pass without copying that layout.
- **Known deviation, type-functions-0401.** The result has the newlines of the `xsl:text` instructions of the stylesheet, which the expected result does not; the harness drops whitespace-only text next to elements only at the top of the result.
- **Not done.** treat-as-0101 and 0301 (a function with no `as` that returns two text nodes gives `true true` where the test expects `truetrue`; the rule is not found), import-schema-177 (two schemas of one namespace with different import precedence), match-287 (XPath 3.0 syntax), validation-0214 and 0215 (`item-separator` is XSLT 3.0), validation-0701, import-schema-048, 076 and 164, and the rest of the list of earlier slices.

Results: XSLT 2.0 passes 6,046 of 6,298 (+14), XSLT 1.0 1,900 (+1); QT3, XSD and XInclude are unchanged, and no test that passed before fails. `tests/expected-failures.txt` lost 14 entries and two reasons were made specific.

## Phase 7, slice 97: simple content, preserve, default attributes and validated documents

- **Simple content merges text nodes for `select` too.** `xsl:value-of`, `xsl:attribute`, `xsl:comment`, `xsl:processing-instruction` and `xsl:namespace` now discard zero-length text nodes and merge adjacent ones before atomizing, whether the value comes from `select` or from content (XSLT 2.0 §5.7.2; treat-as-0101, 0301 and whitespace-025). Attribute value templates were not changed.
- **`xs:anyType` under `validation="preserve"`.** An element built by `xsl:element`, a literal result element or `xsl:copy` is `xs:anyType` and not `xs:untyped` (XSLT 2.0 §19.2.1.1; import-schema-076).
- **Default and fixed attributes.** Validation adds the absent attributes that have a default or fixed value (XSLT 2.0 §19.2.1.3; import-schema-048, 164, validation-0701). It applies to every validated tree, including XQuery `validate` and the schema API. Default values of empty elements are still not supplied.
- **Harness.** A source with a `uri` and a `validation` is validated and returned by `doc()` for that URI (validation-2001 and 2002), through an internal `XsltTransformer.PreloadedDocuments`.
- **Not done.** import-schema-177 (two schemas of one namespace with different import precedence). The typed value of a defaulted QName or NOTATION attribute is read in the namespaces of the element, not of the schema, so it can be missing or wrong.

Results: XSLT 2.0 passes 6,055 of 6,298 (+9) and QT3 XQ10 21,879 (+2, cbcl-default-attribute-1 and cbcl-fixed-attribute-1); XSLT 1.0, QT3 XP20, XSD and XInclude are unchanged, and no test that passed before fails. `tests/expected-failures.txt` lost 11 entries.

## Phase 7, slice 98: length facets and unknown block names in XSD 1.1, and exact XSD expectations

- **`length` with `minLength` or `maxLength`.** The constraint (Datatypes §4.3.1.4) was checked only under XSD 1.0, because slices 36 and 40 took XSD 1.1 to allow the combination. The XSD 1.1 text is the same as the 1.0 text, so it now applies to both, which fixes the 30 `*_length006` and `*_length007` tests. A schema that compiled before can now be refused, also by `xsl:import-schema` and `import schema`.
- **Unknown block names.** XSD 1.1 accepts `\p{IsSomething}` for a block it does not know, and `\p` and `\P` of it both match any character (Datatypes 1.1 §G.4.2.4; reK88). `\p{Is}` stays an error. XPath regular expressions are unchanged.
- **The pattern cache is keyed by version.** A pattern compiled under one version was reused under the other, although the two translate hyphens differently.
- **Exact expected failures.** The two `xsd/*` wildcards are gone. Every XSD failure is listed by id with its reason (`particlesK006` and `Z033_g` are the particle restrictions recorded as wrong verdicts by earlier slices), and the pass floors are 39,355 and 41,579. Run on net8.0 and net48 with the same entries.
- **Still failing.** XSD 1.0: XML 1.1 documents (Phase 10), eight regular-expression tests with non-Latin digits, the five `notQName`/`notNamespace` schemas whose test groups carry no version, four `anyURI` tests, the structural restriction tests (`groupH021v`, `particlesZ001`, `Z023`, `Z024`, `Z028`), `idB005` and `attP031`. XSD 1.1: XML 1.1 documents, `particlesK006`, `particlesZ033_g` and two tests with no expected outcome.

Results: XSD 1.1 passes 41,579 of 41,614 (+32); XSD 1.0, QT3, XSLT and XInclude are unchanged, and no test that passed before fails.

## Phase 7, slice 99: XSD 1.0 `anyURI` and the Unicode version of the XSD 1.0 run

- **`anyURI` in XSD 1.0** (Datatypes §3.2.17.1; XLink 1.0 §5.4). The lexical space is what is a URI reference (RFC 2396 with RFC 2732) after escaping: `%` needs two hex digits, there is one `#`, and a colon in the first segment ends a scheme, which must be well formed and be followed by something. It is checked for instance values, enumeration and bound values, and the `source` of `appinfo` and `documentation` (`anyURI_a001`, `a003`, `b004`). This corrects the slice note that blamed `a001` on its unreadable references. XSD 1.1, XPath, XQuery and XSLT casting still accept every string. Not checked: square brackets, list items in an enumeration, and the other URI attributes of a schema document.
- **`anyURI_b006` still fails.** Its values hold only `/`, `\`, `.`, `a` and `b`, and `\` is escaped before the check, so they are legal.
- **Unicode version.** The XSD 1.0 run claimed `Unicode_4.0.0`, but both runs use the runtime's tables. It now claims `Unicode_6.0.0`, so the suite's expectations for that version apply (`reS38`, `reS51`, `reT17`, `reT38`, `reT51`, `reU6`, `reZ004v`, and `reS17`, whose `Unicode_4.0.0` instance test no longer applies). No expectation is edited. It is a deviation from XSD 1.0, which cites Unicode 3.1.

Results: XSD 1.0 passes 39,365 of 39,409 (+10, one test no longer applicable); XSD 1.1 is unchanged, and no test that passed before fails.

## Phase 7, slice 100: the XSD 1.0 particle restriction rules

- **Particle Valid (Restriction)** (Structures 1.0 §3.9.6) is now implemented from the text for XSD 1.0: pointless groups, substitution group heads as choices, and NameAndTypeOK, NSCompat, NSSubset, NSRecurseCheckCardinality, RecurseAsIfGroup, Recurse, RecurseLax, RecurseUnordered and MapAndSum. It runs as well as the language comparison, and replaces the two checks inferred from tests (order and occurrence ranges). It fixes `groupH021v` and `particlesZ023`, `Z024` and `Z028`. XSD 1.1 is not affected.
- **Readings chosen.** An `all` with one member is removed only when the `all` occurs exactly once. Pointless groups are removed from the inside out. A choice restricting a head's choice need not keep an order, since the specification gives a substitution group none; where that choice has been merged into a surrounding one, the order of declaration is used.
- **One departure.** In NSRecurseCheckCardinality each member is checked for its names only, and the counts come from the group's total range. Holding each member to the wildcard's occurrence range, as clause 1 reads, rejects `particlesHa070`, `Ha080`, `Ha084`, `Q013` and `R013`, which the suite calls valid.
- **A consequence of the text to know about.** Each declaration in a head's choice occurs exactly once, so in XSD 1.0 an optional member (`minOccurs="0"`) no longer restricts its optional head. No suite test covers it.
- **Left to the language comparison.** An element the checker does not support, or content too large to compare.
- **Looked at, unchanged.** `particlesZ001`: invalid by the text, as `particlesZ001.i` expects. `attP031.i`: a prohibited use corresponds to nothing (§3.2.2), and an undeclared attribute needs a wildcard (§3.4.4). `idB005`: the repeated `id` is in two documents and no rule was found that makes it an error.

Results: XSD 1.0 passes 39,369 of 39,409 (+4); XSD 1.1 is unchanged, and no test that passed before fails.

## Phase 7, slice 101: XQST0036, and fn:idref over lists and unions

- **XQST0036** (XQuery 1.0, second edition, §4.11). A module that refers to an imported variable or function must have, in its in-scope schema definitions, each type its declaration names and the element and attribute declarations of its `schema-element` and `schema-attribute` tests. Only declarations that are referred to are checked, as the second edition reads.
- **is-id and is-idrefs from the typed value** (XDM 1.0 §6.2.4, §6.3.4). A validated node whose typed value holds an `xs:IDREF` is an IDREF, whatever its type annotation, so lists of IDREF and unions with an IDREF member are now found by `fn:idref`. This applies to XSLT and XPath over validated trees too.
- **Tokens.** Once a node is an IDREF, `fn:idref` matches any token of its string value, as F&O 1.0 §15.5.3 defines it.
- **Not fixed.** `fn-idref-32` finds the right nodes but names one `i:Nillable-IDREF`: a validated tree takes prefixes from the source document model, which does not keep the prefix as written.
- **The rest of the group** that shared one reason in `tests/expected-failures.txt` now has a reason each.

Results: QT3 `XQ10` passes 21,904 of 21,994 (+25); XSD, XSLT, QT3 `XP20` and XInclude are unchanged, and no test that passed before fails.

## Phase 7, slice 102: casts among boolean types

- A cast from `xs:boolean` to a type derived from it, or from such a type to `xs:boolean`, crashed with an `InvalidCastException`. A cast between two types of one primitive now keeps the value and only checks the facets and changes the type (F&O 1.0 §17.3, §17.4). `castable as` crashed the same way.

Results: QT3 `XQ10` passes 21,905 of 21,994 (+1, `cbcl-cast-derived-001`); XSD, XSLT, QT3 `XP20` and XInclude are unchanged.

## Phase 7, slice 103: static errors of a prolog about its imports

- **XQST0058 and XQST0047** (XQuery 1.0 §4.10, §4.11). Two imports of one namespace are now found before any import is loaded, so a namespace that no schema or module serves no longer hides them behind XQST0059.
- **XQST0034** (§4.15). A function of one parameter declared with the name of an imported atomic type is now an error, because a constructor function is in effect declared for the type.

Results: QT3 `XQ10` passes 21,908 of 21,994 (+3), with no test that passed before failing. Only the XQuery prolog compiler changed, so the other suites were not rerun.

## Phase 7, slice 104: validate lax with xsi:type

- **`xsi:type` on an element with no declaration** (XQuery 1.0 §3.13). `validate lax` returned an unvalidated copy. It now validates the element by the type `xsi:type` names, raising XQDY0027 if the name does not resolve or the content does not conform. The built-in types are in scope with no `import schema`. With several imported schemas each is tried.
- **Deviation: `cbcl-validateexpr-9`** expects XQDY0027 for an element with no declaration and no `xsi:type` that has a child which does not conform to its declaration. Such an element is not strictly assessed, so its validity is notKnown whatever its children are (XML Schema 1.0 Part 1 §3.3.5; 1.1 Part 1 §3.3.5.1), and under lax validation XQuery 1.0 §3.13 returns a notKnown element. The invalid child still converts to a node, typed xs:anyType (XDM 1.0 §3.3.1.1). XmlZoat raises no error.
- The declared children and attributes of such an element are assessed from slice 105 on.

Results: QT3 `XQ10` passes 21,913 of 21,994 (+5); XSD, XSLT, QT3 `XP20` and XInclude are unchanged, and no test that passed before fails.

## Phase 7, slice 105: validate lax assesses the content of an undeclared element

- **Recursive lax checking** (XQuery 1.0 §3.13). `validate lax` of an element with no declaration and no `xsi:type` returned an untyped copy. Each outermost element below it that a schema declares, or that names a type, is now validated on its own, attributes with a global declaration are typed, and everything else is `xs:anyType` or `xs:untypedAtomic`.
- A part that is not valid raises nothing, because the element above it stays notKnown (slice 104, `cbcl-validateexpr-9`). The validator's lax wildcard is not used for this, as it fails the whole document on an invalid descendant.
- **Limits.** The content of a part that is not valid stays unassessed. With a document operand, ID and IDREF are not checked across the parts. A tree resolves its user types through one schema set, so with several sets only the first that supplies types in a `validate` does; parts that a second set declares are left as `xs:anyType`.
- **Not done.** XSLT's `validation="lax"` has the same gap and is unchanged.

Results: QT3 `XQ10` passes 21,914 of 21,994 (+1, `cbcl-validated-schema-element-3`), with no test that passed before failing. Only the XQuery `validate` expression changed, so the other suites were not rerun.

## Phase 7, slice 106: deep-equal over typed nodes

- **`fn:deep-equal` follows the type annotations** (F&O 1.0 §15.3.1). Elements must both have the same kind of content. Simple content compares by typed value, element-only content by child elements (whitespace and other text ignored), mixed content by child elements and text, and empty content by name and attributes. Attributes compare by typed value, not string value.
- So a typed element is no longer equal to an untyped copy of itself. A complex type with simple content counts as simple content, which is our reading of "annotated as having simple content".
- **Harness.** `assert-xml` in the XPath, XQuery and XSLT adapters removes the type annotations from the result before comparing. `assert-deep-eq` and `assert-permutation` use `fn:deep-equal` as it is.

Results: QT3 `XQ10` passes 21,917 of 21,994 (+3, `K2-SeqDeepEqualFunc-38`, `-39` and `-42`); XSD, XSLT, QT3 `XP20` and XInclude are unchanged, and no test that passed before fails.

## Phase 7, slice 107: validate and extension expressions are not path steps

- **Grammar** (XQuery 1.0 A.1: `ValueExpr ::= ValidateExpr | PathExpr | ExtensionExpr`). `validate` and pragma extension expressions were parsed as path steps, so a `/` or a predicate could follow them, or they could follow a `/`. These are now XPST0003. Parentheses give the old meaning: `(validate { … })/a`.

Results: QT3 `XQ10` passes 21,918 of 21,994 (+1, `qischema90007`), with no test that passed before failing. The new branches of the parser run only for XQuery, and XPath and XSLT go straight to the path parser as before, so the other suites were not rerun.

## Phase 7, slice 108: constructed elements under construction preserve

- **Type annotation** (XQuery 1.0 §4.6, §3.7.1.3, §3.7.3.1). An element that a query constructs is now `xs:anyType` under `declare construction preserve`, and `xs:untyped` under `strip`, the default. It was `xs:untyped` in both. XSLT already did this and is unchanged.

Results: QT3 `XQ10` passes 21,919 of 21,994 (+1, `qischema265`), with no test that passed before failing. Every place XSLT builds these settings either marks them as XSLT's or strips types, so XSLT behaves as before and the other suites were not rerun.

## Phase 7 status (slice 109)

Phase 7 of `docs/design.md` Section 15 is "Schema compiler, streaming validator, PSVI annotations", with the exit "W3C XSD suite for both versions". A test passes or is listed in `tests/expected-failures.txt` with a reviewed reason.

**Exit criterion: met, on `net8.0` and `net48`, with identical results per test.** XSD 1.0 passes 39,369 of 39,409 applicable tests and XSD 1.1 passes 41,579 of 41,614. Every other test is listed by id:

| Reason | 1.0 | 1.1 |
| --- | --- | --- |
| XML 1.1 documents, which are read from Phase 10 | 31 | 31 |
| XSD 1.1 attributes (`notQName`, `notNamespace`) in test groups that have no version token, so the suite expects XSD 1.0 to accept them: `s3_10_6ii01`, `s3_10_6ii02`, `s3_10_6ii04`, `s3_10_1ii08`, `s3_10_1ii09` | 5 | |
| Verdicts that XmlZoat does not share, with the clause in each entry: `attP031.i`, `anyURI_b006_1356`, `idB005`, `particlesZ001` | 4 | |
| An XSD 1.0 verdict the suite gives no version, so it applies to 1.1 too: `particlesK006`, `particlesZ033_g` (below) | | 2 |
| No expected outcome for XSD 1.1: `attP029.v`, `attP031.i` | | 2 |

Tests that are not applicable are excluded by a version or status token in the suite, not by a gap in the harness: by version 2,251 in 1.0 and 51 in 1.1, and by status 75 in 1.0 (57 `queried`, 12 `submitted`, 5 `disputed-spec`, 1 `disputed-test`) and 70 in 1.1 (57, 12 and 1). Excluding by status is a standing decision (see "Decisions to review" in the XSD runs section), and the verdict rests on it.

- **Deviation: `particlesK006`.** The suite expects the schema to be invalid. A sequence of an optional `a1` restricts an optional `all` of `a0?`, `a1`, `a2?` in XSD 1.1, where a restriction is judged by the sequences it accepts (XSD 1.1 Part 1 §3.4.6.4). XSD 1.0 rejects it by its particle rules, and XmlZoat does so in 1.0.
- **Deviation: `particlesZ033_g`.** The suite expects the schema to be invalid. XSD 1.0 rejects it because an element particle and a wildcard compete for `m1`, and XSD 1.1 allows that, the element being chosen (§3.8.6.4). This replaces the earlier description of both as wrong verdicts.

**Phase 7 is closed (decided 2026-12-30), with this scope of the phase deferred.** It is not scheduled into a later phase yet, and the exit criterion does not test any of it:

- The validator is not streaming: it works on a whole document in memory, while design.md Section 7 describes a streaming `IXdmEventSink`.
- The public API validates a string or an `XDocument`, not an `XdmNode` or an `XmlReader`, and has no `ValidationMode`.
- A validation result carries no line or column.

## Phase 8, slice 110: the base URI of a validated node

The `app-CatalogCheck` tests of QT3 had been listed since the Phase 4 close-out without a cause. There were two.

- **A validated node had no base URI.** `validate`, a source loaded with validation and a validation behind an XSLT result all dropped it, so `resolve-uri($x, base-uri(..))` raised XPTY0004. A validated node now keeps the base URI of its operand, which the Infoset it is validated from carries and construction from the PSVI gives back (XQuery 1.0 §3.13; XDM 1.0 §6.1.5 and §6.2.5, then §6.1.4 and §6.2.4). A validated element takes the base URI of its parent, so its own `xml:base` is resolved once.
- **The harness served only the documents an environment declares.** These tests read the suite's own files. The QT3 engine now also serves files inside the fetched suite directory, and nothing outside it. The library still opens no file unless a resolver does.

A validated node has no document URI: `fn:doc` returns the operand's document for that URI, not the new one.

QT3 `XQ10` goes from 21,919 to 21,930 of 21,994. No other suite changes.

## Phase 8, slice 111: copying namespace-sensitive nodes (XQTY0086)

A value of type `xs:QName` or `xs:NOTATION` means nothing without the namespace bindings its prefix refers to. Under `declare construction preserve` a copy keeps that type, and XQuery 1.0 §3.7.1.3 (step 1e, which §3.7.3.3 applies to computed document constructors too) makes it a type error to copy one without the bindings:

- an element whose typed value, or an attribute's, holds such a value, under `copy-namespaces no-preserve`;
- such an attribute copied without its element, whatever the copy-namespaces mode.

XmlZoat raised neither and built the element. A descendant of the copied element counts too. XSLT already had the matching error (XTTE0950), and both now share one check, which no longer recurses over the depth of the data.

QT3 `XQ10` goes from 21,930 to 21,936 of 21,994 (`XQTY0086_1` to `_3` and `Constr-cont-nsmode-7`, `-8` and `-10`). No other result changes.

## Phase 8, slice 112: schema tests in coercion, and the types of union items

Two bugs behind XQuery failures that had no examined cause.

- **A `schema-element()` or `schema-attribute()` type was not checked at run time** for a value already known to be an element or attribute. A function argument or result, a variable and `treat as` took any node of the kind, validated or not, under any name. `instance of` was right. The static subtype rule ignored the schema test, so the compiler left the check out (XQuery 1.0 §2.5.4.4, §2.5.4.6).
- **The items of a list of a union had their primitive types.** Each item now has the member type that validates it (XDM 1.0 §3.3.1.2), and so do the items when a union's member is a list.

QT3 `XQ10` goes from 21,936 to 21,938 of 21,994 (`qischema90611-err`, `cbcl-module-001`). No other result changes.

**Left open.** `qischema041` and `qischema083` import a schema by location hint. XmlZoat reads no hint, while the run profile claims the `schema-location-hint` feature.

## Phase 8, slice 113: `validate` uses supplied schemas without an import

A schema given to a query (`XQueryOptions.Schemas`) was used by `validate` only if the query imported its namespace. `validate` now uses the imported schemas, in the order of the imports, and then the others that were supplied, for strict and lax validation and `xsi:type`. The in-scope element declarations may be augmented by the implementation (XQuery 1.0 Appendix C.1). Library modules see the supplied schemas too.

**Limits.** A type name of a schema, `schema-element()` and `element(*, T)` still need an `import schema`. XSLT is unchanged.

**Behaviour change.** With schemas supplied and no import, `validate` of an element they declare raised XQDY0084 and now validates; `validate lax` left such an element unassessed and now assesses it, so an invalid one raises XQDY0027.

QT3 `XQ10` goes from 21,938 to 21,939 of 21,994 (`validate-as-107`). No other result changes.

## Phase 8, slice 114: schema location hints in XQuery

`import schema ... at` named documents that were never read, although the XQuery 1.0 run claims the `schema-location-hint` feature.

- **Off by default.** With `XQueryOptions.ReadSchemaLocationHints` set, a namespace that no supplied set serves is compiled from the documents the hints name, with what they include and import. A supplied set is preferred, and then nothing is read.
- **Only through the resolver.** Every document is read through `XQueryOptions.Resolver`, so nothing is fetched without one. A query then chooses what the resolver is asked for, which is why the host has to ask.
- **Several hints** of one import are compiled together as one schema (XQuery 1.0 §4.10). The specification leaves the use of hints to the implementation; a relative one is resolved here against the static base URI, as a module hint is.
- **Errors.** A hint that cannot be read, is not a valid schema or has another target namespace is XQST0059.
- **Not included.** `xsi:schemaLocation` in a document being validated is not affected, and XSLT already read `schema-location`.

QT3 `XQ10` goes from 21,939 to 21,940 of 21,994 (`qischema041`). `qischema083` now imports and validates, and fails on which prefixes a nested constructed element has in scope, which it does without `validate` too.

## Phase 8, slice 115: supplied schemas are in scope for type names

Slice 113 let `validate` use a supplied schema without an import, while `schema-element()` on the same declaration raised XPST0008. XQuery has one set of in-scope schema definitions, so the schemas in `XQueryOptions.Schemas` are now in scope as a whole: type names, `element(*, T)`, `schema-element()`, `schema-attribute()`, casts, constructor functions and `validate`. Imported schemas are searched first. The implementation may augment the in-scope schema definitions (XQuery 1.0 Appendix C.1). A namespace prefix still has to be declared, and `import schema` still selects and reads schemas as before.

**One exception, narrower than the specification.** XQuery 1.0 §4.11 makes XQST0036 depend on the *in-scope schema definitions of the importing module*, which now include the supplied schemas. The check still counts imports only, so a query can use a supplied type itself and yet must import its schema to import a module whose signatures name it. Applying §4.11 to the augmented definitions would fail 22 tests that expect the error with the schema supplied: `XQST0036_1`, `_2`, `_3`, `_4`, `_5`, `_6`, `_7`; `errata6-001`, `-002`, `-004`, `-005`, `-006`, `-007`; `modules-19`, `-20`, `-22`, `-23`, `-25`, `-26`, `-27`; `qischema90401-err`, `qischema90431-err`.

**Behaviour change.** With schemas supplied and no import, a query that named their types or declarations raised XPST0008 and now runs. A query that declares a function with the name of a supplied atomic type's constructor now raises XQST0034.

No conformance result changes.

## Phase 8, slice 116: in-scope namespaces of nested direct constructors

A direct constructor written in the content of another inherited every binding of its parent, including bindings the parent has only for its own names. Such an element is a child, not a copy (XQuery 1.0 §3.7.1.3), so `inherit` does not apply to it: it has the bindings that `xmlns` attributes of the enclosing direct constructors make and those its own names need (§3.7.4). The other bindings are now undeclared on it. An element in an enclosed expression (`<a>{ <b/> }</a>`) is a copy and inherits as before.

**Behaviour change.** `in-scope-prefixes`, the namespace axis and QName resolution on such a child no longer see the parent's prefixes. A prefixed child of an unprefixed element whose namespace comes from the default element namespace declaration, not from `xmlns`, is serialized with `xmlns=""`. To keep a prefix in scope on a child, for a QName in its content or `xsi:type`, declare it with an `xmlns` attribute on an enclosing constructor.

Validation failed on an undeclared prefix, which `copy-namespaces no-inherit` could already produce. The validated tree now keeps the undeclaration, but the validator works on an `XDocument`, which cannot undeclare a prefix below the validated element: QName values and `xsi:type` on a descendant still resolve against the ancestor's prefix, and a defaulted attribute may be named with it.

**Results.** QT3 `XQ10` goes from 21,940 to 21,946 of 21,994: `qischema083`, `K2-InScopePrefixesFunc-25`, `cbcl-directconelem-001`, `-002`, `K2-NameTest-30`, `-31`. The last five were recorded at Phase 4 as statically known namespaces being put in scope; nested inheritance was the cause. `K2-InScopePrefixesFunc-18`, `K2-DirectConOther-66`, `K2-NameTest-21` and `-23` still fail under that entry and were not examined.

**Not fixed.** A constructor in an enclosed expression is built straight into its parent, so under `copy-namespaces no-inherit` it still inherits the parent's bindings.

## Phase 8, slice 117: import precedence of `xsl:import-schema`

Every `xsl:import-schema` declaration was imported, so two modules naming one namespace put both schemas in scope. "If two xsl:import-schema declarations specify the same namespace, or if both specify no namespace, then only the one with highest import precedence is used" (XSLT 2.0 §3.14), and all of those at that precedence. The namespace a declaration specifies is its `namespace` attribute, or else the target namespace of its `xs:schema` child.

**Behaviour change.** A component that only a declaration of lower precedence supplies is no longer in scope.

**Narrower than the rule.** A declaration with only `schema-location` is used whatever its precedence. By the rule it specifies no namespace, but a document with a target namespace is accepted from it, so grouping such declarations would discard schemas of different namespaces.

**Results.** XSLT 2.0 goes from 6,055 to 6,056 of 6,298 (`import-schema-177`).

**Fixed in slice 119.** `xsl:import-schema` took its `schema-location` as a file path, so an `http:` location reached the resolver as a wrong `file:` URI. A location that is not a `file:` URI is now given to the resolver as it is, and its relative `xs:include` and `xs:import` locations resolve against it. No conformance result changes.

**Schema-aware tests still failing** (those that depend on a schema feature): XSLT `import-schema-137` and `validation-0201` (deviations recorded above), `validation-0214`, `-0215` (XSLT 3.0 `item-separator`), `match-287` (XPath 3.0 syntax), `type-functions-0401` (whitespace, recorded above), `strip-space-008`, `-009` (cause not examined); QT3 `XQ10` `cbcl-validateexpr-9` (recorded deviation), `fn-idref-32`, `app-Demos/itunes`. The table under "Phase 8 status" replaces this list.

## Phase 8, slice 118: strip-space on typed sources, and two schema-aware tests

- **Simple content keeps its whitespace.** `xsl:strip-space` ignored type annotations. It now preserves the whitespace text of an element whose type is simple or a complex type with simple content (XSLT 2.0 §4.4). `strip-space-008` passes in both XSLT modes.
- **Harness.** The newline that ends an expected-result file counted as a text node of the expected result. `app-Demos/itunes` passes; the library was not at fault. The query takes about 35 seconds in a Release build, which is left to Phase 9.
- **Deviation, `strip-space-009`.** It expects whitespace in a mixed-content element to be kept because an ancestor's type has an XSD 1.1 assertion that the stripping would break. Neither XSLT 2.0 §4.4 nor XSLT 3.0 states such a rule, so `xsl:strip-space` strips it.

**Results.** XSLT 2.0 6,056 to 6,057 of 6,298; XSLT 1.0 1,900 to 1,901 of 1,928; QT3 `XQ10` 21,946 to 21,947 of 21,994.

## Phase 8, slice 120: the public XPath 2.0 API

The library ran XPath 2.0 inside XQuery and XSLT, but had no public API for it: `XPathExpression` and `XPathNavigator` are XPath 1.0 only. `XmlZoat.XPath` now also has `XPathExecutable.Compile(xpath, XPathOptions?)`, which returns an immutable executable, and `CreateEvaluator()`, which returns a single-threaded `XPathEvaluator` with `WithContextItem`, `WithVariable` and `Evaluate` (an `XdmValue`).

`XPathOptions` holds the base URI, namespaces, the default element namespace, the variables the host will supply, the schemas, the resource and collection resolvers, and XInclude options.

| Where | Behaviour |
| --- | --- |
| Schemas | All components of every `SchemaSet` in `XPathOptions.Schemas` are in scope (XPath 2.0 §2.1.1); XPath has no import. |
| Typed input | The expression does not validate anything. `SchemaSet.Validate` gives a typed document that can be the context item. |
| Identity of types | The document may be validated with another `SchemaSet` instance than the one in the options, if its definitions are equivalent (slice 121). |
| Predeclared prefixes | `xml`, `xs`, `xsi`, `fn`, `local` and `err` (implementation-defined, XPath 2.0 Appendix C). |
| Variables | Every declared variable needs a value before `Evaluate`, whether or not the run would read it; a missing one is XPDY0002. |

**Fixed in slice 121.** A document validated with one `SchemaSet` and queried with another compiled from the same documents failed some type tests.

**Deviations from design.md Section 12.** As for XQuery, there is no `XmlProcessor` facade, so `XPathExecutable.Compile` stands alone, without the `XPathLevel` argument: XPath 1.0 stays on `XPathExpression`. There is no default function namespace, default collation or typed variable declaration in the options yet.

**Results.** No conformance result changes; the suite drivers do not use the public API. The tests are in `XPathApiTests`.

## Phase 8, slice 121: types of a separately compiled schema

Each compilation of a schema has its own type objects, and several type tests compared objects. Where the document was validated by one compilation and the expression compiled against another, these answered false or raised XPTY0004: `instance of` a user-defined atomic type, a function argument or variable declared with one, `schema-element()`, and `schema-attribute()` with a user-defined type. XPath 2.0 §2.2.5 asks only that the two definitions be equivalent. XPath, XQuery and XSLT share the code.

A user-defined type is now matched by its name, as `element(*, T)` already was. An anonymous type is matched by the global element or attribute declaration that has it.

Definitions that share a name and are not equivalent break the constraint of §2.2.5, whose result the specification leaves undefined; XmlZoat matches them.

**Results.** No conformance result changes. The tests are in `SeparatelyCompiledSchemaTests`.

## Phase 8 status (slice 122)

Phase 8 of `docs/design.md` Section 15 is "Schema-aware integration across XSLT, XQuery and XPath", with the exit "schema-aware tests in QT3 and the XSLT suite". A test passes or is listed in `tests/expected-failures.txt` with a reviewed reason.

A test counts as schema-aware here if its catalog entry or its test set requires the feature `schemaImport`, `schemaValidation`, `schema-location-hint`, `typedData` or `schema_aware`.

**Exit criterion: met, on `net8.0` and `net48`, with identical results per test in the QT3, XSLT and XSD runs.** The table counts the schema-aware tests.

| Run | Schema-aware and applicable | Passed | Listed as expected failures | Not applicable |
| --- | --- | --- | --- | --- |
| QT3 `XP20` | 24 | 24 | 0 | 819 |
| QT3 `XQ10` | 447 | 445 | 2 | 396 |
| XSLT 2.0 | 583 | 576 | 7 | 350 |
| XSLT 1.0 | 4 | 3 | 1 | 929 |

| Test | Kind | Reason |
| --- | --- | --- |
| `import-schema-137` | Deviation | An element is validated when it is complete, so the inner element's error is raised first (slice 93). |
| `validation-0201` | Deviation | Indentation whitespace differs (slice 96). |
| `type-functions-0401` | Deviation | Newlines from `xsl:text` that the expected result does not have (slice 96). |
| `strip-space-009` (XSLT 2.0 and 1.0 runs) | Deviation | Expects an assertion on an ancestor's type to stop whitespace stripping (slice 118). |
| `cbcl-validateexpr-9` | Deviation | An element with no declaration and no `xsi:type` is not strictly assessed (slice 104). |
| `fn-idref-32` | Limitation | A validated tree does not keep the prefix as written (slice 101). |
| `validation-0214`, `-0215` | After v1 | The stylesheets use the XSLT 3.0 `item-separator` output parameter, though the catalog marks the tests XSLT20+. |
| `match-287` | After v1 | The stylesheet uses the XPath 3.0 operators `||` and `=>`, though the catalog marks the test XSLT20+. |

Each test that is not applicable needs a 3.x specification or feature, or belongs to the other language or version in that run, except `ST-Data001` (Static Typing) and `type-0114` (30 decimal digits).

**Phase 8 is closed (decided 2026-12-31), with these items deferred.** The exit criterion tests none of them. Apart from the `itunes` timing, they are not scheduled into a later phase yet. Each is described in the slice named.

- XQST0036 counts imports only, which is narrower than XQuery 1.0 §4.11 (slice 115).
- Under `copy-namespaces no-inherit`, a constructor in an enclosed expression still inherits its parent's bindings, and the validator cannot undeclare a prefix below the validated element (slice 116).
- An `xsl:import-schema` with only `schema-location` is used whatever its import precedence (slice 117).
- The XPath 2.0 API has no `XmlProcessor` facade, `XPathLevel`, default function namespace, default collation or typed variable declarations (slice 120).
- A validated node has no document URI (slice 110).
- `app-Demos/itunes` takes about 35 seconds in a Release build; left to Phase 9 (slice 118).
- The scope deferred when Phase 7 closed is still deferred.

## Phase 9, slice 123: benchmarks and the starting baseline

- Benchmarks added for XSLT 1.0 against `System.Xml.Xsl`, XSLT 2.0, XMark-style XQuery and strict validation. The results and the status of each Phase 9 target are in [benchmarks.md](benchmarks.md). The library is unchanged.
- **No-regression reference for Phase 9.** All conformance runs pass at 764ab5d on `net8.0` and `net48`. The per-test results agree between the two except XInclude `harold-79`, which passes on `net48` and fails on `net8.0` because the encoding is not supported there.

## Phase 9, slice 124: parent lookup and pattern matching

- **Parent of a node.** `TinyTree.Parent` walked the following siblings on every call, which made `ancestor::`, `xsl:number` and pattern matching quadratic on wide trees. A tree now builds a parent array after the first long walk.
- **Patterns** are matched from the node upwards (XSLT 2.0 §5.5.3). A pattern with `id()`, `key()` or another form the matcher does not take apart is evaluated forwards, as before. A predicate that cannot see positions is tested on the node alone, so it is no longer evaluated for siblings, and an error it would have raised for one of them is no longer raised (§5.5.4 leaves which predicates are evaluated to the processor).
- **Parentless nodes.** The first step of a pattern now matches a node with no parent when it has a predicate, or when more steps follow it (the `child-or-top` and `attribute-or-top` axes of §5.5.3). Only a bare step did before. `xsl:number` with a `count` or `from` pattern that is evaluated in the frame of the instruction still uses the forward evaluation.
- **Tests that now pass:** `match-106`, `match-250` and `match-252`. No test changed from passed to failed on `net8.0` or `net48`.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).

## Phase 9, slice 125: element construction

- **Fragment builders.** A constructor's tree builder started with arrays sized for a document, about 5 KB for a single text node. A fragment now starts small, and attributes, namespaces, prefixes and the stack of open nodes are allocated when first used.
- **Content is written straight into the node being built.** `xsl:apply-templates`, `xsl:call-template`, `xsl:next-match`, `xsl:apply-imports`, `xsl:for-each`, `xsl:value-of`, sequences, conditionals and local variables returned finished nodes, which each enclosing constructor copied again, so the cost of a node grew with its depth. Where the instructions are the content of a node they now write into it. Where a value is needed, as in a variable or function with `as`, they return items as before. XQuery is unchanged.
- **Stack depth.** A template that recursed through `xsl:apply-templates` inside `xsl:if` and `xsl:for-each` overflowed the stack on `net8.0` before reaching 1,000 levels, which ends the process (a defect from before this slice). Entering a level now also checks that stack is left and raises FOER0000 if not. On a 1 MB thread (measured on Arm64 `net8.0`) that happens after roughly 500 to 950 levels, depending on the shape of the template. Writing into the open node also uses the stack differently: compared with the code before this slice with the same check, a template recursing through `xsl:element`, `xsl:if` and `xsl:for-each` gets to 522 levels instead of 576, one with no element to 950 instead of at least 998, and one recursing through an element alone to 740 instead of 704.
- **Zero-length text nodes.** Applying the built-in rule to an empty attribute as the content of an element threw `IndexOutOfRangeException`. The text node it makes, and the one `node-set('')` makes, are now real nodes with no parent.
- **Tests that now pass:** `error-0440a`, because `xsl:namespace` with no prefix is now added to the element directly, which raises XTDE0440. No test changed from passed to failed on `net8.0` or `net48`.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).

## Phase 9, slice 126: `xsl:number`

- **Counts are kept.** Every call counted again from the start: `level="any"` walked over the document, and `single` and `multiple` over the preceding siblings, so numbering all the items of a document was quadratic. A run of a transformation now keeps what each instruction has counted in each tree, and a call carries on from it. The patterns are tried on no node they were not tried on before.
- **Not kept** where a node could match at one call and not at the next: a `count` or `from` pattern that refers to a variable, or that calls a function outside a fixed list of built-in ones, such as a stylesheet or extension function. `level="any"` needs both patterns to qualify; `single` and `multiple` need `count`. These count as before, as does any tree of fewer than 32 nodes, where keeping counts costs more than it saves.
- **Still quadratic:** a `count` or `from` pattern with a positional predicate, such as `item[1]`, because the pattern itself looks at the siblings each time. With no `count` attribute, `level="any"` also walks back to the previous node of the same kind and name, so one instruction that numbers elements of many different names still does work in proportion to names times nodes.
- No conformance test changed on `net8.0` or `net48`.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).

## Phase 9, slice 127: joins in FLWOR expressions

- **Equality joins.** A `for` clause followed by `where A = B`, where one side is read from the clause's variable and the other is not, evaluated the condition for every item each time the clause ran. The items are now indexed by that side, and each run of the clause binds only the items that can match. The `where` clause still runs on them.
- **When an index is used.** The `=` is the condition or the first operand of an `and`, under the code point collation, and the clause has no declared type. The source and both sides are made only of paths without predicates, variables, literals and the context item. The source has at least 8 items and is met a second time with the same context item and variables. Every key and value is a string, `xs:untypedAtomic` or `xs:anyURI`. Anything else is evaluated by the loop as before, and so is a source or side that raises an error while being indexed.
- **Still nested loops:** comparisons other than `=` (XMark Q11), `eq`, numeric and other typed keys, a predicate such as `$items[key(.) = $value]`, a `let` between the `for` and the `where`, an equality that reads the variable of an earlier `for` clause, an equality that is not the first operand of an `and`, and a key made by a function call, such as `string($t/@who)`.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).

## Phase 9, slice 128: sequences passed to functions

A function that calls itself with a sequence and an index did work on the whole sequence at every call, so it was quadratic.

- **Arguments and parameters** that are a sequence already in memory are shared with it rather than copied.
- **Type checks.** A node test with a name, such as `element(item)*`, was not counted as a subtype of itself, so a sequence of it was converted again at every call. A value that needs no conversion is also no longer copied.
- **`$items[$at]`**, where the predicate is a variable or literal holding one number, picks the item without trying the others.
- **Still quadratic:** recursion that builds a new sequence at each call, such as `f:g(subsequence($s, 2))`, `remove($s, 1)` or `$s[position() gt 1]`. A declared type is still checked against every item at each call, which costs time but no copy, where the value is not the function's own parameter passed on: two functions that call each other with `as="element(item)*"`, or a template parameter with such a type.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).

## Phase 9, slice 129: keys

Muenchian grouping calls `key()` once for every node, and each call copied the whole group, so it was quadratic.

- **A lookup of one value** returns the nodes of the index as they stand. They were indexed in document order, each once, so there is
  nothing to copy or sort. An XSLT 1.0 stylesheet no longer copies them again to check that they are a node-set.
- **Building an index** makes a node only for a position that the `match` pattern of the key could match.
- **Fixed:** a key value of negative zero was not found by `0`, although the two are equal.
- **Still linear in the size of the index:** each lookup of a key with a collation, or of a date, time or other value that is not a
  string, number or boolean. Each distinct third argument of `key()` builds its own index.
- The effect on the Phase 9 targets is in [benchmarks.md](benchmarks.md).
