using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Functions;

internal static partial class StandardFunctions
{
    private static void RegisterContextAndBoolean(Registrar r)
    {
        // fn:position() (F&O 1.0 §14.1) and fn:last() (§14.2) read the focus.
        r.Add("position", Sig.Integer, new FunctionBody { Scalar = (c, _) => IntegerValue.Of(c.Position) }, Dependencies.Position);
        r.Add("last", Sig.Integer, new FunctionBody { Scalar = (c, _) => IntegerValue.Of(c.Size) }, Dependencies.Last);

        // fn:true() (§9.1.1) and fn:false() (§9.1.2).
        r.Add("true", Sig.Boolean, new FunctionBody { Boolean = (_, _) => true });
        r.Add("false", Sig.Boolean, new FunctionBody { Boolean = (_, _) => false });

        // fn:not (§9.3.1) and fn:boolean (§9.1.1 "fn:boolean"): effective boolean value of the argument (§15.1.1).
        r.Add("not", Sig.Boolean, new FunctionBody { Boolean = (c, a) => !a[0].EffectiveBooleanValue(c) }, Dependencies.None, Sig.AnyItems);
        r.Add("boolean", Sig.Boolean, new FunctionBody { Boolean = (c, a) => a[0].EffectiveBooleanValue(c) }, Dependencies.None, Sig.AnyItems);

        // fn:string (§2.1): the string value of the item, or the context item when called with no argument.
        r.AddWithContextItem("string", Sig.String, new FunctionBody { Scalar = (c, a) => StringValue.Of(Str(a[0], c)) }, Sig.ItemOpt);

        // fn:data (§2.4): atomization of the argument (XPath 2.0 §2.4.2).
        r.Add("data", Sig.AtomicStar, new FunctionBody { Sequence = (c, a) => Sequences.Atomize(a[0].Iterate(c)) }, Dependencies.None, Sig.AnyItems);

        // fn:number (§6.4.1): the argument cast to xs:double, NaN when it is empty or does not cast.
        r.AddWithContextItem("number", Sig.Double, new FunctionBody { Scalar = (c, a) => Number(Atom(a[0], c)) }, Sig.AtomicOpt);
    }

    private static AtomicValue Number(AtomicValue? v)
    {
        if (v is null || !AtomicCaster.TryCast(v, BuiltInTypes.Double, CastContext.Default, out AtomicValue? d, out _))
        {
            return DoubleValue.NaN;
        }

        return d!;
    }

    private static void RegisterNodeFunctions(Registrar r)
    {
        // fn:node-name (§14.1): the name of a node as an xs:QName; empty for unnamed kinds.
        r.Add(
            "node-name",
            Sig.QNameOpt,
            new FunctionBody
            {
                Scalar = (c, a) =>
                {
                    var n = (NodeItem?)a[0].EvaluateItem(c);
                    return n is null || n.NameCode < 0 ? null : new QNameValue(n.Prefix, n.NameCode, BuiltInTypes.QName);
                },
            },
            Dependencies.None,
            Sig.NodeOpt);

        // fn:nilled (§14.2): the nilled property of an element, which only a validated tree can make true; empty for other kinds.
        r.Add(
            "nilled",
            Sig.BooleanOpt,
            new FunctionBody { Scalar = (c, a) => a[0].EvaluateItem(c) is NodeItem { NodeKind: NodeKind.Element, IsAttribute: false } element ? BooleanValue.Of(element.Tree.IsNilled(element.Index)) : null },
            Dependencies.None,
            Sig.NodeOpt);

        // fn:name (§14.4), fn:local-name (§14.5), fn:namespace-uri (§14.6): context item when called with no argument.
        r.AddWithContextItem(
            "name",
            Sig.String,
            new FunctionBody
            {
                Scalar = (c, a) =>
                {
                    var n = (NodeItem?)a[0].EvaluateItem(c);
                    return StringValue.Of(n is null || n.NameCode < 0 ? string.Empty : n.Prefix.Length == 0 ? n.LocalName : n.Prefix + ":" + n.LocalName);
                },
            },
            Sig.NodeOpt);
        r.AddWithContextItem(
            "local-name",
            Sig.String,
            new FunctionBody { Scalar = (c, a) => StringValue.Of(((NodeItem?)a[0].EvaluateItem(c))?.LocalName ?? string.Empty) },
            Sig.NodeOpt);
        r.AddWithContextItem(
            "namespace-uri",
            Sig.Of(BuiltInTypes.AnyURI, false, false),
            new FunctionBody { Scalar = (c, a) => new StringValue(((NodeItem?)a[0].EvaluateItem(c))?.NamespaceUri ?? string.Empty, BuiltInTypes.AnyURI) },
            Sig.NodeOpt);

        // fn:root (§14.7): the root of the tree containing the node.
        r.AddWithContextItem("root", Sig.NodeOpt, new FunctionBody { Scalar = (c, a) => Root((NodeItem?)a[0].EvaluateItem(c)) }, Sig.NodeOpt);
    }

    private static NodeItem? Root(NodeItem? node)
    {
        if (node is null)
        {
            return null;
        }

        NodeItem root = node;
        for (NodeItem? p = root.Parent; p is not null; p = root.Parent)
        {
            root = p;
        }

        return root;
    }
}
