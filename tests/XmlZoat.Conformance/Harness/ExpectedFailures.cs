using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// The reviewed list of known failures, tests/expected-failures.txt (design.md Section 14). Each
/// line is <c>test-id | reason</c>; <c>#</c> starts a comment. A test id may contain <c>*</c>, which
/// matches any characters, so a whole run can be listed while its language is not built yet.
/// </summary>
/// <remarks>
/// A listed test that fails is an expected failure. A test listed by exact id that passes is an
/// "unexpected pass" and must be removed from the list. Tests matched only by a wildcard may pass
/// freely; the report counts them so the wildcard can be narrowed.
/// </remarks>
public sealed class ExpectedFailures
{
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private readonly List<(Regex Pattern, string Text, string Reason)> _patterns = new();

    /// <summary>Parses the file contents. Throws <see cref="FormatException"/> for a line without a reason.</summary>
    public static ExpectedFailures Parse(IEnumerable<string> lines)
    {
        var result = new ExpectedFailures();
        int lineNumber = 0;
        foreach (string raw in lines)
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            int bar = line.IndexOf('|');
            string id = bar < 0 ? line : line.Substring(0, bar).Trim();
            string reason = bar < 0 ? string.Empty : line.Substring(bar + 1).Trim();
            if (id.Length == 0 || reason.Length == 0)
            {
                throw new FormatException("expected-failures.txt line " + lineNumber + ": expected 'test-id | reason'.");
            }

            if (id.IndexOf('*') >= 0)
            {
                string regex = "^" + string.Join(".*", id.Split('*').Select(Regex.Escape)) + "$";
                result._patterns.Add((new Regex(regex, RegexOptions.CultureInvariant), id, reason));
            }
            else
            {
                result._exact[id] = reason;
            }
        }

        return result;
    }

    /// <summary>Reads the file; a missing file means no expected failures.</summary>
    public static ExpectedFailures Load(string path) =>
        File.Exists(path) ? Parse(File.ReadAllLines(path)) : new ExpectedFailures();

    /// <summary>How <paramref name="id"/> is listed.</summary>
    public Listing Find(string id)
    {
        if (_exact.TryGetValue(id, out string? reason))
        {
            return new Listing(ListingKind.Exact, reason);
        }

        foreach ((Regex pattern, _, string patternReason) in _patterns)
        {
            if (pattern.IsMatch(id))
            {
                return new Listing(ListingKind.Pattern, patternReason);
            }
        }

        return new Listing(ListingKind.None, null);
    }

    /// <summary>Exact entries under <paramref name="prefix"/> that name none of <paramref name="knownIds"/>.</summary>
    public IEnumerable<string> StaleEntries(string prefix, ISet<string> knownIds) =>
        _exact.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && !knownIds.Contains(k)).OrderBy(k => k, StringComparer.Ordinal);
}

public enum ListingKind
{
    None,
    Exact,
    Pattern,
}

public readonly struct Listing
{
    public Listing(ListingKind kind, string? reason)
    {
        Kind = kind;
        Reason = reason;
    }

    public ListingKind Kind { get; }

    public string? Reason { get; }
}
