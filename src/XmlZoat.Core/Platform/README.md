# Platform shims

Every difference between `net8.0`, `netstandard2.0` and `net462` lives in this folder (CLAUDE.md, "Build rules").
Code outside this folder never uses `#if`; it calls the internal shims here instead.

Each shim documents which framework behaviour it papers over, so that platform-specific results
(for example floating-point formatting on .NET Framework) are easy to audit.
