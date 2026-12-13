# XslCompiledTransform compatibility

Every known difference between `XmlZoat.Compatibility.XslCompiledTransform` and `System.Xml.Xsl.XslCompiledTransform` (see `docs/design.md` Section 10). Differences are found by the differential suite, which runs the same stylesheets through both on `net48` and `net8.0`.

- **`CompatibilityProfile.Spec`** (default) follows the XSLT 1.0 specification.
- **`CompatibilityProfile.MatchBcl`** reproduces the BCL behaviour for every quirk marked "Reproduced" below.

## Known differences

None recorded yet. Use this format:

| Area | BCL behaviour | XmlZoat `Spec` behaviour | `MatchBcl` | Test |
| --- | --- | --- | --- | --- |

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
