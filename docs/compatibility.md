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

## Not supported

| Feature | Reason |
| --- | --- |
| `msxsl:script` | Runs arbitrary code; `EnableScript = true` throws `NotSupportedException` |
