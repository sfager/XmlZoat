using System;
using System.Collections.Generic;
using System.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// One conformance run: which spec level it tests and which optional features and
/// implementation-defined choices XmlZoat declares to the catalog (design.md Section 14,
/// "Harness rules"). A test case applies to the run only if all of its dependencies hold.
/// </summary>
public sealed class RunProfile
{
    private readonly HashSet<string> _specTokens;
    private readonly HashSet<string> _features;
    private readonly Dictionary<string, Func<string, bool>> _otherDependencies;

    private RunProfile(
        string suite,
        string run,
        string description,
        IEnumerable<string> specTokens,
        IEnumerable<string> features,
        Dictionary<string, Func<string, bool>> otherDependencies)
    {
        Suite = suite;
        Run = run;
        Description = description;
        _specTokens = new HashSet<string>(specTokens, StringComparer.Ordinal);
        _features = new HashSet<string>(features, StringComparer.Ordinal);
        _otherDependencies = otherDependencies;
    }

    /// <summary>The suite key (<c>qt3</c> or <c>xslt</c>).</summary>
    public string Suite { get; }

    /// <summary>The run key, which is the second segment of test identifiers.</summary>
    public string Run { get; }

    /// <summary>A label for reports, for example "QT3 — XPath 2.0".</summary>
    public string Description { get; }

    /// <summary>
    /// QT3 run for XPath 2.0 (<c>XP20</c>) or XQuery 1.0 (<c>XQ10</c>). The optional features are those
    /// design.md Section 2 puts in scope for v1; Static Typing is off by default, so tests that need it
    /// are not applicable to this run.
    /// </summary>
    public static RunProfile Qt3(string run)
    {
        string[] spec = run switch
        {
            "xp20" => new[] { "XP20", "XP20+" },
            "xq10" => new[] { "XQ10", "XQ10+" },
            _ => throw new ArgumentException("Unknown QT3 run " + run, nameof(run)),
        };

        string[] features =
        {
            "schemaImport", "schemaValidation", "moduleImport", "serialization", "namespace-axis",
            "infoset-dtd", "xpath-1.0-compatibility", "schema-location-hint", "typedData",
            "collection-stability", "non_empty_sequence_collection",
        };

        // XQuery 1.0 has no namespace axis and no XPath 1.0 compatibility mode (XQuery 1.0 §3.2.1.1; XPath 2.0 §3.10.1 is XPath only).
        if (run == "xq10")
        {
            features = features.Where(f => f is not "namespace-axis" and not "xpath-1.0-compatibility").ToArray();
        }

        var other = new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal)
        {
            ["xml-version"] = v => v is "1.0" or "1.0:5+",
            ["xsd-version"] = v => v == "1.1",
            ["language"] = v => v == "en",
            ["default-language"] = v => v == "en",
            ["unicode-normalization-form"] = v => v is "NFC" or "NFD" or "NFKC" or "NFKD",
            ["limits"] = v => v == "year_lt_0",
            ["calendar"] = _ => false,
            ["format-integer-sequence"] = _ => false,
            ["unicode-version"] = _ => false,
        };

        string label = run == "xp20" ? "XPath 2.0" : "XQuery 1.0";
        return new RunProfile("qt3", run, "QT3 — " + label, spec, features, other);
    }

    /// <summary>XSLT suite run for XSLT 2.0 (<c>xslt20</c>) or XSLT 1.0 mode (<c>xslt10</c>).</summary>
    public static RunProfile Xslt(string run)
    {
        string[] spec = run switch
        {
            "xslt20" => new[] { "XSLT20", "XSLT20+", "XSLT10+" },
            "xslt10" => new[] { "XSLT10", "XSLT10+" },
            _ => throw new ArgumentException("Unknown XSLT run " + run, nameof(run)),
        };

        string[] features =
        {
            "schema_aware", "serialization", "backwards_compatibility", "namespace_axis", "dtd",
            "disabling_output_escaping", "XML_1.1", "XSD_1.1", "HTML4", "built_in_derived_types",
        };

        var other = new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal)
        {
            ["year_component_values"] = v => v is "support negative year" or "support year above 9999" or "support year zero",
            ["on-multiple-match"] = v => v == "recover",
            ["additional_normalization_form"] = _ => true,
            ["languages_for_numbering"] = v => v == "en",
            ["languages_for_date_time_formatting"] = v => v == "en",
            ["maximum_number_of_decimal_digits"] = v => int.TryParse(v, out int n) && n <= 28,
            ["default_output_encoding"] = v => v == "UTF-8",
            ["unparsed_text_encoding"] = v => v is "iso-8859-1" or "UTF-8" or "UTF-16",
        };

        string label = run == "xslt20" ? "XSLT 2.0" : "XSLT 1.0";
        return new RunProfile("xslt", run, "XSLT test suite — " + label, spec, features, other);
    }

    /// <summary>
    /// The W3C XInclude suite. Optional features: the <c>xpointer()</c> scheme and language fixup are
    /// in scope for v1. <c>unparsed-entities</c> needs a tree that keeps the DTD's unparsed entity and notation declarations, which it does not yet (docs/conformance.md), and <c>unexpanded-entities</c> needs a parser that does not expand external entities, which the
    /// <c>XmlReader</c> front end cannot do; it arrives with the custom parser (Phase 10), so those tests are not applicable.
    /// </summary>
    public static RunProfile XInclude() =>
        new("xinclude", "xinclude10", "W3C XInclude 1.0", Array.Empty<string>(), new[] { "xpointer-scheme", "lang-fixup" }, new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal));

    /// <summary>
    /// Returns <see langword="null"/> if the test applies to this run, or the first dependency that
    /// excludes it. A test-case spec dependency replaces the test-set one; other dependencies combine.
    /// </summary>
    public string? WhyNotApplicable(IReadOnlyList<Dependency> dependencies)
    {
        foreach (Dependency d in dependencies)
        {
            bool holds = d.Type switch
            {
                "spec" => d.Value.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Any(_specTokens.Contains),
                "feature" => _features.Contains(d.Value),
                _ => _otherDependencies.TryGetValue(d.Type, out Func<string, bool>? check) && AnyToken(d.Value, check),
            };

            if (holds != d.Satisfied)
            {
                return d.Type == "spec"
                    ? "spec " + d.Value
                    : d.Type + " " + d.Value + (d.Satisfied ? string.Empty : " (needs absence)");
            }
        }

        return null;
    }

    private static readonly char[] Whitespace = { ' ', '\t', '\r', '\n' };

    private static bool AnyToken(string value, Func<string, bool> check)
    {
        if (check(value))
        {
            return true;
        }

        return value.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Any(check);
    }
}
