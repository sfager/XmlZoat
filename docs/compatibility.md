# XslCompiledTransform compatibility

Every known difference between `XmlZoat.Compatibility.XslCompiledTransform` and `System.Xml.Xsl.XslCompiledTransform` (see `docs/design.md` Section 10). Differences are found by the differential suite, which runs the same stylesheets through both on `net48` and `net8.0`.

- **`CompatibilityProfile.Spec`** (default) follows the XSLT 1.0 specification.
- **`CompatibilityProfile.MatchBcl`** reproduces the BCL behaviour for every quirk marked "Reproduced" below.

## Known differences

None recorded yet. Use this format:

| Area | BCL behaviour | XmlZoat `Spec` behaviour | `MatchBcl` | Test |
| --- | --- | --- | --- | --- |

## Not supported

| Feature | Reason |
| --- | --- |
| `msxsl:script` | Runs arbitrary code; `EnableScript = true` throws `NotSupportedException` |
