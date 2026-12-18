using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Reads the W3C XML Schema test suite (XSTS): <c>suite.xml</c> names test set files, each holding test groups, each with at most one
/// <c>schemaTest</c> (schema documents that should or should not form a valid schema) and any number of <c>instanceTest</c> elements
/// (instances that should or should not validate against the group's schema). Every <c>schemaTest</c> and <c>instanceTest</c> is one
/// test case, named <c>group/test</c>.
/// </summary>
/// <remarks>
/// Applicability is expressed as dependencies, so <see cref="RunProfile.Xsd"/> decides it: one <c>xsd-version</c> dependency for each
/// level (suite, set, group, test) that has a <c>version</c> attribute, and one <c>xsd-status</c> dependency for the test's current status.
/// The expected outcome is kept whole as an <see cref="XsdValidityAssertion"/>, because a catalog is loaded once and shared by the 1.0 and 1.1 runs.
/// </remarks>
public static class XsdCatalogReader
{
    private const string Suite = "xsd";

    /// <summary>Reads <paramref name="suitePath"/> (<c>suite.xml</c>) and the test sets it references.</summary>
    public static LoadedCatalog Load(string suitePath)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(suitePath))!;
        XElement root = CatalogReader.LoadXml(suitePath);
        var errors = new List<string>();
        var sets = new List<(string File, XElement Root)>();
        foreach (XElement reference in root.ElementsNamed("testSetRef"))
        {
            string href = Uri.UnescapeDataString(HrefOf(reference) ?? string.Empty);
            string file = Path.GetFullPath(Path.Combine(directory, href));
            try
            {
                sets.Add((file, CatalogReader.LoadXml(file)));
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                errors.Add(Suite + ": test set " + href + ": " + ex.Message);
            }
        }

        // Names must be unique for test ids; the suite repeats some (Assert, CTA, TargetNS, VC, Zone) across contributors.
        Dictionary<string, int> nameCounts = sets
            .GroupBy(s => (string?)s.Root.Attribute("name") ?? Path.GetFileNameWithoutExtension(s.File), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        string? suiteVersion = (string?)root.Attribute("version");
        var testCases = new List<ConformanceTestCase>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string file, XElement set) in sets)
        {
            string name = (string?)set.Attribute("name") ?? Path.GetFileNameWithoutExtension(file);
            if (nameCounts[name] > 1)
            {
                name += "-" + ((string?)set.Attribute("contributor") ?? "unknown").ToLowerInvariant().Replace(' ', '-');
            }

            string setDirectory = Path.GetDirectoryName(file)!;
            string? setVersion = (string?)set.Attribute("version");
            foreach (XElement group in set.ElementsNamed("testGroup"))
            {
                string groupName = (string?)group.Attribute("name") ?? "(unnamed)";
                foreach (XElement test in group.Elements().Where(e => e.Name.LocalName is "schemaTest" or "instanceTest"))
                {
                    string testName = groupName + "/" + ((string?)test.Attribute("name") ?? "(unnamed)");
                    try
                    {
                        ConformanceTestCase testCase = ReadTest(name, testName, setDirectory, test, group, new[] { suiteVersion, setVersion });
                        if (ids.Add(testCase.IdFor("-")))
                        {
                            testCases.Add(testCase);
                        }
                        else
                        {
                            errors.Add(Suite + ": duplicate test " + name + "/" + testName);
                        }
                    }
                    catch (InvalidOperationException ex)
                    {
                        errors.Add(Suite + ": test " + name + "/" + testName + ": " + ex.Message);
                    }
                }
            }
        }

        return new LoadedCatalog(Suite, testCases, errors);
    }

    private static ConformanceTestCase ReadTest(string setName, string testName, string setDirectory, XElement test, XElement group, string?[] outerVersions)
    {
        var dependencies = new List<Dependency>();
        foreach (string? version in outerVersions.Concat(new[] { (string?)group.Attribute("version"), (string?)test.Attribute("version") }))
        {
            if (!string.IsNullOrWhiteSpace(version))
            {
                dependencies.Add(new Dependency("xsd-version", version!, true));
            }
        }

        dependencies.Add(new Dependency("xsd-status", (string?)test.ElementNamed("current")?.Attribute("status") ?? "unrecorded", true));

        List<XsdExpectation> alternatives = test.ElementsNamed("expected")
            .Select(e => new XsdExpectation(
                ((string?)e.Attribute("version") ?? string.Empty).Split(Whitespace, StringSplitOptions.RemoveEmptyEntries),
                (string?)e.Attribute("validity") ?? throw new InvalidOperationException("An expected element has no validity.")))
            .ToList();
        if (alternatives.Count == 0)
        {
            throw new InvalidOperationException("The test has no expected element.");
        }

        return new ConformanceTestCase(Suite, setName, testName, setDirectory, test, dependencies, null, new XsdValidityAssertion(alternatives));
    }

    private static readonly char[] Whitespace = { ' ', '\t', '\r', '\n' };

    private static string? HrefOf(XElement element) =>
        (string?)element.Attributes().FirstOrDefault(a => a.Name.LocalName == "href");
}
