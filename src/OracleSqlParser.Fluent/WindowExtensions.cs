namespace OracleSqlParser.Fluent;

/// <summary>
/// Clause builders for <see cref="WindowSpec"/>, the window of an <c>OVER</c> clause. Each method appends to the window in place
/// and returns it, so calls chain. Build a window with <see cref="Sql.Window"/>, then attach it with
/// <see cref="FunctionExtensions.Over(FunctionCall, WindowSpec)"/>. A method that throws leaves the window unchanged.
/// </summary>
/// <remarks>
/// Window frames (<c>ROWS</c> or <c>RANGE</c>) and named windows are not built here. A window that names another window cannot
/// take <c>PARTITION BY</c> or <c>ORDER BY</c>, so those methods refuse it.
/// </remarks>
public static class WindowExtensions
{
    /// <summary><c>PARTITION BY</c>, appending the expressions to any existing partition list.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="expressions">The partitioning expressions, in order.</param>
    /// <exception cref="ArgumentException">No expression is given.</exception>
    /// <exception cref="ArgumentNullException">An expression is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    public static WindowSpec PartitionBy(this WindowSpec window, params Expression[] expressions)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(expressions);
        if (expressions.Length == 0) throw new ArgumentException("PARTITION BY needs at least one expression.", nameof(expressions));
        if (expressions.Any(e => e is null)) throw new ArgumentNullException(nameof(expressions), "A partitioning expression is null.");
        RejectNamed(window, "PartitionBy");
        window.PartitionBy ??= new PartitionByClause { Items = [] };
        window.PartitionBy.Items.AddRange(expressions);
        return window;
    }

    /// <summary><c>PARTITION BY</c> over columns given as names, appending to any existing partition list.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <exception cref="ArgumentException">No name is given, or a name is not a plain name.</exception>
    /// <exception cref="ArgumentNullException">A name is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static WindowSpec PartitionBy(this WindowSpec window, params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0) throw new ArgumentException("PARTITION BY needs at least one column.", nameof(columns));
        if (columns.Any(c => c is null)) throw new ArgumentNullException(nameof(columns), "A column name is null.");
        return PartitionBy(window, columns.Select(c => (Expression)Sql.ExpressionColumn(c, nameof(columns))).ToArray());
    }

    /// <summary>Appends an ascending sort key to the window's <c>ORDER BY</c>.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    public static WindowSpec OrderBy(this WindowSpec window, Expression expression) =>
        AddOrderItem(window, expression, descending: false, nulls: null);

    /// <summary>Appends an ascending sort key to the window's <c>ORDER BY</c>, with an explicit nulls ordering.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="expression"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    public static WindowSpec OrderBy(this WindowSpec window, Expression expression, NullsOrdering nulls) =>
        AddOrderItem(window, expression, descending: false, nulls);

    /// <summary>Appends a descending sort key to the window's <c>ORDER BY</c>.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="expression"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    public static WindowSpec OrderByDesc(this WindowSpec window, Expression expression) =>
        AddOrderItem(window, expression, descending: true, nulls: null);

    /// <summary>Appends a descending sort key to the window's <c>ORDER BY</c>, with an explicit nulls ordering.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="expression"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    public static WindowSpec OrderByDesc(this WindowSpec window, Expression expression, NullsOrdering nulls) =>
        AddOrderItem(window, expression, descending: true, nulls);

    /// <summary>Appends an ascending sort column, given as a name, to the window's <c>ORDER BY</c>.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="column"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static WindowSpec OrderBy(this WindowSpec window, string column)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(window, Sql.ExpressionColumn(column, nameof(column)), descending: false, nulls: null);
    }

    /// <summary>Appends an ascending sort column, given as a name, with an explicit nulls ordering.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="column"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static WindowSpec OrderBy(this WindowSpec window, string column, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(window, Sql.ExpressionColumn(column, nameof(column)), descending: false, nulls);
    }

    /// <summary>Appends a descending sort column, given as a name, to the window's <c>ORDER BY</c>.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="column"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static WindowSpec OrderByDesc(this WindowSpec window, string column)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(window, Sql.ExpressionColumn(column, nameof(column)), descending: true, nulls: null);
    }

    /// <summary>Appends a descending sort column, given as a name, with an explicit nulls ordering.</summary>
    /// <param name="window">The window to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="column"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The window is a named window.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static WindowSpec OrderByDesc(this WindowSpec window, string column, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(window, Sql.ExpressionColumn(column, nameof(column)), descending: true, nulls);
    }

    private static WindowSpec AddOrderItem(WindowSpec window, Expression expression, bool descending, NullsOrdering? nulls)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(expression);
        RejectNamed(window, "OrderBy");
        window.OrderBy ??= new OrderByClause();
        window.OrderBy.Items.Add(new OrderByItem { Expression = expression, Descending = descending, Nulls = nulls });
        return window;
    }

    private static void RejectNamed(WindowSpec window, string member)
    {
        if (window.Name is not null)
            throw new InvalidOperationException(
                $"{member} cannot be added to a named window, such as OVER (w), because the clause would follow the window name. " +
                "Build the window inline instead.");
    }
}
