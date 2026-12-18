using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>The test cases read from a suite catalog, plus any test sets that could not be read.</summary>
public sealed class LoadedCatalog
{
    public LoadedCatalog(string suite, IReadOnlyList<ConformanceTestCase> testCases, IReadOnlyList<string> loadErrors)
    {
        Suite = suite;
        TestCases = testCases;
        LoadErrors = loadErrors;
    }

    public string Suite { get; }

    public IReadOnlyList<ConformanceTestCase> TestCases { get; }

    /// <summary>Test sets or test cases the harness could not read; each is reported as a failure.</summary>
    public IReadOnlyList<string> LoadErrors { get; }
}

/// <summary>
/// Reads catalogs of the QT3 suite (namespace <c>http://www.w3.org/2010/09/qt-fots-catalog</c>) and the
/// XSLT suite (<c>http://www.w3.org/2012/10/xslt-test-catalog</c>). The two formats differ in how they
/// write dependencies; everything else is handled by local name.
/// </summary>
public static class CatalogReader
{
    /// <summary>Reads a QT3 catalog. Dependencies are <c>&lt;dependency type= value=&gt;</c> elements.</summary>
    public static LoadedCatalog LoadQt3(string catalogPath) => Load("qt3", catalogPath, ReadQt3Dependencies);

    /// <summary>Reads an XSLT suite catalog. Dependencies are the children of a <c>&lt;dependencies&gt;</c> element.</summary>
    public static LoadedCatalog LoadXslt(string catalogPath) => Load("xslt", catalogPath, ReadXsltDependencies);

    /// <summary>
    /// Reads the XInclude suite's <c>testdescr.xml</c>: a <c>testsuite</c> of <c>testcases</c> collections, each with a
    /// <c>basedir</c> that the <c>href</c> of its <c>testcase</c> elements is relative to. The test set is the collection's
    /// <c>creator</c>; the optional features a test needs become <c>feature</c> dependencies; <c>type="error"</c> expects
    /// any resource or fatal error and <c>type="success"</c> the document named by <c>output</c>.
    /// </summary>
    public static LoadedCatalog LoadXInclude(string catalogPath)
    {
        string catalogDirectory = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
        XElement root = LoadXml(catalogPath);
        var testCases = new List<ConformanceTestCase>();
        var errors = new List<string>();
        foreach (XElement collection in root.ElementsNamed("testcases"))
        {
            string creator = ((string?)collection.Attribute("creator") ?? "(unnamed)").Replace(' ', '-').Replace(',', '-');
            string baseDirectory = Path.GetFullPath(Path.Combine(catalogDirectory, (string?)collection.Attribute("basedir") ?? string.Empty));
            foreach (XElement testCase in collection.ElementsNamed("testcase"))
            {
                string id = (string?)testCase.Attribute("id") ?? "(unnamed)";
                try
                {
                    string type = (string?)testCase.Attribute("type") ?? string.Empty;
                    string? output = testCase.ElementNamed("output")?.Value.Trim();
                    Assertion success = new XIncludeOutputAssertion(string.IsNullOrEmpty(output) ? null : Path.GetFullPath(Path.Combine(baseDirectory, output)));
                    Assertion expected = type switch
                    {
                        "error" => new ErrorAssertion("*"),
                        "success" => success,
                        "optional" => new CompositeAssertion(CompositeKind.AnyOf, new[] { success, new ErrorAssertion("*") }),
                        _ => throw new InvalidOperationException("Unknown test type '" + type + "'."),
                    };
                    var dependencies = ((string?)testCase.Attribute("features") ?? string.Empty)
                        .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(f => new Dependency("feature", f, true))
                        .ToList();
                    testCases.Add(new ConformanceTestCase("xinclude", creator, id, baseDirectory, testCase, dependencies, null, expected));
                }
                catch (InvalidOperationException ex)
                {
                    errors.Add("xinclude: test case " + creator + "/" + id + ": " + ex.Message);
                }
            }
        }

        return new LoadedCatalog("xinclude", testCases, errors);
    }

