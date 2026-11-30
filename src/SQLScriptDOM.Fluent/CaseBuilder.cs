using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Builds a searched <c>CASE</c> expression: add <c>WHEN</c> branches, an optional <c>ELSE</c>, then <see cref="End"/>.</summary>
public sealed class CaseBuilder
{
    private readonly List<SearchedWhenClause> _whens = [];
    private ScalarExpression? _else;

    internal CaseBuilder()
    {
    }

    /// <summary>Adds a <c>WHEN when THEN then</c> branch.</summary>
    /// <param name="when">The condition.</param>
    /// <param name="then">The result of the branch.</param>
    /// <returns>This builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="when"/> or <paramref name="then"/> is null.</exception>
    public CaseBuilder When(BooleanExpression when, ScalarExpression then)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(then);
        _whens.Add(new SearchedWhenClause { WhenExpression = when, ThenExpression = then });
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
    /// <returns>A new <see cref="SearchedCaseExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public static implicit operator ScalarExpression(CaseBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.End();
    }

    /// <summary>Finishes the expression. Each call builds an independent tree: the branches and the <c>ELSE</c> are copied.</summary>
    /// <returns>A new <see cref="SearchedCaseExpression"/>.</returns>
    /// <exception cref="InvalidOperationException">No <c>WHEN</c> branch was added.</exception>
    public SearchedCaseExpression End()
    {
        if (_whens.Count == 0) throw new InvalidOperationException("A CASE expression needs at least one WHEN branch.");
        var result = new SearchedCaseExpression { ElseExpression = _else?.DeepClone() };
        foreach (var when in _whens) result.WhenClauses.Add(when.DeepClone());
        return result;
    }
}

public static partial class Sql
{
    /// <summary>Starts a searched <c>CASE</c> expression: <c>Sql.Case().When(cond, value).Else(other)</c>.</summary>
    /// <returns>A new <see cref="CaseBuilder"/>.</returns>
    public static CaseBuilder Case() => new();
}
