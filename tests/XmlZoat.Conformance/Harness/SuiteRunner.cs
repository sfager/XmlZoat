using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace XmlZoat.Conformance.Harness;

/// <summary>The results of one run, classified against the expected-failures list.</summary>
public sealed class RunReport
{
    public RunReport(RunProfile profile, IReadOnlyList<TestOutcome> outcomes, ExpectedFailures expected, IReadOnlyList<string> loadErrors, string? filter)
    {
        Profile = profile;
        Outcomes = outcomes;
        LoadErrors = loadErrors;
        Filter = filter;

        foreach (TestOutcome o in outcomes)
        {
            if (o.Status == TestStatus.NotApplicable)
            {
                continue;
            }

            Listing listing = expected.Find(o.Id);
            if (o.Status == TestStatus.Passed)
            {
                Passed++;
                if (listing.Kind == ListingKind.Exact)
                {
                    UnexpectedPasses.Add(o);
                }
                else if (listing.Kind == ListingKind.Pattern)
                {
                    PassedUnderWildcard++;
                }
            }
            else if (listing.Kind == ListingKind.None)
            {
                UnexpectedFailures.Add(o);
            }
            else
            {
                ExpectedFailureCount++;
            }
        }

        // Stale entries only make sense for a complete run.
        if (filter is null)
        {
            var ids = new HashSet<string>(outcomes.Where(o => o.Status != TestStatus.NotApplicable).Select(o => o.Id), StringComparer.Ordinal);
            StaleEntries = expected.StaleEntries(profile.Suite + "/" + profile.Run + "/", ids).ToList();
        }
        else
        {
            StaleEntries = new List<string>();
        }
    }

    public RunProfile Profile { get; }

    public IReadOnlyList<TestOutcome> Outcomes { get; }

    public IReadOnlyList<string> LoadErrors { get; }

    /// <summary>The id filter the run used, or <see langword="null"/> for a complete run.</summary>
    public string? Filter { get; }

    public int Applicable => Outcomes.Count(o => o.Status != TestStatus.NotApplicable);

    public int NotApplicable => Outcomes.Count(o => o.Status == TestStatus.NotApplicable);

    public int Passed { get; }

    public int Failed => Applicable - Passed;

    public int ExpectedFailureCount { get; }

    public int PassedUnderWildcard { get; }

    /// <summary>Failures not covered by expected-failures.txt. Each one fails CI.</summary>
    public List<TestOutcome> UnexpectedFailures { get; } = new();

    /// <summary>Passing tests listed by exact id. Each one fails CI until it is removed from the list.</summary>
    public List<TestOutcome> UnexpectedPasses { get; } = new();

    /// <summary>Exact entries that match no applicable test in this run.</summary>
    public IReadOnlyList<string> StaleEntries { get; }

    /// <summary>Whether the run meets the harness rules: no unexpected failures or passes and no unreadable catalog entries.</summary>
    public bool IsClean => UnexpectedFailures.Count == 0 && UnexpectedPasses.Count == 0 && LoadErrors.Count == 0;
}

/// <summary>Runs the applicable test cases of a catalog against an engine.</summary>
public static class SuiteRunner
{
    /// <summary>Runs <paramref name="catalog"/> under <paramref name="profile"/>.</summary>
    /// <param name="filter">A regular expression on test ids, or <see langword="null"/> for every test.</param>
    public static RunReport Run(LoadedCatalog catalog, RunProfile profile, ITestEngine engine, ExpectedFailures expected, string? filter, int maxParallelism, TimeSpan timeoutPerTest)
    {
        Regex? idFilter = filter is null ? null : new Regex(filter, RegexOptions.CultureInvariant);
        var outcomes = new ConcurrentBag<TestOutcome>();
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, maxParallelism) };

        Parallel.ForEach(catalog.TestCases, options, testCase =>
        {
            string id = testCase.IdFor(profile.Run);
            if (idFilter is not null && !idFilter.IsMatch(id))
            {
                return;
            }

            string? notApplicable = profile.WhyNotApplicable(testCase.Dependencies);
            if (notApplicable is not null)
            {
                outcomes.Add(new TestOutcome(id, TestStatus.NotApplicable, notApplicable));
                return;
            }

            outcomes.Add(RunOne(testCase, id, profile, engine, timeoutPerTest));
        });

        List<TestOutcome> ordered = outcomes.OrderBy(o => o.Id, StringComparer.Ordinal).ToList();
        return new RunReport(profile, ordered, expected, catalog.LoadErrors, filter);
    }

    private static TestOutcome RunOne(ConformanceTestCase testCase, string id, RunProfile profile, ITestEngine engine, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            EngineResult result = engine.Execute(testCase, profile, cts.Token);
            string? failure = AssertionEvaluator.Evaluate(testCase.Expected!, result, engine, testCase);
            return failure is null
                ? new TestOutcome(id, TestStatus.Passed, null)
                : new TestOutcome(id, TestStatus.Failed, failure);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return new TestOutcome(id, TestStatus.Failed, "Timed out after " + timeout.TotalSeconds + "s.");
        }
#pragma warning disable CA1031 // A harness or engine crash on one test must not stop the run.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return new TestOutcome(id, TestStatus.Failed, "Unhandled " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
