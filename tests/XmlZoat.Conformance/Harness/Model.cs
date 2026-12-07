using System.Collections.Generic;
using System.Xml.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>A catalog dependency (<c>&lt;dependency type= value= satisfied=&gt;</c> in QT3, or a child of <c>&lt;dependencies&gt;</c> in the XSLT suite).</summary>
public sealed class Dependency
{
    public Dependency(string type, string value, bool satisfied)
    {
        Type = type;
        Value = value;
        Satisfied = satisfied;
    }

    /// <summary>The dependency type, for example <c>spec</c>, <c>feature</c> or <c>xsd-version</c>.</summary>
    public string Type { get; }

    /// <summary>The value, for example <c>XP20+ XQ10+</c>.</summary>
    public string Value { get; }

    /// <summary>
    /// <see langword="true"/> (the default) if the test needs the dependency; <see langword="false"/>
    /// if it applies only when the dependency is absent.
    /// </summary>
    public bool Satisfied { get; }

    public override string ToString() => Type + "=" + Value + (Satisfied ? string.Empty : " (unsatisfied)");
}

/// <summary>An environment declared in a catalog or test set, with the directory its relative file references resolve against.</summary>
public sealed class TestEnvironment
{
    public TestEnvironment(string? name, XElement element, string baseDirectory)
    {
        Name = name;
        Element = element;
        BaseDirectory = baseDirectory;
    }

    /// <summary>The environment name, or <see langword="null"/> for an inline environment.</summary>
    public string? Name { get; }

    /// <summary>The <c>&lt;environment&gt;</c> element.</summary>
    public XElement Element { get; }

    /// <summary>The directory that file references inside the environment are relative to.</summary>
    public string BaseDirectory { get; }
}

/// <summary>One test case from a suite catalog.</summary>
public sealed class ConformanceTestCase
{
    public ConformanceTestCase(
        string suite,
        string testSet,
        string name,
        string baseDirectory,
        XElement element,
        IReadOnlyList<Dependency> dependencies,
        TestEnvironment? environment,
        Assertion? expected)
    {
        Suite = suite;
        TestSet = testSet;
        Name = name;
        BaseDirectory = baseDirectory;
        Element = element;
        Dependencies = dependencies;
        Environment = environment;
        Expected = expected;
    }

    /// <summary>The suite key from tests/suites.json (<c>qt3</c> or <c>xslt</c>).</summary>
    public string Suite { get; }

    /// <summary>The test set name.</summary>
    public string TestSet { get; }

    /// <summary>The test case name.</summary>
    public string Name { get; }

    /// <summary>The directory of the test set file.</summary>
    public string BaseDirectory { get; }

    /// <summary>The <c>&lt;test-case&gt;</c> element, for the engine adapter.</summary>
    public XElement Element { get; }

    /// <summary>Test set and test case dependencies combined; all must hold.</summary>
    public IReadOnlyList<Dependency> Dependencies { get; }

    /// <summary>The resolved environment, if any.</summary>
    public TestEnvironment? Environment { get; }

    /// <summary>The expected result, or <see langword="null"/> if the catalog entry could not be read.</summary>
    public Assertion? Expected { get; }

    /// <summary>Returns the test identifier used in reports and expected-failures.txt: <c>suite/run/test-set/test-case</c>.</summary>
    public string IdFor(string run) => Suite + "/" + run + "/" + TestSet + "/" + Name;
}

/// <summary>A test case's outcome.</summary>
public enum TestStatus
{
    Passed,
    Failed,
    NotApplicable,
}

/// <summary>The outcome of one test case in one run.</summary>
public sealed class TestOutcome
{
    public TestOutcome(string id, TestStatus status, string? message)
    {
        Id = id;
        Status = status;
        Message = message;
    }

    public string Id { get; }

    public TestStatus Status { get; }

    /// <summary>Why the test failed or is not applicable.</summary>
    public string? Message { get; }
}
