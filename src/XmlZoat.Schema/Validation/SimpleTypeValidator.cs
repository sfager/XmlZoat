using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Regex;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Validation;

/// <summary>Whether a value is valid, invalid, or beyond what this slice models.</summary>
internal enum ValidationOutcome
{
    Valid,
    Invalid,

    /// <summary>The validator does not model a constraint the value meets (for example enumeration of QNames).</summary>
    Unknown,
}

/// <summary>The result of validating a lexical value against a simple type.</summary>
internal readonly struct ValidationResult
{
    public ValidationResult(ValidationOutcome outcome, string? message = null, AtomicValue? value = null, IReadOnlyList<AtomicValue>? items = null, SimpleTypeDefinition? member = null)
    {
        Outcome = outcome;
        Message = message;
        Value = value;
        Items = items;
        Member = member;
    }

    /// <summary>For a value of a union type, the member type the value was valid against (the innermost one, when a member is itself a union); otherwise null.</summary>
    public SimpleTypeDefinition? Member { get; }

    public ValidationOutcome Outcome { get; }

    public string? Message { get; }

    /// <summary>For an atomic type, the typed value.</summary>
    public AtomicValue? Value { get; }

    /// <summary>For a list type whose items all have a typed value, those values in order (an empty list has none); otherwise null.</summary>
    public IReadOnlyList<AtomicValue>? Items { get; }

    public static ValidationResult Invalid(string message) => new(ValidationOutcome.Invalid, message);
}

/// <summary>
/// Validates a lexical value against a simple type: whitespace normalisation, the lexical mapping of the
/// built-in ancestor, then the constraining facets of every derivation step (XSD 1.1 Part 2 §3 and §4.3;
/// Part 1 §3.16.4 "string valid").
/// </summary>
internal sealed class SimpleTypeValidator
{
    private readonly XsdVersion _version;

    public SimpleTypeValidator(XsdVersion version)
    {
        _version = version;
    }

    /// <summary>
    /// The unparsed entities the instance document declares. When it is set, an <c>xs:ENTITY</c> value must name one of them (XSD 1.1 Part 2 §3.3.11
    /// "ENTITY"; saxon id017 to id021). It is left null where no instance is being validated, so a default in a schema is not checked against any document.
    /// </summary>
    public ICollection<string>? UnparsedEntities { get; set; }

    /// <summary>Validates <paramref name="text"/>; <paramref name="namespaces"/> resolves prefixes for QName values.</summary>
    public ValidationResult Validate(SimpleTypeDefinition type, string text, INamespaceResolver? namespaces)
    {
        switch (type.Variety)
        {
            case TypeVariety.AnySimple:
                return new ValidationResult(ValidationOutcome.Valid);
            case TypeVariety.List:
                return ValidateList(type, text, namespaces);
            case TypeVariety.Union:
                return ValidateUnion(type, text, namespaces);
            default:
                return ValidateAtomic(type, text, namespaces);
        }
    }

