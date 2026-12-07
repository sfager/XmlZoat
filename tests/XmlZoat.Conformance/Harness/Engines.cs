using System;
using System.Linq;
using System.Threading;

namespace XmlZoat.Conformance.Harness;

/// <summary>What happened when an engine ran a test case.</summary>
public sealed class EngineResult
{
    private EngineResult(EngineResultKind kind, string? errorCode, string? message, object? value)
    {
        Kind = kind;
        ErrorCode = errorCode;
        Message = message;
        Value = value;
    }

    public EngineResultKind Kind { get; }

    /// <summary>For <see cref="EngineResultKind.Error"/>, the local part of the error QName (for example <c>XPTY0004</c>).</summary>
    public string? ErrorCode { get; }

    public string? Message { get; }

    /// <summary>For <see cref="EngineResultKind.Value"/>, the engine-specific result that <see cref="ITestEngine.Check"/> inspects.</summary>
    public object? Value { get; }

    public static EngineResult Success(object? value) => new(EngineResultKind.Value, null, null, value);

    public static EngineResult Error(string code, string message) => new(EngineResultKind.Error, code, message, null);

    public static EngineResult NotImplemented(string message) => new(EngineResultKind.NotImplemented, null, message, null);
}

public enum EngineResultKind
{
    Value,
    Error,
    NotImplemented,
}

/// <summary>
/// Adapts XmlZoat to one suite run: executes a test case and checks value assertions against its
/// result. Each phase replaces the <see cref="UnimplementedEngine"/> for its language with a real adapter.
/// </summary>
public interface ITestEngine
{
    /// <summary>Runs the test case.</summary>
    EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken);

    /// <summary>
    /// Checks a leaf assertion that needs the engine (anything except <c>error</c>) against a
    /// successful result. Returns <see langword="null"/> if it holds, otherwise why not.
    /// </summary>
    string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase);
}

/// <summary>Stands in for a language that has not been built yet: every test fails and says which phase delivers it.</summary>
public sealed class UnimplementedEngine : ITestEngine
{
    private readonly string _message;

    public UnimplementedEngine(string message) => _message = message;

    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken) =>
        EngineResult.NotImplemented(_message);

    public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase) => _message;
}

/// <summary>Evaluates an expected-result assertion tree against an engine result.</summary>
public static class AssertionEvaluator
{
    /// <summary>Returns <see langword="null"/> if the result satisfies the assertion, otherwise why not.</summary>
    public static string? Evaluate(Assertion assertion, EngineResult result, ITestEngine engine, ConformanceTestCase testCase)
    {
        if (result.Kind == EngineResultKind.NotImplemented)
        {
            return "Not implemented: " + result.Message;
        }

        switch (assertion)
        {
            case CompositeAssertion composite:
                return EvaluateComposite(composite, result, engine, testCase);

            case ErrorAssertion error:
                if (result.Kind != EngineResultKind.Error)
                {
                    return "Expected error " + error.Code + " but the test succeeded.";
                }

                return error.Code == "*" || string.Equals(error.Code, result.ErrorCode, StringComparison.Ordinal)
                    ? null
                    : "Expected error " + error.Code + " but got " + result.ErrorCode + ": " + result.Message;

            default:
                if (result.Kind == EngineResultKind.Error)
                {
                    return "Unexpected error " + result.ErrorCode + ": " + result.Message;
                }

                return engine.Check(assertion, result, testCase);
        }
    }

    private static string? EvaluateComposite(CompositeAssertion composite, EngineResult result, ITestEngine engine, ConformanceTestCase testCase)
    {
        switch (composite.Kind)
        {
            case CompositeKind.AllOf:
                foreach (Assertion child in composite.Children)
                {
                    string? failure = Evaluate(child, result, engine, testCase);
                    if (failure is not null)
                    {
                        return failure;
                    }
                }

                return null;

            case CompositeKind.AnyOf:
                string?[] failures = composite.Children.Select(c => Evaluate(c, result, engine, testCase)).ToArray();
                return failures.Any(f => f is null) ? null : "None of the alternatives held: " + string.Join(" | ", failures);

            default:
                string? inner = composite.Children.Count == 1
                    ? Evaluate(composite.Children[0], result, engine, testCase)
                    : EvaluateComposite(new CompositeAssertion(CompositeKind.AllOf, composite.Children), result, engine, testCase);
                return inner is null ? "The negated assertion held." : null;
        }
    }
}
