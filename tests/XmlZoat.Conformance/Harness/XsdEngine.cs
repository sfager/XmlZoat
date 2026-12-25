using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.Conformance.Harness;

/// <summary>The outcome an engine reports for an XSD suite test: whether the schema is valid, or the instance is valid against the schema.</summary>
public sealed class XsdOutcome
{
    public XsdOutcome(RunProfile profile, bool valid, string? detail = null)
    {
        Profile = profile;
        Valid = valid;
        Detail = detail;
    }

    /// <summary>The run, which decides which of the test's expected alternatives applies.</summary>
    public RunProfile Profile { get; }

    public bool Valid { get; }

    /// <summary>What the processor found, for failure messages.</summary>
    public string? Detail { get; }
}

/// <summary>The files an XSD suite test names, resolved against the directory of its test set.</summary>
public sealed class XsdTestFiles
{
    private XsdTestFiles(bool isSchemaTest, IReadOnlyList<string> schemaDocuments, string? instanceDocument)
    {
        IsSchemaTest = isSchemaTest;
        SchemaDocuments = schemaDocuments;
        InstanceDocument = instanceDocument;
    }

    /// <summary>A schema test checks the schema; an instance test validates an instance.</summary>
    public bool IsSchemaTest { get; }

    /// <summary>
    /// The schema documents of the group's <c>schemaTest</c>, in order; empty for the few groups that have none, whose instances
    /// find their schema through <c>xsi:schemaLocation</c>. A schema document referenced by others (<c>xs:include</c>,
    /// <c>xs:import</c>, <c>xs:redefine</c>, <c>xs:override</c>) is listed too, so a processor can load all of them.
    /// </summary>
    public IReadOnlyList<string> SchemaDocuments { get; }

    /// <summary>The instance document of an instance test.</summary>
    public string? InstanceDocument { get; }

    /// <summary>Every referenced file, for checking that the suite contains it.</summary>
    public IEnumerable<string> All => InstanceDocument is null ? SchemaDocuments : SchemaDocuments.Concat(new[] { InstanceDocument });

    /// <summary>Resolves the files of <paramref name="testCase"/>.</summary>
    public static XsdTestFiles Of(ConformanceTestCase testCase)
    {
        XElement test = testCase.Element;
        bool isSchemaTest = test.Name.LocalName == "schemaTest";
        XElement? schemaTest = isSchemaTest ? test : test.Parent?.ElementNamed("schemaTest");
        List<string> schemas = schemaTest is null
            ? new List<string>()
            : schemaTest.ElementsNamed("schemaDocument").Select(d => Resolve(testCase.BaseDirectory, d)).ToList();
        string? instance = isSchemaTest ? null : test.ElementNamed("instanceDocument") is { } d2 ? Resolve(testCase.BaseDirectory, d2) : null;
        return new XsdTestFiles(isSchemaTest, schemas, instance);
    }

    private static string Resolve(string directory, XElement reference)
    {
        string href = (string?)reference.Attributes().FirstOrDefault(a => a.Name.LocalName == "href") ?? string.Empty;
        return Path.GetFullPath(Path.Combine(directory, Uri.UnescapeDataString(href)));
    }
}

/// <summary>
/// Adapter for the W3C XML Schema test suite. It resolves the test's files and checks the suite contains them. The schema
/// processor itself arrives in Phase 7 (docs/design.md Section 15), and until then every test that has its files reports
/// "not implemented"; each later slice replaces that with a call into the processor.
/// </summary>
public sealed class XsdEngine : ITestEngine
{
    /// <summary>The directory of the XML Schema test suite that holds <paramref name="schemaPath"/>, so a test's <c>schemaLocation</c> may reach its sibling directories but nothing outside the suite.</summary>
    private static string SuiteRoot(string schemaPath)
    {
        for (DirectoryInfo? d = new FileInfo(schemaPath).Directory; d is not null; d = d.Parent)
        {
            if (d.Name == "xsd")
            {
                return d.FullName;
            }
        }

        return Path.GetDirectoryName(Path.GetFullPath(schemaPath))!;
    }

    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken)
    {
        XsdTestFiles files = XsdTestFiles.Of(testCase);
        string[] missing = files.All.Where(f => !File.Exists(f)).ToArray();
        if (missing.Length > 0)
        {
            return EngineResult.Error("missing-test-file", "The suite does not contain " + string.Join(", ", missing.Select(f => Path.GetFileName(f))) + ".");
        }

        XsdVersion version = profile.Run == "xsd10" ? XsdVersion.Xsd10 : XsdVersion.Xsd11;
        var resolver = new MappedResourceResolver(new FileSystemResourceResolver(SuiteRoot(files.SchemaDocuments.Count == 0 ? files.InstanceDocument! : files.SchemaDocuments[0])), MappedResourceResolver.W3cSchemaDocuments);
        SchemaCheckResult check = files.IsSchemaTest ? SchemaChecker.Check(files.SchemaDocuments, version, resolver) : SchemaChecker.CheckForInstance(files.SchemaDocuments, files.InstanceDocument!, version, resolver);
        if (!files.IsSchemaTest)
        {
            if (check.Outcome == SchemaCheckOutcome.Invalid && files.SchemaDocuments.Count == 0)
            {
                // The instance's schema comes only from its location hints, and that schema is not valid.
                return EngineResult.Success(new XsdOutcome(profile, valid: false, string.Join("; ", check.Errors.Take(3))));
            }

            if (check.Outcome == SchemaCheckOutcome.Invalid)
            {
                // No instance is valid against a schema that is itself invalid.
                return EngineResult.Success(new XsdOutcome(profile, valid: false, "The schema is invalid: " + string.Join("; ", check.Errors.Take(3))));
            }

            if (check.Outcome != SchemaCheckOutcome.Valid || check.Schema is null)
            {
                return EngineResult.NotImplemented("The instance's schema is not decided yet: " + string.Join("; ", check.Errors.Concat(check.Unsupported).Take(3)));
            }

            ValidationResult validation = InstanceValidator.ValidateFile(check.Schema, files.InstanceDocument!, version);
            return validation.Outcome == ValidationOutcome.Unknown
                ? EngineResult.NotImplemented(validation.Message ?? "A constraint the validator does not model yet.")
                : EngineResult.Success(new XsdOutcome(profile, validation.Outcome == ValidationOutcome.Valid, validation.Message));
        }

        return check.Outcome switch
        {
            SchemaCheckOutcome.Valid => EngineResult.Success(new XsdOutcome(profile, valid: true)),
            SchemaCheckOutcome.Invalid => EngineResult.Success(new XsdOutcome(profile, valid: false, string.Join("; ", check.Errors.Take(3)))),
            _ => EngineResult.NotImplemented(string.Join("; ", check.Unsupported)),
        };
    }

    public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase)
    {
        if (assertion is not XsdValidityAssertion validity || result.Value is not XsdOutcome outcome)
        {
            return "Unexpected assertion " + assertion + " or result.";
        }

        string? expected = validity.ExpectedFor(outcome.Profile);
        if (expected is null)
        {
            return "The test has no expected outcome for " + outcome.Profile.Description + ".";
        }

        // "indeterminate": the specification leaves the outcome to the implementation, so either one is correct.
        if (expected == "indeterminate" || (expected == "valid") == outcome.Valid)
        {
            return null;
        }

        return "Expected " + expected + " but the " + (XsdTestFiles.Of(testCase).IsSchemaTest ? "schema" : "instance") + " was " + (outcome.Valid ? "valid" : "invalid") + "." + (outcome.Detail is null ? string.Empty : " " + outcome.Detail);
    }
}
