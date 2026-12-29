using System;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

/// <summary>The standard signatures used when declaring built-in functions.</summary>
internal static class Sig
{
    public static readonly SequenceType AnyItems = SequenceType.AnyItems;
    public static readonly SequenceType ItemOpt = new(ItemType.AnyItem, true, false);
    public static readonly SequenceType AtomicOpt = new(ItemType.AnyAtomic, true, false);
    public static readonly SequenceType AtomicOne = new(ItemType.AnyAtomic, false, false);
    public static readonly SequenceType AtomicStar = new(ItemType.AnyAtomic, true, true);
    public static readonly SequenceType String = Of(BuiltInTypes.String, false, false);
    public static readonly SequenceType StringOpt = Of(BuiltInTypes.String, true, false);
    public static readonly SequenceType StringStar = Of(BuiltInTypes.String, true, true);
    public static readonly SequenceType Boolean = Of(BuiltInTypes.Boolean, false, false);
    public static readonly SequenceType BooleanOpt = Of(BuiltInTypes.Boolean, true, false);
    public static readonly SequenceType Double =Of(BuiltInTypes.Double, false, false);
    public static readonly SequenceType DoubleOpt = Of(BuiltInTypes.Double, true, false);
    public static readonly SequenceType Integer = Of(BuiltInTypes.Integer, false, false);
    public static readonly SequenceType IntegerOpt = Of(BuiltInTypes.Integer, true, false);
    public static readonly SequenceType IntegerStar = Of(BuiltInTypes.Integer, true, true);
    public static readonly SequenceType AnyUriOpt = Of(BuiltInTypes.AnyURI, true, false);
    public static readonly SequenceType QNameOpt = Of(BuiltInTypes.QName, true, false);
    public static readonly SequenceType NodeOpt = new(ItemType.AnyNode, true, false);
    public static readonly SequenceType NodeStar = new(ItemType.AnyNode, true, true);
    public static readonly SequenceType NodeOne = new(ItemType.AnyNode, false, false);
    public static readonly SequenceType NumericOpt = new(NumericItemType.Instance, true, false);
    public static readonly SequenceType NumericOne = new(NumericItemType.Instance, false, false);

    public static SequenceType Of(AtomicType type, bool zero, bool many) => new(new AtomicItemType(type), zero, many);
}

/// <summary>Declares built-in functions into a <see cref="FunctionLibrary"/>.</summary>
internal sealed class Registrar
{
    private static readonly QNameFactory Fn = new(NamespaceUris.Fn);

    private readonly FunctionLibrary _library;

    public Registrar(FunctionLibrary library) => _library = library;

    private sealed class QNameFactory
    {
        private readonly string _uri;

        public QNameFactory(string uri) => _uri = uri;

        public XdmQName Name(string local) => new(string.Empty, _uri, local);
    }

    /// <summary>Declares an <c>fn:</c> function of exactly <c>parameters.Length</c> arguments.</summary>
    public void Add(string name, SequenceType returnType, FunctionBody body, Dependencies dependencies = Dependencies.None, params SequenceType[] parameters)
    {
        _library.Register(new FunctionDefinition(
            Fn.Name(name),
            parameters.Length,
            parameters.Length,
            LanguageLevel.XPath20,
            (args, context) => new FunctionExpression(name, Convert(args, parameters, context), returnType, body, dependencies)));
    }

    /// <summary>
    /// Declares the function with <paramref name="parameter"/>, and a zero-argument form that uses the context
    /// item as its one argument (for example <c>fn:string()</c>, F&amp;O 1.0 §2.4).
    /// </summary>
    public void AddWithContextItem(string name, SequenceType returnType, FunctionBody body, SequenceType parameter, SequenceType? contextParameter = null)
    {
        Add(name, returnType, body, Dependencies.None, parameter);
        _library.Register(new FunctionDefinition(
            Fn.Name(name),
            0,
            0,
            LanguageLevel.XPath20,
            (_, context) => new FunctionExpression(name, Convert(new Expression[] { new ContextItemExpression() }, new[] { contextParameter ?? parameter }, context), returnType, body, Dependencies.None)));
    }

