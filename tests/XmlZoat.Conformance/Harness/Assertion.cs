using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// An expected-result assertion. QT3 and the XSLT suite share the assertion vocabulary
/// (<c>assert-eq</c>, <c>error</c>, <c>any-of</c>, ...), so one model serves both.
/// </summary>
public abstract class Assertion
{
    /// <summary>The catalog element the assertion came from, for engines that interpret it directly.</summary>
    public XElement Element { get; private set; } = null!;

    /// <summary>Reads an assertion element (the child of <c>&lt;result&gt;</c>, or a nested one).</summary>
    public static Assertion Parse(XElement element, string baseDirectory)
    {
        string text = element.Value;
        Assertion assertion = element.Name.LocalName switch
        {
            "all-of" => new CompositeAssertion(CompositeKind.AllOf, Children(element, baseDirectory)),
            "any-of" => new CompositeAssertion(CompositeKind.AnyOf, Children(element, baseDirectory)),
            "not" => new CompositeAssertion(CompositeKind.Not, Children(element, baseDirectory)),
            "error" => new ErrorAssertion(Attr(element, "code") ?? "*"),
            "assert-serialization-error" => new ErrorAssertion(Attr(element, "code") ?? "*", serialization: true),
            "assert-empty" => new ValueAssertion(ValueAssertionKind.Empty, string.Empty),
            "assert-true" => new ValueAssertion(ValueAssertionKind.True, string.Empty),
            "assert-false" => new ValueAssertion(ValueAssertionKind.False, string.Empty),
            "assert-eq" => new ValueAssertion(ValueAssertionKind.Eq, text),
            "assert-deep-eq" => new ValueAssertion(ValueAssertionKind.DeepEq, text),
            "assert-permutation" => new ValueAssertion(ValueAssertionKind.Permutation, text),
            "assert-type" => new ValueAssertion(ValueAssertionKind.Type, text),
            "assert-count" => new ValueAssertion(ValueAssertionKind.Count, text),
            "assert" => new ValueAssertion(ValueAssertionKind.XPath, text),
            "assert-string-value" => new ValueAssertion(ValueAssertionKind.StringValue, text, Attr(element, "normalize-space") == "true"),
            "assert-xml" => new XmlAssertion(element, baseDirectory),
            "serialization-matches" => new ValueAssertion(ValueAssertionKind.SerializationMatches, ReadTextOrFile(element, baseDirectory)),
            "assert-serialization" => new XmlAssertion(element, baseDirectory),
            "assert-message" => new OtherAssertion("assert-message"),
            "assert-result-document" => new OtherAssertion("assert-result-document"),
            "assert-warning" => new OtherAssertion("assert-warning"),
            "assert-posture-and-sweep" => new OtherAssertion("assert-posture-and-sweep"),
            _ => new OtherAssertion(element.Name.LocalName),
        };
        assertion.Element = element;
        return assertion;
    }

    /// <summary>Reads the assertion inside a <c>&lt;result&gt;</c> element.</summary>
    public static Assertion? ParseResult(XElement? result, string baseDirectory)
    {
        XElement? first = result?.Elements().FirstOrDefault();
        return first is null ? null : Parse(first, baseDirectory);
    }

    /// <summary>Every error code the assertion would accept, or none if it accepts no error.</summary>
    public virtual IEnumerable<string> AcceptedErrorCodes() => Enumerable.Empty<string>();

    private static List<Assertion> Children(XElement element, string baseDirectory) =>
        element.Elements().Select(e => Parse(e, baseDirectory)).ToList();

    private static string? Attr(XElement e, string name) => (string?)e.Attribute(name);

    internal static string ReadTextOrFile(XElement element, string baseDirectory)
    {
        string? file = Attr(element, "file");
        return file is null ? element.Value : System.IO.File.ReadAllText(System.IO.Path.Combine(baseDirectory, file));
    }
}

public enum CompositeKind
{
    AllOf,
    AnyOf,
    Not,
}

/// <summary><c>all-of</c>, <c>any-of</c> or <c>not</c>.</summary>
public sealed class CompositeAssertion : Assertion
{
    public CompositeAssertion(CompositeKind kind, IReadOnlyList<Assertion> children)
    {
        Kind = kind;
        Children = children;
    }

    public CompositeKind Kind { get; }

    public IReadOnlyList<Assertion> Children { get; }

    public override IEnumerable<string> AcceptedErrorCodes() =>
        Kind == CompositeKind.Not ? Enumerable.Empty<string>() : Children.SelectMany(c => c.AcceptedErrorCodes());
}

/// <summary><c>error</c> or <c>assert-serialization-error</c>. A code of <c>*</c> accepts any error.</summary>
public sealed class ErrorAssertion : Assertion
{
    public ErrorAssertion(string code, bool serialization = false)
    {
        Code = code;
        Serialization = serialization;
    }

    public string Code { get; }

    public bool Serialization { get; }

    public override IEnumerable<string> AcceptedErrorCodes() => new[] { Code };
}

public enum ValueAssertionKind
{
    Empty,
    True,
    False,
    Eq,
    DeepEq,
    Permutation,
    Type,
    Count,
    XPath,
    StringValue,
    SerializationMatches,
}

/// <summary>An assertion about the result value that needs the engine to evaluate.</summary>
public sealed class ValueAssertion : Assertion
{
    public ValueAssertion(ValueAssertionKind kind, string text, bool normalizeSpace = false)
    {
        Kind = kind;
        Text = text;
        NormalizeSpace = normalizeSpace;
    }

    public ValueAssertionKind Kind { get; }

    /// <summary>The expression, value, type or pattern.</summary>
    public string Text { get; }

    public bool NormalizeSpace { get; }
}

/// <summary><c>assert-xml</c> or <c>assert-serialization</c>: the expected serialization, inline or from a file.</summary>
public sealed class XmlAssertion : Assertion
{
    public XmlAssertion(XElement element, string baseDirectory)
    {
        ExpectedXml = ReadTextOrFile(element, baseDirectory);
        IgnorePrefixes = (string?)element.Attribute("ignore-prefixes") == "true";
    }

    public string ExpectedXml { get; }

    public bool IgnorePrefixes { get; }
}

/// <summary>An assertion kind the harness does not model yet (messages, secondary results, warnings, streaming).</summary>
public sealed class OtherAssertion : Assertion
{
    public OtherAssertion(string kind) => Kind = kind;

    public string Kind { get; }

    public override string ToString() => Kind;
}

internal static class XElementExtensions
{
    public static IEnumerable<XElement> ElementsNamed(this XElement element, string localName) =>
        element.Elements().Where(e => e.Name.LocalName == localName);

    public static XElement? ElementNamed(this XElement element, string localName) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    public static bool AttributeIsFalse(this XElement element, string name) =>
        string.Equals((string?)element.Attribute(name), "false", StringComparison.Ordinal);
}

/// <summary>
/// The XInclude suite's expectation for a <c>type="success"</c> test: the document the processor should produce is the
/// file named by the test's <c>output</c> element. A missing file is a catalog error, not a pass.
/// </summary>
public sealed class XIncludeOutputAssertion : Assertion
{
    public XIncludeOutputAssertion(string? expectedFile) => ExpectedFile = expectedFile;

    /// <summary>The absolute path of the expected result document, or <see langword="null"/> if the test names none.</summary>
    public string? ExpectedFile { get; }
}
