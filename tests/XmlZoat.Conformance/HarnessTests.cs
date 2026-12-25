using System;
using System.IO;
using System.Linq;
using System.Threading;
using XmlZoat.Conformance.Harness;

namespace XmlZoat.Conformance;

/// <summary>Tests of the harness itself, on small inline catalogs.</summary>
[TestFixture]
public class HarnessTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "xmlzoat-harness-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "fn"));
        File.WriteAllText(Path.Combine(_dir, "catalog.xml"), """
            <catalog xmlns="http://www.w3.org/2010/09/qt-fots-catalog">
              <environment name="empty"/>
              <test-set name="fn-demo" file="fn/demo.xml"/>
            </catalog>
            """);
        File.WriteAllText(Path.Combine(_dir, "fn", "demo.xml"), """
            <test-set xmlns="http://www.w3.org/2010/09/qt-fots-catalog" name="fn-demo">
              <dependency type="spec" value="XP20+ XQ10+"/>
              <environment name="local"><source role="." file="data.xml"/></environment>
              <test-case name="no-deps">
                <environment ref="empty"/>
                <test>1</test>
                <result><assert-eq>1</assert-eq></result>
              </test-case>
              <test-case name="xq30-only">
                <dependency type="spec" value="XQ30+"/>
                <environment ref="local"/>
                <test>1</test>
                <result><error code="XPST0003"/></result>
              </test-case>
              <test-case name="hof">
                <dependency type="feature" value="higherOrderFunctions"/>
                <test>1</test>
                <result><any-of><error code="FOAR0001"/><assert-true/></any-of></result>
              </test-case>
              <test-case name="needs-no-static-typing">
                <dependency type="feature" value="staticTyping" satisfied="false"/>
                <test>1</test>
                <result><error code="XPTY0004"/></result>
              </test-case>
            </test-set>
            """);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    [Test]
    public void LoadQt3_ReadsCasesEnvironmentsAndAssertions()
    {
        // Act
        LoadedCatalog catalog = CatalogReader.LoadQt3(Path.Combine(_dir, "catalog.xml"));

        // Assert
        ConformanceTestCase local = catalog.TestCases.Single(t => t.Name == "xq30-only");
        Assert.Multiple(() =>
        {
            Assert.That(catalog.LoadErrors, Is.Empty);
            Assert.That(catalog.TestCases.Select(t => t.Name), Is.EqualTo(new[] { "no-deps", "xq30-only", "hof", "needs-no-static-typing" }));
            Assert.That(local.Environment!.Name, Is.EqualTo("local"));
            Assert.That(local.Environment.BaseDirectory, Is.EqualTo(Path.Combine(_dir, "fn")));
            Assert.That(local.Dependencies.Single(d => d.Type == "spec").Value, Is.EqualTo("XQ30+"), "a case-level spec replaces the set-level one");
            Assert.That(catalog.TestCases.Single(t => t.Name == "hof").Expected!.AcceptedErrorCodes(), Is.EqualTo(new[] { "FOAR0001" }));
        });
    }

    [Test]
    public void RunProfile_FiltersByDependencies()
    {
        LoadedCatalog catalog = CatalogReader.LoadQt3(Path.Combine(_dir, "catalog.xml"));
        RunProfile xp20 = RunProfile.Qt3("xp20");

        string?[] reasons = catalog.TestCases.Select(t => xp20.WhyNotApplicable(t.Dependencies)).ToArray();

        Assert.That(reasons, Is.EqualTo(new[] { null, "spec XQ30+", "feature higherOrderFunctions", null }));
    }

    [Test]
    public void Run_ClassifiesAgainstExpectedFailures()
    {
        // Arrange: the engine raises XPTY0004 for everything.
        LoadedCatalog catalog = CatalogReader.LoadQt3(Path.Combine(_dir, "catalog.xml"));
        var expected = ExpectedFailures.Parse(new[]
        {
            "# comment",
            "qt3/xp20/fn-demo/needs-no-static-typing | listed but now passes",
        });

        // Act
        RunReport report = SuiteRunner.Run(catalog, RunProfile.Qt3("xp20"), new ErrorEngine("XPTY0004"), expected, null, 2, TimeSpan.FromSeconds(10));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(report.Applicable, Is.EqualTo(2));
            Assert.That(report.Passed, Is.EqualTo(1));
            Assert.That(report.UnexpectedFailures.Select(o => o.Id), Is.EqualTo(new[] { "qt3/xp20/fn-demo/no-deps" }));
            Assert.That(report.UnexpectedPasses.Select(o => o.Id), Is.EqualTo(new[] { "qt3/xp20/fn-demo/needs-no-static-typing" }));
            Assert.That(report.IsClean, Is.False);
        });
    }

    [Test]
    public void ExpectedFailures_WildcardCoversFailuresAndToleratesPasses()
    {
        var expected = ExpectedFailures.Parse(new[] { "qt3/xp20/* | not built" });

        Listing listing = expected.Find("qt3/xp20/fn-demo/no-deps");

        Assert.Multiple(() =>
        {
            Assert.That(listing.Kind, Is.EqualTo(ListingKind.Pattern));
            Assert.That(listing.Reason, Is.EqualTo("not built"));
            Assert.That(expected.Find("qt3/xq10/fn-demo/no-deps").Kind, Is.EqualTo(ListingKind.None));
        });
    }

    [Test]
    public void ExpectedFailures_RuntimePrefix_AppliesOnlyOnThatRuntime()
    {
        // Arrange
        string[] lines = { "@net8.0 xinclude/x/a | needs a code page", "xinclude/x/b | always" };

        // Act
        var onCore = ExpectedFailures.Parse(lines, "net8.0");
        var onFramework = ExpectedFailures.Parse(lines, "net48");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(onCore.Find("xinclude/x/a").Kind, Is.EqualTo(ListingKind.Exact));
            Assert.That(onFramework.Find("xinclude/x/a").Kind, Is.EqualTo(ListingKind.None));
            Assert.That(onFramework.Find("xinclude/x/b").Kind, Is.EqualTo(ListingKind.Exact));
        });
    }

    [Test]
    public void ExpectedFailures_RuntimePrefixWithoutAnEntry_IsRejected()
    {
        Assert.That(() => ExpectedFailures.Parse(new[] { "@net8.0" }), Throws.InstanceOf<FormatException>());
    }
    [Test]
    public void ExpectedFailures_LineWithoutReason_IsRejected()
    {
        Assert.That(() => ExpectedFailures.Parse(new[] { "qt3/xp20/fn-demo/no-deps" }), Throws.InstanceOf<FormatException>());
    }

    [Test]
    public void LoadXInclude_ReadsTypesFeaturesAndOutputs()
    {
        // Arrange
        string catalog = Path.Combine(_dir, "testdescr.xml");
        File.WriteAllText(catalog, """
            <testsuite>
              <testcases creator="Some Body" basedir="a/docs">
                <testcase id="ok" href="ok.xml" type="success"><output>../result/ok.xml</output></testcase>
                <testcase id="bad" href="bad.xml" type="error" features="xpointer-scheme lang-fixup"/>
                <testcase id="maybe" href="maybe.xml" type="optional"/>
                <testcase id="odd" href="odd.xml" type="wrong"/>
              </testcases>
            </testsuite>
            """);

        // Act
        LoadedCatalog loaded = CatalogReader.LoadXInclude(catalog);

        // Assert
        ConformanceTestCase ok = loaded.TestCases.Single(t => t.Name == "ok");
        ConformanceTestCase bad = loaded.TestCases.Single(t => t.Name == "bad");
        Assert.Multiple(() =>
        {
            Assert.That(loaded.TestCases.Select(t => t.IdFor("xinclude10")), Is.EqualTo(new[] { "xinclude/xinclude10/Some-Body/ok", "xinclude/xinclude10/Some-Body/bad", "xinclude/xinclude10/Some-Body/maybe" }));
            Assert.That(((XIncludeOutputAssertion)ok.Expected!).ExpectedFile, Is.EqualTo(Path.GetFullPath(Path.Combine(_dir, "a", "result", "ok.xml"))));
            Assert.That(bad.Expected, Is.InstanceOf<ErrorAssertion>());
            Assert.That(bad.Dependencies.Select(d => d.Value), Is.EqualTo(new[] { "xpointer-scheme", "lang-fixup" }));
            Assert.That(loaded.TestCases.Single(t => t.Name == "maybe").Expected, Is.InstanceOf<CompositeAssertion>());
            Assert.That(loaded.LoadErrors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void XIncludeProfile_SkipsTestsThatNeedUnexpandedEntities()
    {
        RunProfile profile = RunProfile.XInclude();

        Assert.Multiple(() =>
        {
            Assert.That(profile.WhyNotApplicable(new[] { new Dependency("feature", "xpointer-scheme", true) }), Is.Null);
            Assert.That(profile.WhyNotApplicable(new[] { new Dependency("feature", "unexpanded-entities", true) }), Is.Not.Null);
        });
    }

    private string WriteXsdSuite()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "meta"));
        Directory.CreateDirectory(Path.Combine(_dir, "data"));
        File.WriteAllText(Path.Combine(_dir, "data", "a.xsd"), "<schema/>");
        File.WriteAllText(Path.Combine(_dir, "data", "a.xml"), "<a/>");
        File.WriteAllText(Path.Combine(_dir, "suite.xml"), """
            <testSuite xmlns="http://www.w3.org/XML/2004/xml-schema-test-suite/" xmlns:xlink="http://www.w3.org/1999/xlink" name="t" releaseDate="2007-06-15" schemaVersion="x">
              <testSetRef xlink:href="meta/one.testSet"/>
              <testSetRef xlink:href="meta/two.testSet"/>
            </testSuite>
            """);
        File.WriteAllText(Path.Combine(_dir, "meta", "one.testSet"), """
            <testSet xmlns="http://www.w3.org/XML/2004/xml-schema-test-suite/" xmlns:xlink="http://www.w3.org/1999/xlink" name="Same" contributor="Alpha">
              <testGroup name="g1">
                <schemaTest name="s"><schemaDocument xlink:href="../data/a.xsd"/><expected validity="valid"/><current status="accepted" date="2007-01-01"/></schemaTest>
                <instanceTest name="i"><instanceDocument xlink:href="../data/a.xml"/>
                  <expected validity="invalid" version="1.0"/><expected validity="valid" version="1.1"/><current status="stable" date="2007-01-01"/></instanceTest>
              </testGroup>
              <testGroup name="g2" version="1.1">
                <schemaTest name="s"><schemaDocument xlink:href="../data/a.xsd"/><expected validity="valid"/><current status="queried" date="2007-01-01"/></schemaTest>
              </testGroup>
              <testGroup name="g3">
                <instanceTest name="i" version="1.0 1.1"><instanceDocument xlink:href="../data/missing.xml"/><expected validity="indeterminate"/></instanceTest>
                <instanceTest name="broken"><instanceDocument xlink:href="../data/a.xml"/></instanceTest>
              </testGroup>
            </testSet>
            """);
        File.WriteAllText(Path.Combine(_dir, "meta", "two.testSet"), """
            <testSet xmlns="http://www.w3.org/XML/2004/xml-schema-test-suite/" xmlns:xlink="http://www.w3.org/1999/xlink" name="Same" contributor="Beta Corp" version="1.0">
              <testGroup name="g1"><schemaTest name="s"><schemaDocument xlink:href="../data/a.xsd"/><expected validity="valid"/></schemaTest></testGroup>
            </testSet>
            """);
        return Path.Combine(_dir, "suite.xml");
    }

    [Test]
    public void XsdCatalog_ReadsGroupsTestsAndVersions()
    {
        // Arrange
        string suite = WriteXsdSuite();

        // Act
        LoadedCatalog loaded = XsdCatalogReader.Load(suite);

        // Assert: set names that repeat get the contributor, and each schema or instance test is a case named group/test.
        Assert.Multiple(() =>
        {
            Assert.That(loaded.TestCases.Select(t => t.IdFor("xsd11")), Is.EqualTo(new[]
            {
                "xsd/xsd11/Same-alpha/g1/s", "xsd/xsd11/Same-alpha/g1/i", "xsd/xsd11/Same-alpha/g2/s", "xsd/xsd11/Same-alpha/g3/i",
                "xsd/xsd11/Same-beta-corp/g1/s",
            }));
            Assert.That(loaded.LoadErrors, Has.Count.EqualTo(1));
            Assert.That(loaded.LoadErrors[0], Does.Contain("broken").And.Contain("no expected"));
        });
    }

    [Test]
    public void XsdProfile_AppliesVersionAndStatusTokens()
    {
        // Arrange
        LoadedCatalog loaded = XsdCatalogReader.Load(WriteXsdSuite());
        RunProfile v10 = RunProfile.Xsd("xsd10");
        RunProfile v11 = RunProfile.Xsd("xsd11");
        Func<string, ConformanceTestCase> byName = n => loaded.TestCases.Single(t => t.IdFor("x").EndsWith(n, StringComparison.Ordinal));

        // Act and Assert
        Assert.Multiple(() =>
        {
            Assert.That(v10.WhyNotApplicable(byName("Same-alpha/g1/s").Dependencies), Is.Null);
            Assert.That(v10.WhyNotApplicable(byName("Same-alpha/g2/s").Dependencies), Is.EqualTo("xsd-version 1.1"), "a 1.1 group");
            Assert.That(v11.WhyNotApplicable(byName("Same-alpha/g2/s").Dependencies), Is.EqualTo("xsd-status queried"), "a queried test is not authoritative");
            Assert.That(v11.WhyNotApplicable(byName("Same-beta-corp/g1/s").Dependencies), Is.EqualTo("xsd-version 1.0"), "a 1.0 test set");
            Assert.That(v10.WhyNotApplicable(byName("Same-alpha/g3/i").Dependencies), Is.Null, "a test with no status recorded applies");
            Assert.That(v11.WhyNotApplicable(byName("Same-alpha/g3/i").Dependencies), Is.Null, "any one token of a list is enough");
        });
    }

    [Test]
    public void XsdValidity_ChoosesTheExpectationForTheRun()
    {
        // Arrange
        var versioned = new XsdValidityAssertion(new[] { new XsdExpectation(new[] { "1.0" }, "invalid"), new XsdExpectation(new[] { "1.1" }, "valid") });
        var withDefault = new XsdValidityAssertion(new[] { new XsdExpectation(new[] { "full-xpath-in-CTA", "1.1" }, "valid"), new XsdExpectation(Array.Empty<string>(), "invalid") });

        // Act and Assert
        Assert.Multiple(() =>
        {
            Assert.That(versioned.ExpectedFor(RunProfile.Xsd("xsd10")), Is.EqualTo("invalid"));
            Assert.That(versioned.ExpectedFor(RunProfile.Xsd("xsd11")), Is.EqualTo("valid"));
            Assert.That(withDefault.ExpectedFor(RunProfile.Xsd("xsd11")), Is.EqualTo("valid"), "every token of an expected element must hold");
            Assert.That(withDefault.ExpectedFor(RunProfile.Xsd("xsd10")), Is.EqualTo("invalid"), "the unversioned expectation is the fallback");
            Assert.That(new XsdValidityAssertion(new[] { new XsdExpectation(new[] { "1.1" }, "valid") }).ExpectedFor(RunProfile.Xsd("xsd10")), Is.Null);
        });
    }

    [TestCase("valid", true, true)]
    [TestCase("valid", false, false)]
    [TestCase("invalid", false, true)]
    [TestCase("invalid", true, false)]
    [TestCase("indeterminate", true, true)]
    [TestCase("indeterminate", false, true)]
    public void XsdEngine_ComparesTheOutcomeWithTheExpectation(string expected, bool actualValid, bool passes)
    {
        // Arrange
        LoadedCatalog loaded = XsdCatalogReader.Load(WriteXsdSuite());
        ConformanceTestCase testCase = loaded.TestCases[0];
        RunProfile profile = RunProfile.Xsd("xsd11");
        var assertion = new XsdValidityAssertion(new[] { new XsdExpectation(Array.Empty<string>(), expected) });

        // Act
        string? failure = new XsdEngine().Check(assertion, EngineResult.Success(new XsdOutcome(profile, actualValid)), testCase);

        // Assert
        Assert.That(failure is null, Is.EqualTo(passes), failure);
    }

    [Test]
    public void XsdEngine_ReportsMissingFilesAndAnInstanceOfAnInvalidSchemaAsInvalid()
    {
        // Arrange
        LoadedCatalog loaded = XsdCatalogReader.Load(WriteXsdSuite());
        var engine = new XsdEngine();
        RunProfile profile = RunProfile.Xsd("xsd11");

        // Act
        EngineResult withFiles = engine.Execute(loaded.TestCases.Single(t => t.IdFor("x").EndsWith("Same-alpha/g1/i", StringComparison.Ordinal)), profile, CancellationToken.None);
        EngineResult missing = engine.Execute(loaded.TestCases.Single(t => t.IdFor("x").EndsWith("Same-alpha/g3/i", StringComparison.Ordinal)), profile, CancellationToken.None);

        // Assert
        Assert.Multiple(() =>
        {
            // The suite's schema document is "<schema/>", which is not a schema in the XSD namespace, so no instance is valid against it.
            Assert.That(withFiles.Kind, Is.EqualTo(EngineResultKind.Value));
            Assert.That(((XsdOutcome)withFiles.Value!).Valid, Is.False);
            Assert.That(missing.Kind, Is.EqualTo(EngineResultKind.Error));
            Assert.That(missing.Message, Does.Contain("missing.xml"));
        });
    }

    [Test]
    public void AssertionEvaluator_NotOverError()
    {
        var notError = new CompositeAssertion(CompositeKind.Not, new Assertion[] { new ErrorAssertion("FOAR0001") });
        EngineResult error = EngineResult.Error("FOAR0001", "division by zero");

        string? failure = AssertionEvaluator.Evaluate(notError, error, new ErrorEngine("FOAR0001"), null!);

        Assert.That(failure, Is.Not.Null);
    }

    private sealed class ErrorEngine : ITestEngine
    {
        private readonly string _code;

        public ErrorEngine(string code) => _code = code;

        public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken) =>
            EngineResult.Error(_code, "test error");

        public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase) => "unchecked";
    }
}
