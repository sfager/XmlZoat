using System.Text;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Runtime;

namespace XmlZoat.Xslt.Runtime;

/// <summary>
/// An attribute value template as one string (XSLT 2.0 §5.6.2): the literal parts and the string values of the
/// expression parts, where the items of one expression are joined with a space.
/// </summary>
internal sealed class AvtExpression : Expression
{
    private readonly Expression[] _parts;

    public AvtExpression(Expression[] parts) => _parts = parts;

    public override Expression[] Children => _parts;

    public override SequenceIterator Iterate(DynamicContext context) =>
        SequenceIterator.Of(new Item[] { StringValue.Of(Evaluate(context)) });

    private string Evaluate(DynamicContext context)
    {
        var sb = new StringBuilder();
        foreach (Expression part in _parts)
        {
            SequenceIterator items = Sequences.Atomize(part.Iterate(context));
            bool first = true;
            while (items.MoveNext())
            {
                if (!first)
                {
                    sb.Append(' ');
                }

                sb.Append(items.Current.GetStringValue());
                first = false;
            }
        }

        return sb.ToString();
    }
}