    private static LoadedCatalog Load(string suite, string catalogPath, Func<XElement, IEnumerable<Dependency>> readDependencies)
    {
        string catalogDirectory = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
        XElement catalog = LoadXml(catalogPath);
        Dictionary<string, TestEnvironment> globalEnvironments = ReadEnvironments(catalog, catalogDirectory);

        var testCases = new List<ConformanceTestCase>();
        var errors = new List<string>();
        foreach (XElement testSetRef in catalog.ElementsNamed("test-set"))
        {
            string setName = (string?)testSetRef.Attribute("name") ?? "(unnamed)";
            string setFile = (string?)testSetRef.Attribute("file") ?? string.Empty;
            try
            {
                string setPath = Path.Combine(catalogDirectory, setFile);
                string setDirectory = Path.GetDirectoryName(Path.GetFullPath(setPath))!;
                XElement testSet = LoadXml(setPath);
                Dictionary<string, TestEnvironment> setEnvironments = ReadEnvironments(testSet, setDirectory);
                List<Dependency> setDependencies = readDependencies(testSet).ToList();

                foreach (XElement testCase in testSet.ElementsNamed("test-case"))
                {
                    string caseName = (string?)testCase.Attribute("name") ?? "(unnamed)";
                    try
                    {
                        testCases.Add(ReadTestCase(suite, setName, caseName, setDirectory, testCase, setDependencies, setEnvironments, globalEnvironments, readDependencies));
                    }
                    catch (Exception ex) when (ex is IOException or XmlException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        errors.Add(suite + ": test case " + setName + "/" + caseName + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                errors.Add(suite + ": test set " + setName + " (" + setFile + "): " + ex.Message);
            }
        }

        return new LoadedCatalog(suite, testCases, errors);
    }

    private static ConformanceTestCase ReadTestCase(
        string suite,
        string setName,
        string caseName,
        string setDirectory,
        XElement testCase,
        List<Dependency> setDependencies,
        Dictionary<string, TestEnvironment> setEnvironments,
        Dictionary<string, TestEnvironment> globalEnvironments,
        Func<XElement, IEnumerable<Dependency>> readDependencies)
    {
        List<Dependency> caseDependencies = readDependencies(testCase).ToList();
        bool caseHasSpec = caseDependencies.Any(d => d.Type == "spec");
        var dependencies = setDependencies.Where(d => !(caseHasSpec && d.Type == "spec")).Concat(caseDependencies).ToList();

        TestEnvironment? environment = null;
        XElement? envElement = testCase.ElementNamed("environment");
        if (envElement is not null)
        {
            string? reference = (string?)envElement.Attribute("ref");
            if (reference is null)
            {
                environment = new TestEnvironment((string?)envElement.Attribute("name"), envElement, setDirectory);
            }
            else if (setEnvironments.TryGetValue(reference, out TestEnvironment? local))
            {
                environment = local;
            }
            else if (globalEnvironments.TryGetValue(reference, out TestEnvironment? global))
            {
                environment = global;
            }
            else
            {
                throw new InvalidOperationException("Unknown environment '" + reference + "'.");
            }
        }

        Assertion? expected = Assertion.ParseResult(testCase.ElementNamed("result"), setDirectory);
        if (expected is null)
        {
            throw new InvalidOperationException("The test case has no <result>.");
        }

        return new ConformanceTestCase(suite, setName, caseName, setDirectory, testCase, dependencies, environment, expected);
    }

    private static Dictionary<string, TestEnvironment> ReadEnvironments(XElement container, string baseDirectory)
    {
        var environments = new Dictionary<string, TestEnvironment>(StringComparer.Ordinal);
        foreach (XElement env in container.ElementsNamed("environment"))
        {
            string? name = (string?)env.Attribute("name");
            if (name is not null)
            {
                environments[name] = new TestEnvironment(name, env, baseDirectory);
            }
        }

        return environments;
    }

    private static IEnumerable<Dependency> ReadQt3Dependencies(XElement element) =>
        element.ElementsNamed("dependency").Select(d => new Dependency(
            (string?)d.Attribute("type") ?? string.Empty,
            ((string?)d.Attribute("value") ?? string.Empty).Trim(),
            !d.AttributeIsFalse("satisfied")));

    private static IEnumerable<Dependency> ReadXsltDependencies(XElement element)
    {
        XElement? dependencies = element.ElementNamed("dependencies");
        if (dependencies is null)
        {
            return Enumerable.Empty<Dependency>();
        }

        return dependencies.Elements().Select(d => new Dependency(
            d.Name.LocalName,
            ((string?)d.Attribute("value") ?? string.Empty).Trim(),
            !d.AttributeIsFalse("satisfied")));
    }

    internal static XElement LoadXml(string path)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null };
        using XmlReader reader = XmlReader.Create(path, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo).Root!;
    }
}