    /// <summary>
    /// Declares the function with all its parameters, and a form without the last parameter (a node) that uses the
    /// context item for it (for example <c>fn:id($arg)</c>, F&amp;O 1.0 §15.5.2).
    /// </summary>
    public void AddWithTrailingContextItem(string name, SequenceType returnType, FunctionBody body, params SequenceType[] parameters)
    {
        Add(name, returnType, body, Dependencies.None, parameters);
        var shorter = new SequenceType[parameters.Length - 1];
        Array.Copy(parameters, shorter, shorter.Length);
        _library.Register(new FunctionDefinition(
            Fn.Name(name),
            shorter.Length,
            shorter.Length,
            LanguageLevel.XPath20,
            (args, context) =>
            {
                var full = new Expression[args.Length + 1];
                args.CopyTo(full, 0);
                full[args.Length] = new ContextItemExpression();
                return new FunctionExpression(name, Convert(full, parameters, context), returnType, body, Dependencies.None);
            }));
    }

    /// <summary>Declares a function taking at least <paramref name="minimum"/> arguments, each of <paramref name="parameter"/>'s type.</summary>
    public void AddVariadic(string name, int minimum, SequenceType returnType, FunctionBody body, SequenceType parameter)
    {
        _library.Register(new FunctionDefinition(
            Fn.Name(name),
            minimum,
            int.MaxValue,
            LanguageLevel.XPath20,
            (args, context) =>
            {
                var types = new SequenceType[args.Length];
                for (int i = 0; i < types.Length; i++)
                {
                    types[i] = parameter;
                }

                return new FunctionExpression(name, Convert(args, types, context), returnType, body, Dependencies.None);
            }));
    }

    private static Expression[] Convert(Expression[] args, SequenceType[] parameters, StaticContext context)
    {
        var converted = new Expression[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            Expression argument = context.XPath10Compatibility ? Compatible(args[i], parameters[i]) : args[i];
            converted[i] = argument.StaticType.IsSubtypeOf(parameters[i]) ? argument : new ArgumentConversion(argument, parameters[i]);
        }

        return converted;
    }

    /// <summary>
    /// The function conversion rules of XPath 1.0 compatibility mode (XPath 2.0 §3.1.5): a parameter that takes one atomic
    /// value is given the first item of the argument, as a string or a double where the parameter is one.
    /// </summary>
    private static Expression Compatible(Expression argument, SequenceType parameter)
    {
        if (parameter.AllowsMany || parameter.Item is null)
        {
            return argument;
        }

        CompatibilityArgumentExpression.Target target = parameter.Item switch
        {
            NumericItemType => CompatibilityArgumentExpression.Target.Double,
            AtomicItemType a when a.Type == BuiltInTypes.String => CompatibilityArgumentExpression.Target.String,
            AtomicItemType a when a.Type == BuiltInTypes.Double || a.Type == BuiltInTypes.Float => CompatibilityArgumentExpression.Target.Double,
            _ => CompatibilityArgumentExpression.Target.Item,
        };
        return new CompatibilityArgumentExpression(argument, target, parameter.AllowsZero);
    }
}

/// <summary>
/// The built-in function library of F&amp;O 1.0 for XPath 2.0, built once per process and shared by every
/// static context as the parent of its own, extensible library.
/// </summary>
internal static partial class StandardFunctions
{
    /// <summary>The shared library. Do not register into it; give a static context its own <see cref="FunctionLibrary"/> instead.</summary>
    public static FunctionLibrary Library { get; } = Build();

    private static FunctionLibrary Build()
    {
        var library = new FunctionLibrary();
        var r = new Registrar(library);
        RegisterContextAndBoolean(r);
        RegisterNodeFunctions(r);
        RegisterSequenceFunctions(r);
        RegisterAggregates(r);
        RegisterNumericFunctions(r);
        RegisterStringFunctions(r);
        RegisterRegexFunctions(r);
        RegisterDateTimeFunctions(r);
        RegisterQNameAndUriFunctions(r);
        RegisterIdLangErrorTrace(r);
        RegisterDocumentFunctions(r);
        RegisterXPath10(library);
        return library;
    }

    /// <summary>The string value of an optional atomic argument; empty for the empty sequence.</summary>
    internal static string Str(Expression e, DynamicContext c) => e.EvaluateItem(c)?.GetStringValue() ?? string.Empty;

    internal static AtomicValue? Atom(Expression e, DynamicContext c) => (AtomicValue?)e.EvaluateItem(c);
}
