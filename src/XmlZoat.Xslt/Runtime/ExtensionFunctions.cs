using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using XmlZoat.Core;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;

namespace XmlZoat.Xslt.Runtime;

/// <summary>The namespaces of the extension functions that XSLT 1.0 stylesheets written for .NET and for EXSLT use (design.md Section 10, "Extension and compatibility").</summary>
internal static class ExtensionNamespaces
{
    /// <summary>The <c>msxsl</c> namespace of the Microsoft XSLT extensions.</summary>
    public const string Msxsl = "urn:schemas-microsoft-com:xslt";

    /// <summary>The EXSLT common module (<c>exsl</c>).</summary>
    public const string ExsltCommon = "http://exslt.org/common";
}

/// <summary>A function written as a delegate over its evaluated arguments, for the <c>msxsl</c> and EXSLT functions.</summary>
internal sealed class NativeFunctionExpression : Expression
{
    private readonly Expression[] _arguments;
    private readonly Func<DynamicContext, Expression[], Item[]> _body;

    public NativeFunctionExpression(Expression[] arguments, Func<DynamicContext, Expression[], Item[]> body)
    {
        _arguments = arguments;
        _body = body;
    }

    public override Expression[] Children => _arguments;

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(_body(context, _arguments));
}

/// <summary>
/// The <c>msxsl</c> functions of <c>XslCompiledTransform</c> and the EXSLT common functions. A result tree fragment is already a
/// document node here, so <c>node-set</c> returns it as it is; any other value becomes a tree with one text node (EXSLT common
/// <c>exsl:node-set</c>, <c>msxsl:node-set</c>).
/// </summary>
internal static class MsxslFunctions
{
    public static void RegisterAll(FunctionLibrary library)
    {
        Add(library, ExtensionNamespaces.Msxsl, "node-set", 1, 1, (_, _) => NodeSetBody);
        Add(library, ExtensionNamespaces.ExsltCommon, "node-set", 1, 1, (_, _) => NodeSetBody);
        Add(library, ExtensionNamespaces.ExsltCommon, "object-type", 1, 1, (_, _) => ObjectType);
        Add(library, ExtensionNamespaces.Msxsl, "string-compare", 2, 4, (_, _) => StringCompare);
        Add(library, ExtensionNamespaces.Msxsl, "utc", 1, 1, (_, _) => Utc);
        Add(library, ExtensionNamespaces.Msxsl, "number", 1, 1, (_, _) => Number);
        Add(library, ExtensionNamespaces.Msxsl, "local-name", 1, 1, (_, _) => LocalName);
        Add(library, ExtensionNamespaces.Msxsl, "namespace-uri", 1, 1, (_, c) => NamespaceUri(c));
        Add(library, ExtensionNamespaces.Msxsl, "format-date", 2, 3, (_, _) => (ctx, a) => FormatDate(ctx, a, time: false));
        Add(library, ExtensionNamespaces.Msxsl, "format-time", 2, 3, (_, _) => (ctx, a) => FormatDate(ctx, a, time: true));
    }

    private static void Add(FunctionLibrary library, string uri, string name, int min, int max, Func<Expression[], StaticContext, Func<DynamicContext, Expression[], Item[]>> body) =>
        library.Register(new FunctionDefinition(
            new XdmQName(string.Empty, uri, name),
            min,
            max,
            LanguageLevel.XPath10,
            (args, context) => new NativeFunctionExpression(args, body(args, context)),
            LanguageLevel.Xslt20));

    private static Item[] NodeSetBody(DynamicContext context, Expression[] a)
    {
        Item[] items = a[0].Iterate(context).ToArray();
        if (items.Length == 1 && items[0] is not NodeItem)
        {
            return new Item[] { TextNode.Create(XPath10Conversions.ItemToString(items[0])) };
        }

        return items;
    }

    private static Item[] ObjectType(DynamicContext context, Expression[] a)
    {
        Item[] items = a[0].Iterate(context).ToArray();
        string type = items.Length == 1 && items[0] is not NodeItem
            ? items[0] switch { NumericValue => "number", BooleanValue => "boolean", _ => "string" }
            : items.Length == 1 && items[0] is NodeItem { NodeKind: NodeKind.Document } ? "RTF" : "node-set";
        return new Item[] { StringValue.Of(type) };
    }

    private static string Text(DynamicContext context, Expression e) => XPath10Conversions.ToStringValue(e, context);

