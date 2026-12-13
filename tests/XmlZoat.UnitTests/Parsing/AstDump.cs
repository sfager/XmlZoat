using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Parsing;

/// <summary>Renders an AST as a compact S-expression so tests can state the expected tree as a string.</summary>
internal static class AstDump
{
    public static string Of(AstNode node)
    {
        var sb = new StringBuilder();
        Write(node, sb);
        return sb.ToString();
    }

    private static void Write(AstNode node, StringBuilder sb)
    {
        switch (node)
        {
            case LiteralNode l:
                sb.Append(LiteralPrefix(l.Value)).Append('(').Append(l.Value.GetStringValue()).Append(')');
                break;
            case VarRefNode v:
                sb.Append('$').Append(v.Name);
                break;
            case ContextItemNode:
                sb.Append('.');
                break;
            case RootNode:
                sb.Append('/');
                break;
            case SequenceNode s:
                sb.Append("(seq");
                foreach (AstNode item in s.Items)
                {
                    sb.Append(' ');
                    Write(item, sb);
                }

                sb.Append(')');
                break;
            case FunctionCallNode f:
                sb.Append("(call ").Append(f.Name);
                foreach (AstNode arg in f.Arguments)
                {
                    sb.Append(' ');
                    Write(arg, sb);
                }

                sb.Append(')');
                break;
            case BinaryNode b:
                sb.Append('(').Append(Symbol(b.Operator)).Append(' ');
                Write(b.Left, sb);
                sb.Append(' ');
                Write(b.Right, sb);
                sb.Append(')');
                break;
            case UnaryNode u:
                sb.Append(u.Negate ? "(neg " : "(pos ");
                Write(u.Operand, sb);
                sb.Append(')');
                break;
            case PathNode p:
                sb.Append("(/ ");
                Write(p.Left, sb);
                sb.Append(' ');
                Write(p.Right, sb);
                sb.Append(')');
                break;
            case AxisStepNode a:
                sb.Append(AxisName(a.Axis)).Append("::");
                WriteTest(a.Test, sb);
                WritePredicates(a.Predicates, sb);
                break;
            case FilterNode fl:
                sb.Append("(filter ");
                Write(fl.Primary, sb);
                sb.Append(' ');
                WritePredicates(fl.Predicates, sb);
                sb.Append(')');
                break;
            case TypeOperatorNode t:
                sb.Append('(').Append(TypeOp(t.Operator)).Append(' ');
                Write(t.Operand, sb);
                sb.Append(' ');
                WriteSequenceType(t.Type, sb);
                sb.Append(')');
                break;
            case ForNode fo:
                sb.Append("(for");
                WriteBindings(fo.Bindings, sb);
                sb.Append(" return ");
                Write(fo.Body, sb);
                sb.Append(')');
                break;
            case FlworNode fw:
                sb.Append("(flwor");
                foreach (FlworClauseNode c in fw.Clauses)
                {
                    sb.Append(c.Kind == FlworClauseKind.Where ? " [where " : c.Kind == FlworClauseKind.Let ? " [let $" + c.Variable + " := " : " [for $" + c.Variable + (c.PositionVariable is { } p ? " at $" + p : string.Empty) + " in ");
                    Write(c.Expression, sb);
                    sb.Append(']');
                }

                if (fw.OrderBy is { } order)
                {
                    sb.Append(" [order by");
                    foreach (OrderSpecNode o in order)
                    {
                        sb.Append(' ');
                        Write(o.Expression, sb);
                        sb.Append(o.Descending ? " descending" : string.Empty);
                    }

                    sb.Append(']');
                }

                sb.Append(" return ");
                Write(fw.Return, sb);
                sb.Append(')');
                break;
            case QuantifiedNode q:
                sb.Append(q.Every ? "(every" : "(some");
                WriteBindings(q.Bindings, sb);
                sb.Append(" satisfies ");
                Write(q.Condition, sb);
                sb.Append(')');
                break;
            case IfNode i:
                sb.Append("(if ");
                Write(i.Condition, sb);
                sb.Append(" then ");
                Write(i.Then, sb);
                sb.Append(" else ");
                Write(i.Else, sb);
                sb.Append(')');
                break;
            default:
                sb.Append('?').Append(node.GetType().Name);
                break;
        }
    }

    private static string LiteralPrefix(AtomicValue v) => v.Type.DisplayName switch
    {
        "xs:integer" => "int",
        "xs:decimal" => "dec",
        "xs:double" => "dbl",
        "xs:string" => "str",
        var other => other,
    };

    private static void WritePredicates(System.Collections.Generic.IReadOnlyList<AstNode> predicates, StringBuilder sb)
    {
        foreach (AstNode p in predicates)
        {
            sb.Append('[');
            Write(p, sb);
            sb.Append(']');
        }
    }

    private static void WriteBindings(System.Collections.Generic.IReadOnlyList<BindingNode> bindings, StringBuilder sb)
    {
        foreach (BindingNode b in bindings)
        {
            sb.Append(" [$").Append(b.Variable).Append(" in ");
            Write(b.Source, sb);
            sb.Append(']');
        }
    }

