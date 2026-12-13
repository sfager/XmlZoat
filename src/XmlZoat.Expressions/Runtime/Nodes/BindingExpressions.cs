using XmlZoat.Core.Items;
using XmlZoat.Expressions.Types;

namespace XmlZoat.Expressions.Runtime.Nodes;

/// <summary>
/// <c>for $v in source return body</c> for one binding (XPath 2.0 §3.7). A clause with several bindings is
/// compiled as nested expressions, which is what the specification defines it to mean.
/// </summary>
internal sealed class ForExpression : Expression
{
    private readonly int _slot;
    private readonly Expression _source;
    private readonly Expression _body;

    public ForExpression(int slot, Expression source, Expression body)
    {
        _slot = slot;
        _source = source;
        _body = body;
    }

    public override SequenceType StaticType
    {
        get
        {
            SequenceType b = _body.StaticType;
            return b.Item is null ? SequenceType.Empty : new SequenceType(b.Item, allowsZero: true, allowsMany: true);
        }
    }

    public override Expression[] Children => new[] { _source, _body };

    /// <summary>The variable is bound here, but the slot is a Variables read for any enclosing frame, so this keeps the conservative flag.</summary>
    protected override Dependencies ComputeDependencies() => _source.Dependencies | _body.Dependencies | Dependencies.Variables;

    public override SequenceIterator Iterate(DynamicContext context) =>
        new ForIterator(_slot, _source.Iterate(context), _body, context);

    private sealed class ForIterator : SequenceIterator
    {
        private readonly int _slot;
        private readonly SequenceIterator _source;
        private readonly Expression _body;
        private readonly DynamicContext _context;
        private readonly DynamicContext.SavedFocus _focus;
        private SequenceIterator? _inner;

        public ForIterator(int slot, SequenceIterator source, Expression body, DynamicContext context)
        {
            _slot = slot;
            _source = source;
            _body = body;
            _context = context;
            _focus = context.SaveFocus();
        }

        public override bool MoveNext()
        {
            while (true)
            {
                if (_inner is not null && _inner.MoveNext())
                {
                    Current = _inner.Current;
                    return true;
                }

                if (!_source.MoveNext())
                {
                    return false;
                }

                _context.Variables[_slot] = new SequenceValue(new[] { _source.Current });

                // The body may read the focus the `for` was evaluated under, which the consumer may have changed since.
                DynamicContext.SavedFocus now = _context.SaveFocus();
                _context.RestoreFocus(_focus);
                try
                {
                    _inner = _body.Iterate(_context);
                }
                finally
                {
                    _context.RestoreFocus(now);
                }
            }
        }
    }
}

/// <summary>
/// <c>some</c> and <c>every</c> with one binding (XPath 2.0 §3.9). Both stop at the first item that decides
/// the result; several bindings nest.
/// </summary>
internal sealed class QuantifiedExpression : Expression
{
    private readonly bool _every;
    private readonly int _slot;
    private readonly Expression _source;
    private readonly Expression _condition;
    private readonly SequenceType? _type;

    public QuantifiedExpression(bool every, int slot, Expression source, Expression condition, SequenceType? declaredType = null)
    {
        _type = declaredType;
        _every = every;
        _slot = slot;
        _source = source;
        _condition = condition;
    }

    public override SequenceType StaticType => SequenceType.Boolean;

    public override Expression[] Children => new[] { _source, _condition };

    protected override Dependencies ComputeDependencies() => _source.Dependencies | _condition.Dependencies | Dependencies.Variables;

    public override bool EffectiveBooleanValue(DynamicContext context)
    {
        SequenceIterator it = _source.Iterate(context);
        while (it.MoveNext())
        {
            if (_type is { } declared && !declared.Matches(new[] { it.Current }))
            {
                throw XmlZoat.Core.Errors.ErrorCodes.CreateException(XmlZoat.Core.Errors.ErrorCodes.XPTY0004, "The value bound to the variable does not match the declared type " + declared + ".");
            }

            context.Variables[_slot] = new SequenceValue(new[] { it.Current });
            if (_condition.EffectiveBooleanValue(context) != _every)
            {
                return !_every;
            }
        }

        return _every;
    }

    public override Item? EvaluateItem(DynamicContext context) => BooleanValue.Of(EffectiveBooleanValue(context));

    public override SequenceIterator Iterate(DynamicContext context) => SequenceIterator.Of(BooleanValue.Of(EffectiveBooleanValue(context)));
}
