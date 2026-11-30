using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Builds a <c>CASE</c> expression: add <c>WHEN</c> branches, an optional <c>ELSE</c>, then <see cref="End"/>. A searched CASE
/// (<c>Sql.Case()</c>) takes conditions in <c>When</c>; a simple CASE (<c>Sql.Case(operand)</c>) takes values to compare with the operand.
/// </summary>
public sealed class CaseBuilder
{
    private readonly ScalarExpression? _operand;
    private readonly List<WhenClause> _whens = [];
    private ScalarExpression? _else;

    internal CaseBuilder(ScalarExpression? operand) => _operand = operand;

    /// <summary>Adds a <c>WHEN condition THEN result</c> branch of a searched CASE.</summary>
    /// <param name="when">The condition.</param>
    /// <param name="then">The result of the branch.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="when"/> or <paramref name="then"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The builder is a simple CASE, which takes values in When.</exception>
    public CaseBuilder When(BooleanExpression when, ScalarExpression then)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(then);
        if (_operand is not null)
            throw new InvalidOperationException("A simple CASE (Sql.Case(operand)) compares its operand with a value: use When(value, result).");
        _whens.Add(new SearchedWhenClause { WhenExpression = when, ThenExpression = then });
        return this;
    }

    /// <summary>Adds a <c>WHEN value THEN result</c> branch of a simple CASE: the operand is compared with <paramref name="when"/>.</summary>
    /// <param name="when">The value the operand is compared with.</param>
    /// <param name="then">The result of the branch.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="when"/> or <paramref name="then"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The builder is a searched CASE, which takes conditions in When.</exception>
    public CaseBuilder When(ScalarExpression when, ScalarExpression then)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(then);
        if (_operand is null)
            throw new InvalidOperationException("A searched CASE (Sql.Case()) takes conditions in When: use When(condition, result), or Sql.Case(operand) for a simple CASE.");
        _whens.Add(new SimpleWhenClause { WhenExpression = when, ThenExpression = then });
        return this;
    }

    /// <summary>Sets the <c>ELSE</c> result. Calling it again replaces the earlier value.</summary>
    /// <param name="value">The result when no branch matches.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public CaseBuilder Else(ScalarExpression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _else = value;
        return this;
    }

    /// <summary>
    /// Finishes the builder as an expression, exactly as <see cref="End"/> does, so a builder can be passed where an expression is expected:
    /// <c>Sql.Func("MAX", Sql.Case().When(c, v))</c>.
    /// </summary>
    /// <param name="builder">The builder to finish.</param>
    /// <returns>A new <see cref="CaseExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public static implicit operator ScalarExpression(CaseBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.End();
    }

    /// <summary>Finishes the expression. Each call builds an independent tree: the operand, the branches and the <c>ELSE</c> are copied.</summary>
    /// <returns>A new <see cref="SearchedCaseExpression"/> or <see cref="SimpleCaseExpression"/>.</returns>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public CaseExpression End()
    {
        if (_whens.Count == 0) throw new InvalidOperationException("A CASE expression needs at least one WHEN branch.");
        if (_operand is null)
        {
            var searched = new SearchedCaseExpression { ElseExpression = _else?.DeepClone() };
            foreach (var when in _whens) searched.WhenClauses.Add((SearchedWhenClause)when.DeepClone());
            return searched;
        }

        var simple = new SimpleCaseExpression { InputExpression = _operand.DeepClone(), ElseExpression = _else?.DeepClone() };
        foreach (var when in _whens) simple.WhenClauses.Add((SimpleWhenClause)when.DeepClone());
        return simple;
    }
}

public static partial class Sql
{
    /// <summary>Starts a searched <c>CASE</c> expression: <c>Sql.Case().When(cond, value).Else(other)</c>.</summary>
    /// <returns>A new <see cref="CaseBuilder"/>.</returns>
    public static CaseBuilder Case() => new(null);

    /// <summary>Starts a simple <c>CASE</c> expression, which compares the operand with each <c>When</c> value.</summary>
    /// <param name="operand">The expression that is compared. It is copied when the CASE is finished.</param>
    /// <returns>A new <see cref="CaseBuilder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is null.</exception>
    public static CaseBuilder Case(ScalarExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new CaseBuilder(operand);
    }
}
