using System;
using System.Collections.Generic;
using NetMatch = System.Text.RegularExpressions.Match;
using NetRegexTimeout = System.Text.RegularExpressions.RegexMatchTimeoutException;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Regex;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// <c>xsl:analyze-string</c> (XSLT 2.0 §15.1): splits the input into the substrings the regular expression matches and the ones between,
/// and evaluates the content of <c>xsl:matching-substring</c> or <c>xsl:non-matching-substring</c> for each, with the substring as the context item.
/// </summary>
internal sealed class AnalyzeStringExpression : Expression
{
    private readonly Expression _select;
    private readonly Expression _regex;
    private readonly Expression? _flags;
    private readonly Expression? _matching;
    private readonly Expression? _nonMatching;

    public AnalyzeStringExpression(Expression select, Expression regex, Expression? flags, Expression? matching, Expression? nonMatching)
    {
        _select = select;
        _regex = regex;
        _flags = flags;
        _matching = matching;
        _nonMatching = nonMatching;
    }

    public override Expression[] Children
    {
        get
        {
            var children = new List<Expression> { _select };
            if (_matching is not null)
            {
                children.Add(_matching);
            }

            if (_nonMatching is not null)
            {
                children.Add(_nonMatching);
            }

            return children.ToArray();
        }
    }

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        string input = InputString(context);
        string pattern = _regex.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        string flags = _flags?.EvaluateItem(context)?.GetStringValue() ?? string.Empty;
        XsdRegex regex = Compile(pattern, flags);
        if (input.Length == 0)
        {
            return SequenceIterator.Of(Array.Empty<Item>());
        }

        var parts = new List<KeyValuePair<string, string[]?>>();
        try
        {
            int last = 0;
            for (NetMatch m = regex.Regex.Match(input); m.Success; m = m.NextMatch())
            {
                if (m.Index > last)
                {
                    parts.Add(new KeyValuePair<string, string[]?>(input.Substring(last, m.Index - last), null));
                }

                var groups = new string[regex.GroupCount + 1];
                for (int g = 0; g < groups.Length; g++)
                {
                    groups[g] = m.Groups[g].Value;
                }

                parts.Add(new KeyValuePair<string, string[]?>(m.Value, groups));
                last = m.Index + m.Length;
            }

            if (last < input.Length)
            {
                parts.Add(new KeyValuePair<string, string[]?>(input.Substring(last), null));
            }
        }
        catch (NetRegexTimeout)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOER0000, "The regular expression took too long to match and was abandoned.");
        }

        RunState state = RunState.Of(context);
        string[]? savedCaptures = state.Captures;
        DynamicContext.SavedFocus saved = context.SaveFocus();
        var results = new List<Item>();
        try
        {
            for (int i = 0; i < parts.Count; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                string[]? groups = parts[i].Value;
                Expression? body = groups is null ? _nonMatching : _matching;
                if (body is null)
                {
                    continue;
                }

                state.Captures = groups;
                context.SetFocus(StringValue.Of(parts[i].Key), i + 1, parts.Count);
                SequenceIterator content = body.Iterate(context);
                while (content.MoveNext())
                {
                    results.Add(content.Current);
                }
            }
        }
        finally
        {
            state.Captures = savedCaptures;
            context.RestoreFocus(saved);
        }

        return SequenceIterator.Of(results.ToArray());
    }

    private string InputString(DynamicContext context)
    {
        SequenceIterator atoms = Sequences.Atomize(_select.Iterate(context));
        // The select attribute is of type xs:string, not xs:string? (XSLT 2.0 §15.1), so the empty sequence is a type error.
        if (!atoms.MoveNext() || atoms.Current is not StringValue first || atoms.MoveNext())
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The select expression of xsl:analyze-string is not a single string.");
        }

        return first.GetStringValue();
    }

    private static XsdRegex Compile(string pattern, string flags)
    {
        XsdRegex regex;
        try
        {
            regex = XsdRegex.Get(pattern, flags);
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "FORX0001")
        {
            throw XsltErrors.Error("XTDE1145", ex.Message);
        }
        catch (XmlZoatException ex) when (ex.ErrorCode.LocalName == "FORX0002")
        {
            throw XsltErrors.Error("XTDE1140", ex.Message);
        }

        try
        {
            if (regex.Regex.IsMatch(string.Empty))
            {
                throw XsltErrors.Error("XTDE1150", "The regular expression '" + pattern + "' matches a zero-length string.");
            }
        }
        catch (NetRegexTimeout)
        {
            throw ErrorCodes.CreateException(ErrorCodes.FOER0000, "The regular expression took too long to match and was abandoned.");
        }

        return regex;
    }
}

/// <summary><c>regex-group(n)</c> (XSLT 2.0 §15.2): the substring a parenthesized group captured in the current match, or the zero-length string.</summary>
internal sealed class RegexGroupExpression : Expression
{
    private readonly Expression _number;

    public RegexGroupExpression(Expression number) => _number = number;

    public override Expression[] Children => new[] { _number };

    protected override Dependencies LocalDependencies => Dependencies.NonDeterministic;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        SequenceIterator atoms = Sequences.Atomize(_number.Iterate(context));
        if (!atoms.MoveNext() || atoms.Current is not NumericValue number)
        {
            throw ErrorCodes.CreateException(ErrorCodes.XPTY0004, "The argument of regex-group() is not a number.");
        }

        double n = number.ToDouble();
        string[]? captures = RunState.Of(context).Captures;
        string result = captures is not null && n >= 0 && n < captures.Length && Math.Floor(n) == n ? captures[(int)n] : string.Empty;
        return SequenceIterator.Of(new Item[] { StringValue.Of(result) });
    }
}
