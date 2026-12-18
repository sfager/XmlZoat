using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Locates suites and settings, runs one suite/run pair and writes its reports. Environment variables:
/// <list type="bullet">
/// <item><c>XMLZOAT_SUITES_DIR</c>: where suites were fetched (default <c>tests/suites</c>).</item>
/// <item><c>XMLZOAT_CONFORMANCE_FILTER</c>: a regular expression on test ids, for running a subset.</item>
/// <item><c>XMLZOAT_CONFORMANCE_PARALLELISM</c>: maximum parallel tests (default: processor count).</item>
/// <item><c>XMLZOAT_CONFORMANCE_TIMEOUT</c>: seconds per test (default 60).</item>
/// <item><c>XMLZOAT_UPDATE_CONFORMANCE_DOC</c>: <c>true</c> to rewrite the Results table row in docs/conformance.md.</item>
/// </list>
/// </summary>
public static class ConformanceRun
{
    private static readonly ConcurrentDictionary<string, Lazy<LoadedCatalog>> Catalogs = new(StringComparer.Ordinal);

    /// <summary>The repository root: the nearest ancestor of the test assembly that contains XmlZoat.sln.</summary>
    public static string RepositoryRoot
    {
        get
        {
            for (DirectoryInfo? dir = new(AppDomain.CurrentDomain.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "XmlZoat.sln")))
                {
                    return dir.FullName;
                }
            }

            throw new InvalidOperationException("Cannot find the repository root (XmlZoat.sln) above " + AppDomain.CurrentDomain.BaseDirectory);
        }
    }

    /// <summary>The directory a suite was fetched into, or <see langword="null"/> if it has not been fetched.</summary>
    public static string? SuiteDirectory(string suite)
    {
        string root = Environment.GetEnvironmentVariable("XMLZOAT_SUITES_DIR") ?? Path.Combine(RepositoryRoot, "tests", "suites");
        string dir = Path.Combine(root, suite);
        return File.Exists(Path.Combine(dir, CatalogFile(suite))) ? dir : null;
    }

    /// <summary>The catalog file of a suite, relative to its directory; the same as <c>catalog</c> in tests/suites.json.</summary>
    public static string CatalogFile(string suite) => suite switch
    {
        "xinclude" => Path.Combine("XIncl20060927", "testdescr.xml"),
        "xsd" => "suite.xml",
        _ => "catalog.xml",
    };

    /// <summary>Runs one suite/run pair and writes its reports.</summary>
    public static RunReport Execute(RunProfile profile, ITestEngine engine, string docSuiteCell, string docFilterCell)
    {
        string suiteDir = SuiteDirectory(profile.Suite)
            ?? throw new DirectoryNotFoundException("Suite '" + profile.Suite + "' has not been fetched. Run: pwsh eng/fetch-suites.ps1");

        LoadedCatalog catalog = Catalogs.GetOrAdd(profile.Suite, suite => new Lazy<LoadedCatalog>(() =>
        {
            string catalogPath = Path.Combine(suiteDir, CatalogFile(suite));
            return suite switch
            {
                "qt3" => CatalogReader.LoadQt3(catalogPath),
                "xinclude" => CatalogReader.LoadXInclude(catalogPath),
                "xsd" => XsdCatalogReader.Load(catalogPath),
                _ => CatalogReader.LoadXslt(catalogPath),
            };
        })).Value;

        string root = RepositoryRoot;
        ExpectedFailures expected = ExpectedFailures.Load(Path.Combine(root, "tests", "expected-failures.txt"));
        string? filter = Environment.GetEnvironmentVariable("XMLZOAT_CONFORMANCE_FILTER");
        int parallelism = IntSetting("XMLZOAT_CONFORMANCE_PARALLELISM", Environment.ProcessorCount);
        int timeout = IntSetting("XMLZOAT_CONFORMANCE_TIMEOUT", 60);

        RunReport report = SuiteRunner.Run(catalog, profile, engine, expected, string.IsNullOrEmpty(filter) ? null : filter, parallelism, TimeSpan.FromSeconds(timeout));
        Reporting.Write(report, Path.Combine(root, "artifacts", "conformance"));

        if (report.Filter is null && string.Equals(Environment.GetEnvironmentVariable("XMLZOAT_UPDATE_CONFORMANCE_DOC"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Reporting.UpdateConformanceDoc(Path.Combine(root, "docs", "conformance.md"), docSuiteCell, docFilterCell, report);
        }

        return report;
    }

    private static int IntSetting(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : fallback;
}