    /// <summary>Whether two lexical values denote the same value of <paramref name="type"/> (used for fixed values).</summary>
    public bool AreEqual(SimpleTypeDefinition type, string a, string b, INamespaceResolver? namespaces)
    {
        ValidationResult ra = Validate(type, a, namespaces);
        ValidationResult rb = Validate(type, b, namespaces);
        if (ra.Value is not null && rb.Value is not null)
        {
            return SameValue(ra.Value, rb.Value);
        }

        WhitespaceFacet ws = type.Variety == TypeVariety.List ? WhitespaceFacet.Collapse : EffectiveWhitespace(type);
        return string.Equals(Whitespace.Normalize(a, ws), Whitespace.Normalize(b, ws), StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether two field values of an identity constraint are the same value: of types with the same primitive, and equal there
    /// (XSD 1.1 Part 1 §3.11.4 "Key-sequences"). Values of different primitive types are never equal.
    /// </summary>
    public bool AreKeyValuesEqual(SimpleTypeDefinition typeA, string a, INamespaceResolver? namespacesA, SimpleTypeDefinition typeB, string b, INamespaceResolver? namespacesB)
    {
        if (_version == XsdVersion.Xsd11 && typeA.Variety != typeB.Variety)
        {
            // In XSD 1.1 a list of one item is equal to that item (Part 2 §2.2.3 "Equality").
            if (typeA.Variety == TypeVariety.List && typeB.Variety == TypeVariety.Atomic && typeA.ItemType is { } itemA && SingleToken(a) is { } tokenA)
            {
                return AreKeyValuesEqual(itemA, tokenA, namespacesA, typeB, b, namespacesB);
            }

            if (typeB.Variety == TypeVariety.List && typeA.Variety == TypeVariety.Atomic && typeB.ItemType is { } itemB && SingleToken(b) is { } tokenB)
            {
                return AreKeyValuesEqual(typeA, a, namespacesA, itemB, tokenB, namespacesB);
            }
        }

        if (typeA.Primitive?.BuiltIn?.Code is TypeCodes.QName or TypeCodes.Notation && ReferenceEquals(typeA.Primitive, typeB.Primitive))
        {
            return ExpandedQName(Whitespace.Normalize(a, WhitespaceFacet.Collapse), namespacesA) is { } ea && ExpandedQName(Whitespace.Normalize(b, WhitespaceFacet.Collapse), namespacesB) == ea;
        }

        if (ReferenceEquals(typeA, typeB) && typeA.Variety != TypeVariety.Atomic)
        {
            return AreEqual(typeA, a, b, namespacesA);
        }

        if (typeA.Variety != typeB.Variety || typeA.Variety != TypeVariety.Atomic || !ReferenceEquals(typeA.Primitive, typeB.Primitive))
        {
            return false;
        }

        ValidationResult ra = Validate(typeA, a, namespacesA);
        ValidationResult rb = Validate(typeB, b, namespacesB);
        if (ra.Value is not null && rb.Value is not null)
        {
            // A date or time with a time zone and one without are never equal: the two are not comparable in the value space (saxon zone206).
            if (typeA.Primitive?.BuiltIn?.Code is TypeCodes.DateTime or TypeCodes.Time or TypeCodes.Date or TypeCodes.GYearMonth or TypeCodes.GYear or TypeCodes.GMonthDay or TypeCodes.GDay or TypeCodes.GMonth
                && HasTimeZone(a) != HasTimeZone(b))
            {
                return false;
            }

            return SameValue(ra.Value, rb.Value);
        }

        return string.Equals(Whitespace.Normalize(a, EffectiveWhitespace(typeA)), Whitespace.Normalize(b, EffectiveWhitespace(typeB)), StringComparison.Ordinal);
    }

    private static bool HasTimeZone(string lexical)
    {
        string s = lexical.Trim();
        int n = s.Length;
        return (n > 0 && s[n - 1] == 'Z') || (n >= 6 && (s[n - 6] == '+' || s[n - 6] == '-') && s[n - 3] == ':' && char.IsDigit(s[n - 5]) && char.IsDigit(s[n - 4]) && char.IsDigit(s[n - 2]) && char.IsDigit(s[n - 1]));
    }

    private static string? SingleToken(string list)
    {
        string[] items = list.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        return items.Length == 1 ? items[0] : null;
    }

    private static bool SameNames(string?[] a, string?[] b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] is null || a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string? ExpandedQName(string qname, INamespaceResolver? namespaces)
    {
        int colon = qname.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : qname.Substring(0, colon);
        string local = colon < 0 ? qname : qname.Substring(colon + 1);
        string? ns = namespaces?.LookupNamespace(prefix);
        return ns is null && prefix.Length > 0 ? null : "{" + ns + "}" + local;
    }

    private static WhitespaceFacet EffectiveWhitespace(SimpleTypeDefinition type)
    {
        for (SimpleTypeDefinition? t = type; t is not null; t = t.BaseType)
        {
            if (t.Facets.WhiteSpace is { } ws)
            {
                return ws;
            }
        }

        return WhitespaceFacet.Preserve;
    }

    private ValidationResult ValidateAtomic(SimpleTypeDefinition type, string text, INamespaceResolver? namespaces)
    {
        string s = Whitespace.Normalize(text, EffectiveWhitespace(type));
        if (type.NearestBuiltIn?.BuiltIn is not AtomicType builtIn)
        {
            return new ValidationResult(ValidationOutcome.Unknown, "No built-in ancestor.");
        }

        if (builtIn.Code == TypeCodes.AnyAtomicType)
        {
            // xs:anyAtomicType allows any text; its value is untyped (saxon simple050).
            return new ValidationResult(ValidationOutcome.Valid, null, StringValue.Untyped(s));
        }

        int primitive = type.Primitive?.BuiltIn?.Code ?? builtIn.Code;
        bool isQName = primitive is TypeCodes.QName or TypeCodes.Notation;
        AtomicType target = primitive == TypeCodes.Notation ? BuiltInTypes.QName : builtIn;
        AtomicValue? value = null;
        string? qnameError = isQName ? CheckQName(s, namespaces) : null;
        if (qnameError is not null)
        {
            return ValidationResult.Invalid("'" + text + "' is not a valid " + type.DisplayName + ": " + qnameError);
        }

        if (!isQName && !AtomicCaster.TryCastString(s, target, fromUntyped: true, new CastContext(_version, namespaces), out value, out CastFailure failure))
        {
            return ValidationResult.Invalid("'" + text + "' is not a valid " + type.DisplayName + ": " + failure.Message);
        }

        if (primitive == TypeCodes.AnyURI && _version == XsdVersion.Xsd10 && !Xsd10AnyUri.IsValid(s))
        {
            return ValidationResult.Invalid("'" + text + "' is not a valid " + type.DisplayName + ": it is not a URI reference.");
        }

        if (UnparsedEntities is not null && builtIn.Code == TypeCodes.ENTITY && !UnparsedEntities.Contains(s))
        {
            return ValidationResult.Invalid("'" + text + "' is not the name of an unparsed entity declared in the document.");
        }

        var unknown = false;
        for (SimpleTypeDefinition? step = type; step is not null && !step.IsBuiltIn; step = step.BaseType)
        {
            string? error = CheckStep(step.Facets, s, value, primitive, isQName, target, namespaces, ref unknown);
            error ??= CheckAssertions(step.Facets, value is null ? null : new Item[] { value }, ref unknown);
            if (error is not null)
            {
                return ValidationResult.Invalid(error);
            }
        }

        if (isQName && value is null)
        {
            // The value of a QName or NOTATION is its expanded name, which needs the namespaces in scope where the text was written.
            int colon = s.IndexOf(':');
            string prefix = colon < 0 ? string.Empty : s.Substring(0, colon);
            string? uri = namespaces?.LookupNamespace(prefix) ?? (prefix.Length == 0 ? string.Empty : null);
            if (uri is not null)
            {
                value = new QNameValue(prefix, NamePool.Shared.Allocate(uri, colon < 0 ? s : s.Substring(colon + 1)), builtIn);
            }
        }

        return new ValidationResult(unknown ? ValidationOutcome.Unknown : ValidationOutcome.Valid, null, value);
    }

    private string? CheckStep(FacetSet f, string s, AtomicValue? value, int primitive, bool isQName, AtomicType target, INamespaceResolver? namespaces, ref bool unknown)
    {
        if (!isQName && (f.Length is not null || f.MinLength is not null || f.MaxLength is not null))
        {
            BigInteger length = LengthOf(s, primitive);
            if (f.Length is { } l && length != l)
            {
                return "Length " + length + " differs from the length facet " + l + ".";
            }

            if (f.MinLength is { } mn && length < mn)
            {
                return "Length " + length + " is below minLength " + mn + ".";
            }

            if (f.MaxLength is { } mx && length > mx)
            {
                return "Length " + length + " is above maxLength " + mx + ".";
            }
        }

        string? patternError = CheckPatterns(f, s);
        if (patternError is not null)
        {
            return patternError;
        }

        if (f.Enumeration.Count > 0)
        {
            if (isQName)
            {
                string? actual = ExpandedQName(s, namespaces);
                if (f.EnumerationQNames.Count != f.Enumeration.Count)
                {
                    unknown = true;
                }
                else if (actual is null || !f.EnumerationQNames.Exists(q => q.Length == 1 && q[0] == actual))
                {
                    return "'" + s + "' is not one of the enumerated values.";
                }
            }
            else if (!InEnumeration(f.Enumeration, value!, target, namespaces))
            {
                return "'" + s + "' is not one of the enumerated values.";
            }
        }

        if (f.MinInclusive is not null && !Satisfies(value!, f.MinInclusive, c => c >= 0))
        {
            return "'" + s + "' is below minInclusive.";
        }

        if (f.MinExclusive is not null && !Satisfies(value!, f.MinExclusive, c => c > 0))
        {
            return "'" + s + "' is not above minExclusive.";
        }

        if (f.MaxInclusive is not null && !Satisfies(value!, f.MaxInclusive, c => c <= 0))
        {
            return "'" + s + "' is above maxInclusive.";
        }

        if (f.MaxExclusive is not null && !Satisfies(value!, f.MaxExclusive, c => c < 0))
        {
            return "'" + s + "' is not below maxExclusive.";
        }

        if ((f.TotalDigits is not null || f.FractionDigits is not null) && primitive == TypeCodes.Decimal)
        {
            CountDigits(s, out int total, out int fraction);
            if (f.TotalDigits is { } td && total > td)
            {
                return "'" + s + "' has more than " + td + " digits.";
            }

            if (f.FractionDigits is { } fd && fraction > fd)
            {
                return "'" + s + "' has more than " + fd + " fraction digits.";
            }
        }

        if (f.ExplicitTimezone is { } tz)
        {
            bool has = HasTimezone(s);
            if ((tz == "required" && !has) || (tz == "prohibited" && has))
            {
                return "'" + s + "' violates explicitTimezone=" + tz + ".";
            }
        }

        return null;
    }

    /// <summary>The lexical rule for xs:QName and xs:NOTATION: an NCName, optionally prefixed by an in-scope prefix. F&amp;O does not allow casting untyped text to xs:QName, so this is not a cast.</summary>
    private static string? CheckQName(string s, INamespaceResolver? namespaces)
    {
        int colon = s.IndexOf(':');
        string local = colon < 0 ? s : s.Substring(colon + 1);
        if (!IsNCName(local) || (colon >= 0 && !IsNCName(s.Substring(0, colon))))
        {
            return "not a QName.";
        }

        if (colon >= 0 && namespaces?.LookupNamespace(s.Substring(0, colon)) is null)
        {
            return "the prefix is not bound.";
        }

        return null;
    }

    private static bool IsNCName(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        try
        {
            System.Xml.XmlConvert.VerifyNCName(value);
            return true;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    private string? CheckPatterns(FacetSet f, string s)
    {
        if (f.Patterns.Count == 0)
        {
            return null;
        }

        foreach (string pattern in f.Patterns)
        {
            Match m = XsdRegex.GetSchema(pattern, _version != XsdVersion.Xsd10).Regex.Match(s);
            if (m.Success && m.Length == s.Length)
            {
                return null;
            }
        }

        return "'" + s + "' does not match the pattern facet.";
    }

    private static bool Satisfies(AtomicValue value, AtomicValue bound, Func<int, bool> test)
    {
        try
        {
            return XsdOrdering.Compare(value, bound) is { } c && test(c);
        }
        catch (XmlZoatException)
        {
            return false;
        }
    }

    private bool InEnumeration(List<string> literals, AtomicValue value, AtomicType target, INamespaceResolver? namespaces)
    {
        foreach (string literal in literals)
        {
            string normalized = Whitespace.Normalize(literal, target.Whitespace);
            if (AtomicCaster.TryCastString(normalized, target, fromUntyped: true, new CastContext(_version, namespaces), out AtomicValue? parsed, out _) && SameValue(value, parsed!))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameValue(AtomicValue a, AtomicValue b)
    {
        try
        {
            if (ValueComparer.Compare(a, ComparisonOperator.Eq, b, ComparisonContext.Default))
            {
                return true;
            }
        }
        catch (XmlZoatException)
        {
            return false;
        }

        // NaN is the same value as NaN in the XSD value space.
        return a.ToString() == "NaN" && b.ToString() == "NaN";
    }

    private static BigInteger LengthOf(string s, int primitive)
    {
        switch (primitive)
        {
            case TypeCodes.HexBinary:
                return s.Length / 2;
            case TypeCodes.Base64Binary:
                int digits = 0;
                int padding = 0;
                foreach (char c in s)
                {
                    if (c == '=')
                    {
                        padding++;
                    }
                    else if (!char.IsWhiteSpace(c))
                    {
                        digits++;
                    }
                }

                return ((digits + padding) / 4 * 3) - padding;
            default:
                int count = 0;
                for (int i = 0; i < s.Length; i++)
                {
                    if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    {
                        i++;
                    }

                    count++;
                }

                return count;
        }
    }

    private static void CountDigits(string s, out int total, out int fraction)
    {
        string t = s.TrimStart('+', '-');
        int dot = t.IndexOf('.');
        string whole = dot < 0 ? t : t.Substring(0, dot);
        string frac = dot < 0 ? string.Empty : t.Substring(dot + 1).TrimEnd('0');
        whole = whole.TrimStart('0');
        fraction = frac.Length;
        total = whole.Length + frac.Length;
        if (total == 0)
        {
            total = 1;
        }
    }

    private static bool HasTimezone(string s) =>
        s.EndsWith("Z", StringComparison.Ordinal) || Regex.IsMatch(s, @"[+-][0-9]{2}:[0-9]{2}$", RegexOptions.CultureInvariant);

    private ValidationResult ValidateList(SimpleTypeDefinition type, string text, INamespaceResolver? namespaces)
    {
        string s = Whitespace.Normalize(text, WhitespaceFacet.Collapse);
        string[] items = s.Length == 0 ? Array.Empty<string>() : s.Split(' ');
        SimpleTypeDefinition item = type.ItemType!;
        var values = new List<AtomicValue?>();
        var unknown = false;
        foreach (string token in items)
        {
            ValidationResult r = Validate(item, token, namespaces);
            if (r.Outcome == ValidationOutcome.Invalid)
            {
                return ValidationResult.Invalid("List item '" + token + "': " + r.Message);
            }

            unknown |= r.Outcome == ValidationOutcome.Unknown;
            values.Add(r.Value);
        }

        for (SimpleTypeDefinition? step = type; step is not null && step.Variety == TypeVariety.List; step = step.BaseType)
        {
            FacetSet f = step.Facets;
            if (f.Length is { } l && items.Length != l)
            {
                return ValidationResult.Invalid("The list has " + items.Length + " items, not " + l + ".");
            }

            if (f.MinLength is { } mn && items.Length < mn)
            {
                return ValidationResult.Invalid("The list has fewer than " + mn + " items.");
            }

            if (f.MaxLength is { } mx && items.Length > mx)
            {
                return ValidationResult.Invalid("The list has more than " + mx + " items.");
            }

            string? patternError = CheckPatterns(f, s);
            if (patternError is not null)
            {
                return ValidationResult.Invalid(patternError);
            }

            if (f.Enumeration.Count > 0 && values.Exists(v => v is null) && items.Length > 0)
            {
                // Items without a typed value are QNames and NOTATIONs, which are compared by expanded name.
                if (f.EnumerationQNames.Count != f.Enumeration.Count)
                {
                    unknown = true;
                }
                else
                {
                    var actual = new string?[items.Length];
                    for (int i = 0; i < items.Length; i++)
                    {
                        actual[i] = ExpandedQName(items[i], namespaces);
                    }

                    bool listed = f.EnumerationQNames.Exists(q => q.Length == actual.Length && SameNames(q, actual));
                    if (!listed)
                    {
                        return ValidationResult.Invalid("The list is not one of the enumerated values.");
                    }
                }
            }
            else if (f.Enumeration.Count > 0)
            {
                bool any = false;
                foreach (string literal in f.Enumeration)
                {
                    string[] lit = Whitespace.Normalize(literal, WhitespaceFacet.Collapse).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lit.Length == items.Length && SameItems(item, lit, values, namespaces))
                    {
                        any = true;
                        break;
                    }
                }

                if (!any)
                {
                    return ValidationResult.Invalid("The list is not one of the enumerated values.");
                }
            }

            if (f.AssertionTests.Count > 0)
            {
                string? assertionError = values.Exists(v => v is null)
                    ? CheckAssertions(f, null, ref unknown)
                    : CheckAssertions(f, values.ConvertAll(v => (Item)v!).ToArray(), ref unknown);
                if (assertionError is not null)
                {
                    return ValidationResult.Invalid(assertionError);
                }
            }
        }

        List<AtomicValue>? typed = values.Exists(v => v is null) ? null : values.ConvertAll(v => v!);
        return new ValidationResult(unknown ? ValidationOutcome.Unknown : ValidationOutcome.Valid, null, null, typed);
    }


    private bool SameItems(SimpleTypeDefinition item, string[] literal, List<AtomicValue?> values, INamespaceResolver? namespaces)
    {
        for (int i = 0; i < literal.Length; i++)
        {
            ValidationResult r = Validate(item, literal[i], namespaces);
            if (r.Outcome == ValidationOutcome.Invalid || r.Value is null || values[i] is null || !SameValue(values[i]!, r.Value))
            {
                return false;
            }
        }

        return true;
    }

    private ValidationResult ValidateUnion(SimpleTypeDefinition type, string text, INamespaceResolver? namespaces)
    {
        ValidationResult chosen = default;
        SimpleTypeDefinition? member = null;
        var unknown = false;
        foreach (SimpleTypeDefinition m in type.MemberTypes)
        {
            ValidationResult r = Validate(m, text, namespaces);
            if (r.Outcome == ValidationOutcome.Valid)
            {
                chosen = r;
                member = m;
                break;
            }

            unknown |= r.Outcome == ValidationOutcome.Unknown;
        }

        if (member is null)
        {
            return unknown ? new ValidationResult(ValidationOutcome.Unknown) : ValidationResult.Invalid("'" + text + "' matches no member type of the union.");
        }

        for (SimpleTypeDefinition? step = type; step is not null && step.Variety == TypeVariety.Union; step = step.BaseType)
        {
            FacetSet f = step.Facets;
            string? patternError = CheckPatterns(f, Whitespace.Normalize(text, member.Variety == TypeVariety.List ? WhitespaceFacet.Collapse : EffectiveWhitespace(member)));
            if (patternError is not null)
            {
                return ValidationResult.Invalid(patternError);
            }

            if (f.Enumeration.Count > 0)
            {
                bool any = false;
                foreach (string literal in f.Enumeration)
                {
                    ValidationResult lr = Validate(member, literal, namespaces);
                    if (lr.Outcome == ValidationOutcome.Valid && lr.Value is not null && chosen.Value is not null && SameValue(chosen.Value, lr.Value))
                    {
                        any = true;
                        break;
                    }
                }

                if (!any)
                {
                    return ValidationResult.Invalid("'" + text + "' is not one of the enumerated values.");
                }
            }

            if (f.AssertionTests.Count > 0)
            {
                bool assertionUnknown = false;
                string? assertionError = CheckAssertions(f, chosen.Value is null ? null : new Item[] { chosen.Value }, ref assertionUnknown);
                if (assertionError is not null)
                {
                    return ValidationResult.Invalid(assertionError);
                }

                if (assertionUnknown)
                {
                    return new ValidationResult(ValidationOutcome.Unknown, null, chosen.Value);
                }
            }
        }

        return chosen.Member is null ? new ValidationResult(chosen.Outcome, chosen.Message, chosen.Value, chosen.Items, member) : chosen;
    }

    /// <summary>Evaluates the <c>xs:assertion</c> facets of one step with <c>$value</c> bound (XSD 1.1 Part 2 §4.3.13); a null value or an engine gap leaves the result unknown.</summary>
    private static string? CheckAssertions(FacetSet f, Item[]? value, ref bool unknown)
    {
        foreach (SchemaXPath test in f.AssertionTests)
        {
            if (value is null)
            {
                unknown = true;
                return null;
            }

            bool holds = test.Test(null, value, out bool gap);
            if (gap)
            {
                unknown = true;
            }
            else if (!holds)
            {
                return "The assertion failed.";
            }
        }

        return null;
    }
}
