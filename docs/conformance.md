# Conformance

Pass rates per W3C suite and per feature, and every intentional deviation from a specification. CI updates the results table on every merge; deviations are added by hand with the change that introduces them (see `docs/design.md` Section 14).

## Results

| Suite | Filter | Passed | Failed | Expected failures | Last run |
| --- | --- | --- | --- | --- | --- |
| QT3 | `XP20`, `XQ10` | – | – | – | Not run yet |
| XSLT test suite | XSLT 2.0 | – | – | – | Not run yet |
| XSLT test suite | XSLT 1.0 | – | – | – | Not run yet |
| W3C XML Schema | 1.0 and 1.1 | – | – | – | Not run yet |
| W3C XInclude | All | – | – | – | Not run yet |
| W3C XML Conformance | 1.0, 1.1 | – | – | – | Not run yet |

## Implementation-defined choices

| Area | Spec and section | XmlZoat's choice |
| --- | --- | --- |
| XSD version for lexical rules | XSD 1.1 Part 2 §3.3.7, §3.3.5; F&O 1.0 §10.1 | XSD 1.1 by default (year 0000 exists and is 1 BCE; `+INF` is valid). XSD 1.0 rules (no year 0000, -0001 is 1 BCE, no `+INF`) are selectable. |
| `xs:decimal` precision | F&O 1.0 §17.1.1 (FOCA0006) | `System.Decimal`: 28–29 significant digits. Longer lexical values are rounded to nearest; FOCA0006 is never raised. Values beyond ±79228162514264337593543950335 raise FOAR0002 (from a string) or FOCA0001 (from a number). |
| `xs:integer` range | XSD 1.1 Part 2 §3.4.13 | Unbounded: `long` fast path, `BigInteger` beyond it. |
| Float/double to `xs:decimal` | F&O 1.0 §17.1.3.3 | The decimal written by the shortest digit string that round-trips the float or double (so `xs:decimal(0.1e0)` is `0.1`), rather than the exact binary value. |
| `xs:double` to `xs:float` | F&O 1.0 §17.1.3.1 | Mantissa truncated toward zero, as F&O 1.0 specifies (not IEEE round-to-nearest, which F&O 3.x uses). |
| Year range of date/time values | F&O 1.0 §17.1.1 (FODT0001) | Years within ±2,147,483,646; outside that, FODT0001. |
| `xs:anyURI` validation | F&O 1.0 §17.1.1 | No lexical check: every string is accepted, as in XSD 1.1. |
| Name characters | XSD 1.1 Part 2 §3.4.4–3.4.6 | XML 1.0 Fifth Edition `NameStartChar`/`NameChar` for `xs:Name`, `xs:NCName`, `xs:NMTOKEN` and derived types, under both XSD versions. |
| Floating-point parsing on .NET Framework | — | `net462` uses the Framework parser, which may differ from correct rounding in the last bit for inputs with more than 17 significant digits. `net8.0` is correctly rounded. |

## Deviations

None recorded yet. Use this format:

| Test | Spec and section | What XmlZoat does | Why |
| --- | --- | --- | --- |