    private static void WriteTest(NodeTestNode test, StringBuilder sb)
    {
        switch (test)
        {
            case NameTestNode n:
                sb.Append(n.Prefix is null ? (n.Local is null ? "*" : "*:" + n.Local) : n.Local is null ? n.Prefix + ":*" : n.Prefix.Length == 0 ? n.Local : n.Prefix + ":" + n.Local);
                break;
            case KindTestNode k:
                WriteKindTest(k, sb);
                break;
        }
    }

    private static void WriteKindTest(KindTestNode k, StringBuilder sb)
    {
        switch (k.Kind)
        {
            case KindTestKind.AnyKind:
                sb.Append("node()");
                break;
            case KindTestKind.Text:
                sb.Append("text()");
                break;
            case KindTestKind.Comment:
                sb.Append("comment()");
                break;
            case KindTestKind.ProcessingInstruction:
                sb.Append("processing-instruction(").Append(k.PITarget).Append(')');
                break;
            case KindTestKind.Document:
                sb.Append("document-node(");
                if (k.Inner is not null)
                {
                    WriteKindTest(k.Inner, sb);
                }

                sb.Append(')');
                break;
            case KindTestKind.Element:
            case KindTestKind.Attribute:
                sb.Append(k.Kind == KindTestKind.Element ? "element(" : "attribute(");
                if (k.Name is not null || k.TypeName is not null)
                {
                    sb.Append(k.Name is null ? "*" : k.Name.Value.ToString());
                }

                if (k.TypeName is not null)
                {
                    sb.Append(',').Append(k.TypeName.Value).Append(k.Nillable ? "?" : string.Empty);
                }

                sb.Append(')');
                break;
            case KindTestKind.SchemaElement:
                sb.Append("schema-element(").Append(k.Name!.Value).Append(')');
                break;
            case KindTestKind.SchemaAttribute:
                sb.Append("schema-attribute(").Append(k.Name!.Value).Append(')');
                break;
        }
    }

    private static void WriteSequenceType(SequenceTypeNode t, StringBuilder sb)
    {
        if (t.IsEmptySequence)
        {
            sb.Append("empty-sequence()");
            return;
        }

        ItemTypeNode item = t.ItemType!;
        if (item.IsAnyItem)
        {
            sb.Append("item()");
        }
        else if (item.KindTest is not null)
        {
            WriteKindTest(item.KindTest, sb);
        }
        else
        {
            sb.Append(item.AtomicType!.Value);
        }

        sb.Append(t.Occurrence switch
        {
            Occurrence.ZeroOrOne => "?",
            Occurrence.ZeroOrMore => "*",
            Occurrence.OneOrMore => "+",
            _ => string.Empty,
        });
    }

    private static string TypeOp(TypeOperator op) => op switch
    {
        TypeOperator.InstanceOf => "instance-of",
        TypeOperator.TreatAs => "treat-as",
        TypeOperator.CastableAs => "castable-as",
        _ => "cast-as",
    };

    private static string Symbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Or => "or",
        BinaryOperator.And => "and",
        BinaryOperator.GeneralEq => "=",
        BinaryOperator.GeneralNe => "!=",
        BinaryOperator.GeneralLt => "<",
        BinaryOperator.GeneralLe => "<=",
        BinaryOperator.GeneralGt => ">",
        BinaryOperator.GeneralGe => ">=",
        BinaryOperator.ValueEq => "eq",
        BinaryOperator.ValueNe => "ne",
        BinaryOperator.ValueLt => "lt",
        BinaryOperator.ValueLe => "le",
        BinaryOperator.ValueGt => "gt",
        BinaryOperator.ValueGe => "ge",
        BinaryOperator.Is => "is",
        BinaryOperator.Precedes => "<<",
        BinaryOperator.Follows => ">>",
        BinaryOperator.To => "to",
        BinaryOperator.Add => "+",
        BinaryOperator.Subtract => "-",
        BinaryOperator.Multiply => "*",
        BinaryOperator.Divide => "div",
        BinaryOperator.IntegerDivide => "idiv",
        BinaryOperator.Modulo => "mod",
        BinaryOperator.Union => "union",
        BinaryOperator.Intersect => "intersect",
        _ => "except",
    };

    private static string AxisName(AxisKind axis) => axis switch
    {
        AxisKind.Child => "child",
        AxisKind.Descendant => "descendant",
        AxisKind.Attribute => "attribute",
        AxisKind.Self => "self",
        AxisKind.DescendantOrSelf => "descendant-or-self",
        AxisKind.FollowingSibling => "following-sibling",
        AxisKind.Following => "following",
        AxisKind.Parent => "parent",
        AxisKind.Ancestor => "ancestor",
        AxisKind.PrecedingSibling => "preceding-sibling",
        AxisKind.Preceding => "preceding",
        AxisKind.AncestorOrSelf => "ancestor-or-self",
        _ => "namespace",
    };
}
