using System.Threading;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Adapter for the W3C XInclude suite. The processor is delivered in Phase 6, slice 2; until then every test reports
/// "not implemented", which tests/expected-failures.txt lists as one wildcard.
/// </summary>
public sealed class XIncludeEngine : ITestEngine
{
    private const string NotBuilt = "The XInclude processor is not built yet (docs/design.md Section 15, Phase 6).";

    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken) =>
        EngineResult.NotImplemented(NotBuilt);

    public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase) => NotBuilt;
}
