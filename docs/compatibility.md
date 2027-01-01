# XslCompiledTransform compatibility

Every known difference between `XmlZoat.Compatibility.XslCompiledTransform` and `System.Xml.Xsl.XslCompiledTransform` (see `docs/design.md` Section 10). Differences are found by the differential suite, which runs the same stylesheets through both on `net48` and `net8.0`.

- **`CompatibilityProfile.Spec`** (default) follows the XSLT 1.0 specification.
- **`CompatibilityProfile.MatchBcl`** reproduces the BCL behaviour for every quirk marked "Reproduced" below.

## Known differences

The differential suite (`tests/XmlZoat.UnitTests/Differential/XsltDifferentialTests.cs`) runs 75 stylesheets through both classes on `net8.0` and `net48`. `MatchBcl_ProducesTheSameOutputAsTheBclClass` requires identical output or a failure on both sides, apart from the rows of `KnownDifferences`. `Spec_DiffersFromTheBclClassOnlyWhereListed` requires the same of `Spec` apart from the rows of `SpecDifferences`, and fails if a listed difference disappears.

| Area | BCL behaviour | XmlZoat `Spec` behaviour | `MatchBcl` | Test |
| --- | --- | --- | --- | --- |
| Empty elements to a `TextWriter` or `Stream` | `<e />` | `<e/>` | Reproduced: the result is written through the BCL `XmlWriter` with the `XmlWriterSettings` the BCL class derives from `xsl:output` | `avt`, `copy-identity`, `rtf-copy`, `attribute-sets`, `namespace-literal`, `doctype` and others |
| XML declaration to a `TextWriter` | `encoding="utf-16"` | the encoding of `xsl:output` | Reproduced | `xml-declaration` |
| Indentation | the platform newline | a line feed | Reproduced | `indent`, `html-output` |
| `html` method | a Content-Type `META` element with the writer's encoding | `meta` with the output encoding | Reproduced | `html-method` |
| Attribute added after element content | error | ignored (XSLT 1.0 §7.1.3) | Reproduced (raises `XsltException`) | `copy-of`, `error-attribute-after-child` |
| `xsl:sort case-order="upper-first"` | throws: `IndexOutOfRangeException` on Windows, `PlatformNotSupportedException` on Linux (net8.0) | sorts as specified | Not reproduced: a crash is not behaviour to keep | `sort-case-order` |
| `disable-output-escaping` | writes the text unescaped | `NotSupportedException` at load (not implemented, `docs/conformance.md`) | the same | `text-escaping` |

Outside the differential suite, the Phase 9 benchmarks showed one formatting difference: a `sum()` of 445 prices is written as `19509.100000000017` by XmlZoat and `19509.100000000016` by `XslCompiledTransform`. Both strings parse to the same double.

## System.Xml.XPath differences (XPath 1.0)

The XPath 1.0 dialect (`LanguageLevel.XPath10`) follows XPath 1.0. `System.Xml.XPath` departs from the specification in the places below; the differential suite (`tests/XmlZoat.UnitTests/Differential/XPath10DifferentialTests.cs`, `KnownDifferences`) asserts the specified result for each.

| Expression | `System.Xml.XPath` | XmlZoat | Spec |
| --- | --- | --- | --- |
| `string(100000000000000000000)`, `string(0.000001)` | `1E+20`, `1E-06` (.NET double formatting) | `100000000000000000000`, `0.000001` | §4.2: a number is never written with an exponent |
| `string(-0)`, `string(round(-0.4))`, `string(ceiling(-0.5))` | `-0` | `0` | §4.2: positive and negative zero both convert to `0` |
| `string(1 div 3)` | on .NET Framework 17 digits, `0.33333333333333331`; on .NET 8 `0.3333333333333333` | `0.3333333333333333` on every runtime | §4.2: as many digits as are needed to distinguish the value |
| `string-length('𝄞')` | `2` (UTF-16 units) | `1` (one character) | §4.2: counts characters |
| `substring('a𝄞b', 2, 1)` | half of a surrogate pair | `𝄞` | §4.2: positions count characters |
| `number('Infinity')`, `string(number('Infinity'))` | `Infinity` | `NaN` | §4.4: only digits, a point and a minus sign form a Number |
| `string(-0.0000001)`, `string(0 * -1)` | `-1E-07`, `-0` | `-0.0000001`, `0` | §4.2, as above |
| `lang('')`, `lang(//nothing)` with a context node that has no `xml:lang` | `true` | `false` | §4.3: no language is declared |

## XmlZoat.XPath API compared with System.Xml.XPath

`XmlZoat.XPath` mirrors the names and shapes of `System.Xml.XPath`, so that code can move with a namespace change, but it is a look-alike, not a subclass.

