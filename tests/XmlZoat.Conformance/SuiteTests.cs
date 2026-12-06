using System.IO;
using System.Linq;
using XmlZoat.Conformance.Harness;

namespace XmlZoat.Conformance;

/// <summary>
/// One NUnit test per suite run. Each runs every applicable catalog test case, writes reports to
/// artifacts/conformance, and fails if a test fails without being listed in tests/expected-failures.txt,
/// or passes while listed by exact id (design.md Section 14, "Harness rules").
/// </summary>
[TestFixture]
[Category("Conformance")]
public class SuiteTests
{
    /// <summary>The engine adapter for each run. Each phase swaps its stand-in for a real adapter.</summary>
    private static ITestEngine EngineFor(RunProfile profile) => profile.Run switch
    {
        "xp20" => new UnimplementedEngine("XPath 2.0 is built in Phase 2 (docs/design.md Section 15)."),
        "xq10" => new UnimplementedEngine("XQuery 1.0 is built in Phase 4 (docs/design.md Section 15)."),
        "xslt20" => new UnimplementedEngine("XSLT 2.0 is built in Phase 5 (docs/design.md Section 15)."),
        _ => new UnimplementedEngine("XSLT 1.0 mode is built in Phase 5b (docs/design.md Section 15)."),
    };

    [Test]
    public void Qt3_XPath20() => Run(RunProfile.Qt3("xp20"), "QT3", "`XP20`");

    [Test]
    public void Qt3_XQuery10() => Run(RunProfile.Qt3("xq10"), "QT3", "`XQ10`");

    [Test]
    public void Xslt_Xslt20() => Run(RunProfile.Xslt("xslt20"), "XSLT test suite", "XSLT 2.0");

    [Test]
    public void Xslt_Xslt10() => Run(RunProfile.Xslt("xslt10"), "XSLT test suite", "XSLT 1.0");

    private static void Run(RunProfile profile, string docSuiteCell, string docFilterCell)
    {
        if (ConformanceRun.SuiteDirectory(profile.Suite) is null)
        {
            Assert.Ignore("Suite '" + profile.Suite + "' has not been fetched. Run: pwsh eng/fetch-suites.ps1");
        }

        RunReport report = ConformanceRun.Execute(profile, EngineFor(profile), docSuiteCell, docFilterCell);

        TestContext.Out.WriteLine(Reporting.Summary(report));
        TestContext.Out.WriteLine("Report: " + Path.Combine(ConformanceRun.RepositoryRoot, "artifacts", "conformance", profile.Suite + "-" + profile.Run + ".md"));
        foreach (string stale in report.StaleEntries.Take(20))
        {
            TestContext.Out.WriteLine("Stale expected-failures entry: " + stale);
        }

        Assert.Multiple(() =>
        {
            Assert.That(report.Applicable, Is.GreaterThan(0), "No applicable tests: check the run profile and the filter.");
            Assert.That(report.LoadErrors, Is.Empty, "Catalog entries the harness could not read.");
            Assert.That(report.UnexpectedFailures.Select(o => o.Id + ": " + o.Message).Take(50), Is.Empty, "Failures not listed in tests/expected-failures.txt.");
            Assert.That(report.UnexpectedPasses.Select(o => o.Id), Is.Empty, "Passing tests still listed in tests/expected-failures.txt.");
        });
    }
}