    /// <summary><c>msxsl:string-compare(s1, s2, lang?, options?)</c>: -1, 0 or 1; the options <c>i</c> (ignore case) and <c>u</c> (upper case first).</summary>
    private static Item[] StringCompare(DynamicContext context, Expression[] a)
    {
        string left = Text(context, a[0]);
        string right = Text(context, a[1]);
        string lang = a.Length > 2 ? Text(context, a[2]) : string.Empty;
        string options = a.Length > 3 ? Text(context, a[3]) : string.Empty;
        CultureInfo culture = CultureOf(lang);
        CompareOptions compare = options.IndexOf('i') >= 0 ? CompareOptions.IgnoreCase : CompareOptions.None;
        int result = culture.CompareInfo.Compare(left, right, compare);
        if (result == 0 && options.IndexOf('u') >= 0 && compare == CompareOptions.None)
        {
            result = -string.CompareOrdinal(left, right);
        }

        return new Item[] { new DoubleValue(Math.Sign(result), BuiltInTypes.Double) };
    }

    private static CultureInfo CultureOf(string lang)
    {
        if (lang.Length == 0)
        {
            return CultureInfo.InvariantCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(lang);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary><c>msxsl:utc(dateTime)</c>: the date and time converted to UTC and written in the XML Schema form, or the empty string if it cannot be read.</summary>
    private static Item[] Utc(DynamicContext context, Expression[] a)
    {
        string text = Text(context, a[0]);
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value))
        {
            return new Item[] { StringValue.Of(string.Empty) };
        }

        return new Item[] { StringValue.Of(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture)) };
    }

    private static Item[] Number(DynamicContext context, Expression[] a) =>
        new Item[] { new DoubleValue(XPath10Conversions.StringToNumber(Text(context, a[0])), BuiltInTypes.Double) };

    private static Item[] LocalName(DynamicContext context, Expression[] a)
    {
        string name = Text(context, a[0]).Trim();
        int colon = name.IndexOf(':');
        return new Item[] { StringValue.Of(colon < 0 ? name : name.Substring(colon + 1)) };
    }

    private static Func<DynamicContext, Expression[], Item[]> NamespaceUri(StaticContext staticContext)
    {
        INamespaceResolver namespaces = staticContext.Snapshot();
        return (context, a) =>
        {
            string name = Text(context, a[0]).Trim();
            int colon = name.IndexOf(':');
            string uri = colon < 0 ? string.Empty : namespaces.LookupNamespace(name.Substring(0, colon)) ?? string.Empty;
            return new Item[] { StringValue.Of(uri) };
        };
    }

    /// <summary><c>msxsl:format-date(date, format, lang?)</c> and <c>format-time</c>: the .NET date and time format of the value, or the empty string if it cannot be read.</summary>
    private static Item[] FormatDate(DynamicContext context, Expression[] a, bool time)
    {
        string text = Text(context, a[0]);
        string format = Text(context, a[1]);
        CultureInfo culture = CultureOf(a.Length > 2 ? Text(context, a[2]) : string.Empty);
        if (!DateTimeOffset.TryParse(time && text.IndexOf('T') < 0 && text.IndexOf(':') >= 0 ? "0001-01-01T" + text : text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset value))
        {
            return new Item[] { StringValue.Of(string.Empty) };
        }

        try
        {
            return new Item[] { StringValue.Of(value.DateTime.ToString(format.Length == 0 ? (time ? "T" : "d") : format, culture)) };
        }
        catch (FormatException)
        {
            return new Item[] { StringValue.Of(string.Empty) };
        }
    }
}

/// <summary>
/// A call to a function in a namespace that an extension object serves (XSLT 1.0 §14, XSLT 2.0 §18.1). The object is found when the
/// transformation runs, so a compiled stylesheet stays immutable. The method is the public one of that name with that many
/// parameters whose parameters the arguments convert to; the conversions are those of <see cref="ClrConversion"/>.
/// </summary>
internal sealed class ExtensionCallExpression : Expression
{
    private static readonly ConcurrentDictionary<string, MethodInfo[]> Methods = new(StringComparer.Ordinal);

    private readonly string _uri;
    private readonly string _name;
    private readonly Expression[] _arguments;

    public ExtensionCallExpression(string uri, string name, Expression[] arguments)
    {
        _uri = uri;
        _name = name;
        _arguments = arguments;
    }

    public override Expression[] Children => _arguments;

    /// <summary>An extension function can have side effects and read anything, so it is never folded or moved.</summary>
    protected override Dependencies LocalDependencies => Dependencies.ContextItem;

    public override SequenceIterator Iterate(DynamicContext context)
    {
        IReadOnlyDictionary<string, object>? objects = RunState.Of(context).ExtensionObjects;
        if (objects is null || !objects.TryGetValue(_uri, out object? target))
        {
            throw XsltErrors.Error("XTDE1425", "There is no extension object for the namespace " + _uri + ", so the function " + _name + " cannot be called.");
        }

        var values = new Item[_arguments.Length][];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = _arguments[i].Iterate(context).ToArray();
        }