| Area | `System.Xml.XPath` | `XmlZoat.XPath` | Why |
| --- | --- | --- | --- |
| `XPathNavigator` | abstract; can be subclassed over any store | sealed; always over an `XPathDocument` | the navigator is a view of the compact tree (design.md Section 5); a subclass hook would force a virtual call on every move |
| `XPathDocument(string uri)` | loads a file or URL | not provided; use `XPathDocument.Parse(xml)` or a stream, reader or `XmlReader` you opened | no file or network access by default (CLAUDE.md); resolving is the caller's decision |
| DTD and external entities | per the `XmlReader` given; the `TextReader` and `Stream` constructors use the BCL defaults | the `TextReader` and `Stream` constructors never read external entities; an `XmlReader` is used as configured by the caller | the same rule as the rest of the library |
| `XPathExpression.SetContext` | mutable | not provided; pass the `IXmlNamespaceResolver` to `Compile` | compiled expressions are immutable and thread-safe |
| Variables and custom functions (`XsltContext`) | supported | not provided in this slice | arrives with extension functions |
| `OuterXml`, `InnerXml`, `WriteSubtree`, `AppendChild` and the other editing members | present | not provided | serialization is a separate component; the document is read-only |
| Whitespace nodes | `Whitespace` and `SignificantWhitespace` node types | reported as `Text` | XPath 1.0 §5.7 has only text nodes |
| `IsEmptyElement` | true only for `<a/>` | true for any element with no children | the tree does not record the lexical form |
| `XPathNodeType`, `XPathResultType` | `System.Xml.XPath` enums | own enums in `XmlZoat.XPath` | no `System.Xml.XPath` types in the public surface; `XmlNodeOrder` and `IXmlNamespaceResolver` are reused |
| `MoveToFirstNamespace(scope)` | takes an `XPathNamespaceScope` | no argument; always the in-scope set including `xml` | the scope variants are not used by XPath 1.0 |
| `XPathNodeIterator.Current` | one navigator that moves | a new navigator on each access | iterators are not shared between threads |

## Not supported

| Feature | Reason |
| --- | --- |
| `msxsl:script` | Runs arbitrary code; `EnableScript = true` throws `NotSupportedException` |

## XslCompiledTransform facade: API differences (Phase 5b slice 4)

Differences in the facade's API and in what it reads. The differential suite of slice 5 adds the output differences.

| Area | `System.Xml.Xsl.XslCompiledTransform` | `XmlZoat.Compatibility.XslCompiledTransform` | Why |
| --- | --- | --- | --- |
| Types | `XsltArgumentList` and `XsltSettings` are in `System.Xml.Xsl` | They are new types in `XmlZoat.Compatibility`; `XsltException`, `XsltCompileException` and `XsltMessageEncounteredEventArgs` stay the System.Xml ones | the migration is `using System.Xml.Xsl;` to `using XmlZoat.Compatibility;`, and existing `catch` blocks keep working. A file that has both `using` lines gets ambiguous names. |
| `Load(Type)` and `Load(MethodInfo, ...)` | precompiled `xsltc.exe` stylesheets | `Load(Type)` throws `NotSupportedException`; the `MethodInfo` overload is not provided | there is no compiled-to-IL form |
| `msxsl:script` | runs with `EnableScript = true`; `XsltException` without it | the same `XsltException` without it; `NotSupportedException` with it, at `Load` | scripts would need a compiler in the process (design.md Section 10) |
| Extension objects | methods may take and return `XPathNavigator`, `XPathNodeIterator` and `IXPathNavigable` | methods take and return `string`, numbers, `bool`, `XmlZoat.XdmNode`, `XdmValue`, `XdmNode[]` and `object` | the XDM nodes are not `XPathNavigator`s; a `System.Xml.XPath` bridge is not yet written |
| `function-available()` | true for extension functions of an added object | false | the objects are not known when the stylesheet is compiled |
| `document()` | disabled unless `EnableDocumentFunction`; reads through the resolver passed to `Transform` | disabled unless `EnableDocumentFunction`; reads through the resolver passed to `Load` (an `XmlUrlResolver` if none); the resolver argument of `Transform` is ignored | the compiled program has one resolver |
| `XmlWriter` output | the writer receives the serializer's events | the writer receives the result tree: an element's unused namespace declarations are not written, and a `text` output method is written with `WriteRaw` | `XdmNode` has no namespace axis |
| `OutputSettings` | `XmlWriterSettings` with the output method | the same, except `OutputMethod`, which the type does not let a caller set, stays `Xml` | `XmlWriterSettings.OutputMethod` is read-only |
| `XsltException` position | line, position and source URI | the same, from the XmlZoat error's location, where it has one | |
| Recoverable errors | an attribute after content raises an error | `Spec` ignores it (XSLT 1.0 §7.1.3); `MatchBcl` raises it | the first difference the `MatchBcl` profile removes |
| `Load` with a null resolver | `XmlUrlResolver` | `XmlUrlResolver`, which reads files and the network | what the BCL does; use `XmlZoat.Xslt` directly for the default of no access |

## XSLT 1.0 behaviour that follows the specification and agrees with the BCL

The differential suite also covers, with identical output in both profiles: the template rule priorities and modes, named templates and recursion, `xsl:sort` (several keys, `data-type`), `xsl:number` (single, any, formats, grouping), `xsl:key`, `format-number` and `xsl:decimal-format`, `xsl:strip-space` and `xsl:preserve-space`, `xsl:copy`, `xsl:copy-of` and result tree fragments, `msxsl:node-set`, `exsl:node-set` and the `msxsl` string and date functions, forwards-compatible processing with `xsl:fallback`, the XPath 1.0 string, number and boolean conversions (including number output without an exponent), and the errors both classes raise: an undeclared variable, a syntax error, `xsl:message terminate="yes"`, an unknown XSLT instruction and a result tree fragment used as a node-set.
