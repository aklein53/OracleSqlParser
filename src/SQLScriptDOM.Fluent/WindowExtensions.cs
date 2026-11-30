using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

public static partial class Sql
{
    /// <summary>An empty window for <c>OVER (...)</c>. Add partitions and ordering with <see cref="WindowExtensions"/>.</summary>
    /// <returns>A new <see cref="OverClause"/>.</returns>
    public static OverClause Window() => new();
}

/// <summary>PARTITION BY and ORDER BY inside an <c>OVER (...)</c> window.</summary>
public static class WindowExtensions
{
    /// <summary><c>PARTITION BY a, b</c>, from expressions. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="expressions">The partition expressions, in order.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or an expression is null.</exception>
    public static OverClause PartitionBy(this OverClause window, params ScalarExpression[] expressions)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(expressions);
        if (expressions.Any(e => e is null)) throw new ArgumentNullException(nameof(expressions), "A partition expression is null.");
        foreach (var expression in expressions) window.Partitions.Add(expression);
        return window;
    }

    /// <summary><c>PARTITION BY a, b</c>, from column names. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or a name is null.</exception>
    /// <exception cref="ArgumentException">A name is not a plain name.</exception>
    public static OverClause PartitionBy(this OverClause window, params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Any(c => c is null)) throw new ArgumentNullException(nameof(columns), "A column name is null.");
        var expressions = columns.Select(c => (ScalarExpression)Sql.ColumnNamed(c, nameof(columns))).ToArray();
        return PartitionBy(window, expressions);
    }

    /// <summary><c>ORDER BY expression</c> inside the window. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="expression">The sort expression.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or the expression is null.</exception>
    public static OverClause OrderBy(this OverClause window, ScalarExpression expression) => AddSort(window, expression, SortOrder.NotSpecified, nameof(expression));

    /// <summary><c>ORDER BY column</c> inside the window. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="column">The column name.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or the name is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    public static OverClause OrderBy(this OverClause window, string column)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddSort(window, Sql.ColumnNamed(column, nameof(column)), SortOrder.NotSpecified, nameof(column));
    }

    /// <summary><c>ORDER BY expression DESC</c> inside the window. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="expression">The sort expression.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or the expression is null.</exception>
    public static OverClause OrderByDesc(this OverClause window, ScalarExpression expression) => AddSort(window, expression, SortOrder.Descending, nameof(expression));

    /// <summary><c>ORDER BY column DESC</c> inside the window. Appends to the window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="column">The column name.</param>
    /// <returns>The same window.</returns>
    /// <exception cref="ArgumentNullException">The window or the name is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    public static OverClause OrderByDesc(this OverClause window, string column)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddSort(window, Sql.ColumnNamed(column, nameof(column)), SortOrder.Descending, nameof(column));
    }

    private static OverClause AddSort(OverClause window, ScalarExpression expression, SortOrder order, string paramName)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(expression, paramName);
        window.OrderByClause ??= new OrderByClause();
        window.OrderByClause.OrderByElements.Add(new ExpressionWithSortOrder { Expression = expression, SortOrder = order });
        return window;
    }
}
