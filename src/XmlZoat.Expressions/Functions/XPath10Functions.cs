using System;
using System.Collections.Generic;
using System.Text;
using XmlZoat.Core;
using XmlZoat.Core.Errors;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    // Properties, not fields: Library is built by a static initializer that can run before later fields are set.
    private static SequenceType NumberResult => SequenceType.One(BuiltInTypes.Double);
    private static SequenceType StringResult => SequenceType.One(BuiltInTypes.String);
    private static SequenceType BooleanResult => SequenceType.One(BuiltInTypes.Boolean);

    /// <summary>
    /// The core function library of XPath 1.0 (§4). These definitions apply only at <see cref="LanguageLevel.XPath10"/>:
    /// the arguments are not converted to declared sequence types, each function does its own conversion by the
    /// rules of XPath 1.0 §4 (a number is a double, a node-set argument must be one), and results are one of the
    /// four XPath 1.0 types.
    /// </summary>
    private static void RegisterXPath10(FunctionLibrary library)
    {
        void Add(string name, int min, int max, SequenceType result, FunctionBody body, bool contextItemWhenEmpty = false, bool contextItemLast = false, Dependencies dependencies = Dependencies.None)
        {
            library.Register(new FunctionDefinition(
                new XdmQName(string.Empty, NamespaceUris.Fn, name),
                min,
                max,
                LanguageLevel.XPath10,
                (args, _) =>
                {
                    if (contextItemWhenEmpty && args.Length == 0 || contextItemLast)
                    {
                        var full = new Expression[args.Length + 1];
                        args.CopyTo(full, 0);
                        full[args.Length] = new ContextItemExpression();
                        args = full;
                    }

                    return new FunctionExpression(name, args, result, body, dependencies);
                },
                LanguageLevel.XPath10));
        }

        // §4.1 Node Set Functions.
        // last() (§4.1) and position() (§4.1).
        Add("last", 0, 0, NumberResult, new FunctionBody { Scalar = (c, _) => DoubleValue.Of(c.Size) }, dependencies: Dependencies.Last);
        Add("position", 0, 0, NumberResult, new FunctionBody { Scalar = (c, _) => DoubleValue.Of(c.Position) }, dependencies: Dependencies.Position);

        // count(node-set) (§4.1).
        Add("count", 1, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(XPath10Conversions.ToNodeSet(a[0], c).Length) });

        // id(object) (§4.1): a node-set argument contributes the string-value of each node; anything else, its string.
        // The context node is the last argument so that its tree can be found.
        Add("id", 1, 1, Sig.NodeStar, new FunctionBody { Sequence = IdOf }, contextItemLast: true);

        // local-name, namespace-uri and name (§4.1): of the first node of the node-set in document order, or the context node.
        Add("local-name", 0, 1, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(FirstNode(a[0], c)?.LocalName ?? string.Empty) }, contextItemWhenEmpty: true);
        Add("namespace-uri", 0, 1, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(FirstNode(a[0], c)?.NamespaceUri ?? string.Empty) }, contextItemWhenEmpty: true);
        Add("name", 0, 1, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(ExpandedName(FirstNode(a[0], c))) }, contextItemWhenEmpty: true);

        // §4.2 String Functions.
        // string(object?) (§4.2), concat (§4.2).
        Add("string", 0, 1, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(XPath10Conversions.ToStringValue(a[0], c)) }, contextItemWhenEmpty: true);
        library.Register(new FunctionDefinition(
            new XdmQName(string.Empty, NamespaceUris.Fn, "concat"),
            2,
            int.MaxValue,
            LanguageLevel.XPath10,
            (args, _) => new FunctionExpression("concat", args, StringResult, new FunctionBody { Scalar = ConcatXPath10 }, Dependencies.None),
            LanguageLevel.XPath10));

        // starts-with, contains, substring-before, substring-after (§4.2): comparisons are by code point.
        Add("starts-with", 2, 2, BooleanResult, new FunctionBody { Boolean = (c, a) => Text(a[0], c).StartsWith(Text(a[1], c), StringComparison.Ordinal) });
        Add("contains", 2, 2, BooleanResult, new FunctionBody { Boolean = (c, a) => Text(a[0], c).IndexOf(Text(a[1], c), StringComparison.Ordinal) >= 0 });
        Add("substring-before", 2, 2, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(SubstringBefore(Text(a[0], c), Text(a[1], c))) });
        Add("substring-after", 2, 2, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(SubstringAfter(Text(a[0], c), Text(a[1], c))) });

        // substring(string, number, number?) (§4.2): the characters whose position is in [round(start), round(start)+round(length)).
        Add("substring", 2, 3, StringResult, new FunctionBody
        {
            Scalar = (c, a) => StringValue.Of(Substring(Text(a[0], c), XPath10Conversions.ToNumber(a[1], c), a.Length == 3 ? XPath10Conversions.ToNumber(a[2], c) : double.PositiveInfinity, toEnd: a.Length == 2)),
        });

        // string-length(string?) (§4.2), normalize-space(string?) (§4.2), translate(string, string, string) (§4.2).
        Add("string-length", 0, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(CodePointLength(Text(a[0], c))) }, contextItemWhenEmpty: true);
        Add("normalize-space", 0, 1, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(NormalizeSpace(Text(a[0], c))) }, contextItemWhenEmpty: true);
        Add("translate", 3, 3, StringResult, new FunctionBody { Scalar = (c, a) => StringValue.Of(Translate(Text(a[0], c), Text(a[1], c), Text(a[2], c))) });

        // §4.3 Boolean Functions.
        // boolean(object) (§4.3): a number is true unless zero or NaN, a string unless empty, a node-set unless empty.
        Add("boolean", 1, 1, BooleanResult, new FunctionBody { Boolean = (c, a) => a[0].EffectiveBooleanValue(c) });
        Add("not", 1, 1, BooleanResult, new FunctionBody { Boolean = (c, a) => !a[0].EffectiveBooleanValue(c) });
        Add("true", 0, 0, BooleanResult, new FunctionBody { Boolean = (_, _) => true });
        Add("false", 0, 0, BooleanResult, new FunctionBody { Boolean = (_, _) => false });

        // lang(string) (§4.3): the context node's language is that of the nearest xml:lang attribute.
        Add("lang", 1, 1, BooleanResult, new FunctionBody { Boolean = (c, a) => Lang(Text(a[0], c), (NodeItem)a[1].EvaluateItem(c)!) }, contextItemLast: true);

        // §4.4 Number Functions.
        // number(object?) (§4.4), sum(node-set) (§4.4), floor, ceiling, round (§4.4).
        Add("number", 0, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(XPath10Conversions.ToNumber(a[0], c)) }, contextItemWhenEmpty: true);
        Add("sum", 1, 1, NumberResult, new FunctionBody { Scalar = SumXPath10 });
        Add("floor", 1, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(Math.Floor(XPath10Conversions.ToNumber(a[0], c))) });
        Add("ceiling", 1, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(Math.Ceiling(XPath10Conversions.ToNumber(a[0], c))) });
        Add("round", 1, 1, NumberResult, new FunctionBody { Scalar = (c, a) => DoubleValue.Of(RoundXPath10(XPath10Conversions.ToNumber(a[0], c))) });
    }

    /// <summary>The string value of an argument converted by <c>string()</c> (XPath 1.0 §4.2).</summary>
    private static string Text(Expression e, DynamicContext c) => XPath10Conversions.ToStringValue(e, c);

    private static NodeItem? FirstNode(Expression e, DynamicContext c)
    {
        Item[] nodes = XPath10Conversions.ToNodeSet(e, c);
        return nodes.Length == 0 ? null : (NodeItem)nodes[0];
    }

    /// <summary>The name of a node as <c>prefix:local</c>, or the local name when it has no prefix (XPath 1.0 §4.1, <c>name</c>).</summary>
    private static string ExpandedName(NodeItem? n) =>
        n is null || n.NameCode < 0 ? string.Empty : n.Prefix.Length == 0 ? n.LocalName : n.Prefix + ":" + n.LocalName;

    private static SequenceIterator IdOf(DynamicContext c, Expression[] a)
    {
        var values = new List<string>();
        Item[] argument = a[0].Iterate(c).ToArray();
        if (XPath10Conversions.IsNodeSet(argument))
        {
            foreach (Item node in argument)
            {
                values.Add(node.GetStringValue());
            }
        }
        else
        {
            values.Add(XPath10Conversions.ItemToString(argument[0]));
        }

        return LookupValues((NodeItem)a[1].EvaluateItem(c)!, values, idrefs: false);
    }

    private static StringValue ConcatXPath10(DynamicContext c, Expression[] a)
    {
        var sb = new StringBuilder();
        foreach (Expression e in a)
        {
            sb.Append(Text(e, c));
        }

        return StringValue.Of(sb.ToString());
    }

    private static DoubleValue SumXPath10(DynamicContext c, Expression[] a)
    {
        double total = 0;
        foreach (Item node in XPath10Conversions.ToNodeSet(a[0], c))
        {
            total += XPath10Conversions.StringToNumber(node.GetStringValue());
        }

        return DoubleValue.Of(total);
    }

    /// <summary>
    /// The number closest to the argument that is an integer; of two such numbers, the one closer to positive
    /// infinity. NaN, infinities and both zeros are unchanged, and a value in [-0.5, 0) gives negative zero (XPath 1.0 §4.4).
    /// </summary>
    private static double RoundXPath10(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x) || x == 0d)
        {
            return x;
        }

        if (x < 0d && x >= -0.5d)
        {
            return -0d;
        }

        double floor = Math.Floor(x);
        return x - floor >= 0.5d ? floor + 1d : floor;
    }
}
