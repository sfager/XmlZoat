using System;
using System.Collections.Generic;
using XmlZoat.Core.Names;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.Xslt.Compilation;

/// <summary>
/// Result tree fragments in XSLT 1.0 mode (XSLT 1.0 §11.1): a variable bound by content has a fragment as its value, which can be
/// converted to a string, boolean or number, copied and tested, but is not a node-set, so no step, predicate or node-set
/// function applies to it. <c>msxsl:node-set</c> and <c>exsl:node-set</c> convert it.
/// </summary>
internal sealed partial class XsltCompiler
{
    /// <summary>Whether a variable or parameter declaration binds a result tree fragment: it has content, no <c>select</c> and no <c>as</c>.</summary>
    private static bool IsRtfBinding(XslElement element) =>
        element.Attr("select") is null && element.Attr("as") is null && element.Children.Count > 0 && element.LocalName is "variable" or "param" or "with-param";

    private static string LexicalKey(XdmQName name) => name.Prefix.Length == 0 ? name.LocalName : name.Prefix + ":" + name.LocalName;

    /// <summary>Raises XTTE0000 where an expression uses a variable that holds a result tree fragment as a node-set: <c>$rtf/step</c> or <c>$rtf[predicate]</c>.</summary>
    private void CheckResultTreeFragmentUse(AstNode node, TemplateScope scope)
    {
        switch (node)
        {
            case PathNode path:
                CheckFragmentOperand(path.Left, scope);
                CheckResultTreeFragmentUse(path.Left, scope);
                CheckResultTreeFragmentUse(path.Right, scope);
                break;
            case FilterNode filter:
                if (filter.Predicates.Count > 0)
                {
                    CheckFragmentOperand(filter.Primary, scope);
                }

                CheckResultTreeFragmentUse(filter.Primary, scope);
                foreach (AstNode predicate in filter.Predicates)
                {
                    CheckResultTreeFragmentUse(predicate, scope);
                }

                break;
            case AxisStepNode step:
                foreach (AstNode predicate in step.Predicates)
                {
                    CheckResultTreeFragmentUse(predicate, scope);
                }

                break;
            case BinaryNode binary:
                if (binary.Operator == BinaryOperator.Union)
                {
                    CheckFragmentOperand(binary.Left, scope);
                    CheckFragmentOperand(binary.Right, scope);
                }

                CheckResultTreeFragmentUse(binary.Left, scope);
                CheckResultTreeFragmentUse(binary.Right, scope);
                break;
            case UnaryNode unary:
                CheckResultTreeFragmentUse(unary.Operand, scope);
                break;
            case FunctionCallNode call:
                foreach (AstNode argument in call.Arguments)
                {
                    CheckResultTreeFragmentUse(argument, scope);
                }

                break;
            case SequenceNode sequence:
                foreach (AstNode item in sequence.Items)
                {
                    CheckResultTreeFragmentUse(item, scope);
                }

                break;
        }
    }

    private void CheckFragmentOperand(AstNode operand, TemplateScope scope)
    {
        if (operand is not VarRefNode variable)
        {
            return;
        }

        string key = variable.Name.ToString();
        bool isRtf = _rtfGlobals.Contains(key);
        IReadOnlyList<ScopeVariable> visible = scope.Visible;
        for (int i = visible.Count - 1; i >= 0; i--)
        {
            if (LexicalKey(visible[i].Name) == key)
            {
                isRtf = visible[i].IsRtf;
                break;
            }
        }

        if (isRtf)
        {
            throw XsltErrors.Error("XTTE0000", "The variable $" + key + " holds a result tree fragment, which cannot be used as a node-set; convert it with msxsl:node-set() or exsl:node-set() (XSLT 1.0 §11.1).");
        }
    }
}
