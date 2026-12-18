using System.Collections.Generic;

namespace XmlZoat.Schema.Compilation;

/// <summary>Whether a set of schema documents forms a valid schema.</summary>
internal enum SchemaCheckOutcome
{
    /// <summary>Every schema component constraint the checker knows holds, and nothing unsupported was met.</summary>
    Valid,

    /// <summary>A schema component constraint or a structural rule is violated.</summary>
    Invalid,

    /// <summary>No violation was found, but the documents use components the checker does not model yet, so validity is unknown.</summary>
    NotSupported,
}

/// <summary>The result of checking schema documents, with the constraint codes found.</summary>
internal sealed class SchemaCheckResult
{
    public SchemaCheckResult(SchemaCheckOutcome outcome, IReadOnlyList<string> errors, IReadOnlyList<string> unsupported, XmlZoat.Schema.Components.CompiledSchema? schema = null)
    {
        Outcome = outcome;
        Errors = errors;
        Unsupported = unsupported;
        Schema = schema;
    }

    public SchemaCheckOutcome Outcome { get; }

    /// <summary>The compiled schema, for a valid schema only.</summary>
    public XmlZoat.Schema.Components.CompiledSchema? Schema { get; }

    /// <summary>Each error as <c>code: message</c>.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>The constructs that stopped the checker from giving a verdict.</summary>
    public IReadOnlyList<string> Unsupported { get; }
}
