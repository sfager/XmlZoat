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
        return file is null ? element.Value : ReadFile(System.IO.Path.Combine(baseDirectory, file));
    }

    /// <summary>Reads a file as text in the encoding its XML declaration names (UTF-8 when it names none), so a result file in ISO-8859-1 is not read as mangled UTF-8.</summary>
    private static string ReadFile(string path)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(path);
        string head = System.Text.Encoding.ASCII.GetString(bytes, 0, System.Math.Min(bytes.Length, 200));
        System.Text.RegularExpressions.Match declaration = System.Text.RegularExpressions.Regex.Match(head, @"^\s*<\?xml[^>]*\sencoding\s*=\s*[""']([A-Za-z0-9._\-]+)[""']");
        if (declaration.Success)
        {
            try
            {
                return System.Text.Encoding.GetEncoding(declaration.Groups[1].Value).GetString(bytes);
            }
            catch (System.ArgumentException)
            {
                // An encoding this platform does not know is read as UTF-8, as before.
            }
        }

        return System.IO.File.ReadAllText(path);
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
        if (element.Attribute("file") is not null)
        {
            // The newline a file ends with is not part of the expected result.
            ExpectedXml = ExpectedXml.TrimEnd((char)13, (char)10);
        }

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

/// <summary>One <c>expected</c> element of an XSD suite test: a validity outcome that holds when the run supports every token of <see cref="Tokens"/> (none: always).</summary>
public sealed class XsdExpectation
{
    public XsdExpectation(IReadOnlyList<string> tokens, string validity)
    {
        Tokens = tokens;
        Validity = validity;
    }

    /// <summary>The <c>version</c> tokens, all of which the run must support (the suite's rule for <c>expected</c>, unlike elsewhere).</summary>
    public IReadOnlyList<string> Tokens { get; }

    /// <summary><c>valid</c>, <c>invalid</c> or <c>indeterminate</c> (the outcome is implementation-defined, so either is accepted).</summary>
    public string Validity { get; }
}

/// <summary>
/// The XSD suite's expected outcome: for a schema test whether the schema documents form a valid schema, for an instance test whether
/// the instance is valid against it. The outcome can depend on the version, so the alternatives are kept and one is chosen per run.
/// </summary>
public sealed class XsdValidityAssertion : Assertion
{
    public XsdValidityAssertion(IReadOnlyList<XsdExpectation> alternatives) => Alternatives = alternatives;

    public IReadOnlyList<XsdExpectation> Alternatives { get; }

    /// <summary>
    /// The outcome for <paramref name="profile"/>: the first alternative whose tokens the run supports, else the one with no tokens.
    /// <see langword="null"/> if neither exists.
    /// </summary>
    public string? ExpectedFor(RunProfile profile)
    {
        foreach (XsdExpectation e in Alternatives)
        {
            if (e.Tokens.Count > 0 && e.Tokens.All(t => profile.Accepts("xsd-version", t)))
            {
                return e.Validity;
            }
        }

        return Alternatives.FirstOrDefault(e => e.Tokens.Count == 0)?.Validity;
    }

    public override string ToString() => string.Join(", ", Alternatives.Select(a => (a.Tokens.Count == 0 ? string.Empty : string.Join(" ", a.Tokens) + ":") + a.Validity));
}