        Type type = target.GetType();
        foreach (MethodInfo method in MethodsOf(type))
        {
            ParameterInfo[] parameters = method.GetParameters();
            if (!string.Equals(method.Name, _name, StringComparison.Ordinal) || parameters.Length != values.Length)
            {
                continue;
            }

            var converted = new object?[values.Length];
            bool ok = true;
            for (int i = 0; i < converted.Length && ok; i++)
            {
                ok = ClrConversion.TryFromItems(values[i], parameters[i].ParameterType, out converted[i]);
            }

            if (!ok)
            {
                continue;
            }

            object? result;
            try
            {
                result = method.Invoke(method.IsStatic ? null : target, converted);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw XsltErrors.Error("XTDE1420", "The extension function " + _name + " failed: " + ex.InnerException.Message);
            }

            return SequenceIterator.Of(ClrConversion.ToItems(result));
        }

        throw XsltErrors.Error("XTDE1425", "The extension object for " + _uri + " has no public method " + _name + " that takes " + values.Length.ToString(CultureInfo.InvariantCulture) + " argument(s) of these types.");
    }

    private static MethodInfo[] MethodsOf(Type type) =>
        Methods.GetOrAdd(type.AssemblyQualifiedName ?? type.FullName ?? type.Name, _ => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
}

/// <summary>The mapping between XDM values and CLR parameters and results of extension functions (the XPath 1.0 types: string, number, boolean, node-set).</summary>
internal static class ClrConversion
{
    public static bool TryFromItems(Item[] items, Type target, out object? value)
    {
        value = null;
        if (target == typeof(string))
        {
            value = items.Length == 0 ? string.Empty : XPath10Conversions.ItemToString(items[0]);
            return true;
        }

        if (target == typeof(bool))
        {
            value = ToBoolean(items);
            return true;
        }

        if (IsNumeric(target))
        {
            double d = items.Length == 0 ? double.NaN : XPath10Conversions.ItemToNumber(items[0]);
            try
            {
                value = target == typeof(double) ? d : Convert.ChangeType(d, target, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception ex) when (ex is OverflowException or InvalidCastException)
            {
                return false;
            }
        }

        if (target == typeof(XdmValue))
        {
            value = XdmValue.From(items);
            return true;
        }

        if (target == typeof(XdmNode) || target == typeof(XdmItem))
        {
            if (items.Length == 0 || (target == typeof(XdmNode) && items[0] is not NodeItem))
            {
                return false;
            }

            value = XdmItem.From(items[0]);
            return true;
        }

        if (target == typeof(XdmNode[]) || target == typeof(IEnumerable<XdmNode>) || target == typeof(IReadOnlyList<XdmNode>))
        {
            var nodes = new List<XdmNode>(items.Length);
            foreach (Item item in items)
            {
                if (item is not NodeItem node)
                {
                    return false;
                }

                nodes.Add(new XdmNode(node));
            }

            value = target == typeof(XdmNode[]) ? nodes.ToArray() : nodes;
            return true;
        }

        if (target == typeof(object))
        {
            if (items.Length == 1 && items[0] is not NodeItem)
            {
                value = items[0] switch { NumericValue n => n.ToDouble(), BooleanValue => ToBoolean(items), _ => items[0].GetStringValue() };
                return true;
            }

            var nodes = new List<XdmNode>(items.Length);
            foreach (Item item in items)
            {
                nodes.Add(item is NodeItem node ? new XdmNode(node) : throw XsltErrors.Error("XTDE1420", "An extension function argument mixes nodes and values."));
            }

            value = nodes.ToArray();
            return true;
        }

        return false;
    }

    private static bool IsNumeric(Type t) =>
        t == typeof(double) || t == typeof(float) || t == typeof(decimal) || t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort);

    private static bool ToBoolean(Item[] items)
    {
        if (items.Length == 0)
        {
            return false;
        }

        if (items.Length > 1 || items[0] is NodeItem)
        {
            return true;
        }

        return items[0] switch
        {
            BooleanValue b => b.GetStringValue() == "true",
            NumericValue n => n.ToDouble() is var d && d != 0 && !double.IsNaN(d),
            _ => items[0].GetStringValue().Length > 0,
        };
    }

    public static Item[] ToItems(object? result)
    {
        switch (result)
        {
            case null:
                return Array.Empty<Item>();
            case string s:
                return new Item[] { StringValue.Of(s) };
            case bool b:
                return new Item[] { b ? BooleanValue.True : BooleanValue.False };
            case XdmValue v:
                return v.ToItems();
            case XdmItem item:
                return new[] { item.Item };
            case IEnumerable<XdmNode> nodes:
                var list = new List<Item>();
                foreach (XdmNode node in nodes)
                {
                    list.Add(node.Node);
                }

                return list.ToArray();
            case IConvertible c when result is not IEnumerable && IsNumeric(result.GetType()):
                return new Item[] { new DoubleValue(c.ToDouble(CultureInfo.InvariantCulture), BuiltInTypes.Double) };
            default:
                return new Item[] { StringValue.Of(Convert.ToString(result, CultureInfo.InvariantCulture) ?? string.Empty) };
        }
    }
}
