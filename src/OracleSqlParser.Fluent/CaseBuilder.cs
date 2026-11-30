namespace OracleSqlParser.Fluent;

/// <summary>Builds a <see cref="CaseExpression"/>: add <c>WHEN</c> branches, an optional <c>ELSE</c>, then <see cref="End"/>.</summary>
public sealed class CaseBuilder
{
    private readonly Expression? _operand;
    private readonly List<WhenClause> _whens = [];
    private Expression? _else;

    internal CaseBuilder(Expression? operand) => _operand = operand;

    /// <summary>Adds a <c>WHEN when THEN then</c> branch. For a simple CASE, <paramref name="when"/> is the value compared with the operand.</summary>
    /// <param name="when">The condition, or the value to compare.</param>
    /// <param name="then">The result of the branch.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="when"/> or <paramref name="then"/> is null.</exception>
    public CaseBuilder When(Expression when, Expression then)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(then);
        _whens.Add(new WhenClause { When = when, Then = then });
        return this;
    }

    /// <summary>Sets the <c>ELSE</c> result. Calling it again replaces the earlier value.</summary>
    /// <param name="value">The result when no branch matches.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public CaseBuilder Else(Expression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _else = value;
        return this;
    }

    /// <summary>
    /// Finishes the builder as an expression, exactly as <see cref="End"/> does. The conversion lets a builder be passed where an
    /// expression is expected, such as an argument of <c>Sql.Func</c> or <c>Sql.Select</c>: <c>Sql.Func("MAX", Sql.Case().When(c, v))</c>.
    /// </summary>
    /// <remarks>
    /// A builder with no <c>WHEN</c> branch cannot be an expression. The conversion throws at the point where the builder is used,
    /// as <see cref="End"/> does, so <c>Sql.Func("MAX", Sql.Case())</c> throws <see cref="InvalidOperationException"/>. Extension methods
    /// do not bind to a builder (an extension receiver takes no implicit conversion), so call <see cref="End"/> before a method such as
    /// <c>Eq</c>: <c>Sql.Case().When(c, v).End().Eq(x)</c>.
    /// </remarks>
    /// <param name="builder">The builder to finish.</param>
    /// <returns>A new <see cref="CaseExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public static implicit operator Expression(CaseBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.End();
    }

    /// <summary>Finishes the expression.</summary>
    /// <returns>A new <see cref="CaseExpression"/>.</returns>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public CaseExpression End()
    {
        if (_whens.Count == 0) throw new InvalidOperationException("A CASE expression needs at least one WHEN branch.");
        // Each result is independent: the nodes are copied, so converting or ending the builder twice gives trees that share nothing.
        return new CaseExpression
        {
            Operand = _operand?.DeepClone<Expression>(),
            Whens = [.. _whens.Select(w => w.DeepClone<WhenClause>())],
            Else = _else?.DeepClone<Expression>(),
        };
    }
}
