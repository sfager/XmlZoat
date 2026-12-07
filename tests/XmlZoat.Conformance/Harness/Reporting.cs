using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace XmlZoat.Conformance.Harness;

/// <summary>Writes run reports to <c>artifacts/conformance</c> and, on request, updates docs/conformance.md.</summary>
public static class Reporting
{
    private const int MaxListed = 200;

    /// <summary>A one-line summary for the test log.</summary>
    public static string Summary(RunReport r) => string.Format(
        CultureInfo.InvariantCulture,
        "{0}: {1} applicable, {2} passed, {3} failed ({4} expected), {5} not applicable; {6} unexpected failures, {7} unexpected passes, {8} unreadable catalog entries.",
        r.Profile.Description, r.Applicable, r.Passed, r.Failed, r.ExpectedFailureCount, r.NotApplicable,
        r.UnexpectedFailures.Count, r.UnexpectedPasses.Count, r.LoadErrors.Count);

    /// <summary>Writes <c>{suite}-{run}.md</c> and <c>{suite}-{run}.tsv</c> to <paramref name="directory"/>.</summary>
    public static void Write(RunReport r, string directory)
    {
        Directory.CreateDirectory(directory);
        string stem = Path.Combine(directory, r.Profile.Suite + "-" + r.Profile.Run);
        File.WriteAllText(stem + ".md", Markdown(r), Encoding.UTF8);

        var tsv = new StringBuilder("id\tstatus\tmessage\n");
        foreach (TestOutcome o in r.Outcomes)
        {
            tsv.Append(o.Id).Append('\t').Append(o.Status).Append('\t').Append(Clean(o.Message)).Append('\n');
        }

        File.WriteAllText(stem + ".tsv", tsv.ToString(), Encoding.UTF8);
    }

    /// <summary>The Markdown report.</summary>
    public static string Markdown(RunReport r)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(r.Profile.Description).Append("\n\n");
        if (r.Filter is not null)
        {
            sb.Append("Filtered run: `").Append(r.Filter).Append("`\n\n");
        }

        sb.Append("| Applicable | Passed | Failed | Expected failures | Passed under wildcard | Not applicable |\n");
        sb.Append("| --- | --- | --- | --- | --- | --- |\n");
        sb.AppendFormat(CultureInfo.InvariantCulture, "| {0} | {1} | {2} | {3} | {4} | {5} |\n\n", r.Applicable, r.Passed, r.Failed, r.ExpectedFailureCount, r.PassedUnderWildcard, r.NotApplicable);

        Section(sb, "Unreadable catalog entries", r.LoadErrors);
        Section(sb, "Unexpected failures", r.UnexpectedFailures.Select(o => "`" + o.Id + "`: " + Clean(o.Message)));
        Section(sb, "Unexpected passes (remove from expected-failures.txt)", r.UnexpectedPasses.Select(o => "`" + o.Id + "`"));
        Section(sb, "Stale expected-failures entries", r.StaleEntries.Select(s => "`" + s + "`"));

        sb.Append("## Not applicable, by first unmet dependency\n\n| Dependency | Tests |\n| --- | --- |\n");
        foreach (IGrouping<string?, TestOutcome> g in r.Outcomes.Where(o => o.Status == TestStatus.NotApplicable).GroupBy(o => o.Message).OrderByDescending(g => g.Count()))
        {
            sb.Append("| ").Append(Clean(g.Key)).Append(" | ").Append(g.Count().ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Rewrites the row of the Results table in docs/conformance.md whose first two cells match
    /// <paramref name="suiteCell"/> and <paramref name="filterCell"/>.
    /// </summary>
    public static void UpdateConformanceDoc(string docPath, string suiteCell, string filterCell, RunReport r)
    {
        string[] lines = File.ReadAllLines(docPath);
        string prefix = "| " + suiteCell + " | " + filterCell + " |";
        string row = string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} | {2} | {3} | {4} |",
            prefix, r.Passed, r.Failed, r.ExpectedFailureCount, DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith(prefix, StringComparison.Ordinal))
            {
                lines[i] = row;
                File.WriteAllLines(docPath, lines);
                return;
            }
        }

        throw new InvalidOperationException("No row starting '" + prefix + "' in " + docPath);
    }

    private static void Section(StringBuilder sb, string title, IEnumerable<string> items)
    {
        List<string> list = items.ToList();
        if (list.Count == 0)
        {
            return;
        }

        sb.Append("## ").Append(title).Append(" (").Append(list.Count.ToString(CultureInfo.InvariantCulture)).Append(")\n\n");
        foreach (string item in list.Take(MaxListed))
        {
            sb.Append("- ").Append(item).Append('\n');
        }

        if (list.Count > MaxListed)
        {
            sb.Append("- … and ").Append((list.Count - MaxListed).ToString(CultureInfo.InvariantCulture)).Append(" more (see the .tsv file)\n");
        }

        sb.Append('\n');
    }

    private static string Clean(string? message) =>
        message is null ? string.Empty : message.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace("|", "\\|");
}
