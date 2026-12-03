using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>The SELECT, subquery and EXISTS factories.</summary>
public static partial class Sql
{
    /// <summary>A <c>SELECT</c> of named columns, such as <c>e.name</c>. <c>*</c> and <c>q.*</c> become star items.</summary>
    /// <param name="columns">Column names, not SQL text. Use <see cref="Expr"/> or <see cref="Func"/> for expressions.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is null, or a name in it is null.</exception>
    /// <exception cref="ArgumentException">A name is not a plain name, or no name is given.</exception>
    public static SelectStatement Select(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        return NewSelect(columns.Select(c => SelectItems.FromName(c, nameof(columns))).ToList(), nameof(columns));
    }

    /// <summary>A <c>SELECT</c> of expressions, such as <c>Sql.Col("e.sal").Times(Sql.Lit(12))</c>. <see cref="Star()"/> becomes a star item.</summary>
    /// <param name="expressions">The select list, in order.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expressions"/> is null, or an expression in it is null.</exception>
    /// <exception cref="ArgumentException">No expression is given.</exception>
    public static SelectStatement Select(params ScalarExpression[] expressions)
    {
        ArgumentNullException.ThrowIfNull(expressions);
        if (expressions.Any(e => e is null)) throw new ArgumentNullException(nameof(expressions), "A select item is null.");
        return NewSelect(expressions.Select(SelectItems.FromExpression).ToList(), nameof(expressions));
    }

    /// <summary>A <c>SELECT</c> of ready-made select items, such as <c>Sql.Col("a").As("x")</c>. The nodes are used as given.</summary>
    /// <param name="items">The select list, in order.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null, or an item in it is null.</exception>
    /// <exception cref="ArgumentException">No item is given.</exception>
    public static SelectStatement Select(params SelectElement[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Any(i => i is null)) throw new ArgumentNullException(nameof(items), "A select item is null.");
        return NewSelect([.. items], nameof(items));
    }

    /// <summary>
    /// A <c>SELECT</c> whose items are a mix of expressions and select elements, such as
    /// <c>Sql.Select(Sql.Col("e.name"), Sql.Col("e.sal").Times(Sql.Lit(12)).As("annual"))</c>. Each expression is converted as
    /// <see cref="Select(ScalarExpression[])"/> converts it, and each select element is used as given. Calls with only expressions or only
    /// elements still bind to those overloads.
    /// </summary>
    /// <param name="items">The select list, in order: each a <see cref="ScalarExpression"/> or a <see cref="SelectElement"/>.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException">The array or an item is null.</exception>
    /// <exception cref="ArgumentException">An item is neither an expression nor a select element, or no item is given.</exception>
    public static SelectStatement Select(params TSqlFragment[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Any(i => i is null)) throw new ArgumentNullException(nameof(items), "A select item is null.");
        var list = new List<SelectElement>(items.Length);
        foreach (var node in items)
        {
            list.Add(node switch
            {
                SelectElement element => element,
                ScalarExpression expression => SelectItems.FromExpression(expression),
                _ => throw new ArgumentException(
                    $"A select item must be an expression or a select element, not a {node.GetType().Name}.", nameof(items)),
            });
        }

        return NewSelect(list, nameof(items));
    }

    /// <summary>A table name for <see cref="SelectExtensions.From(SelectStatement, TableReference)"/> and the join builders, such as <c>dbo.Assets</c>.</summary>
    /// <param name="name">The table name, one to four dotted parts.</param>
    /// <returns>A new <see cref="NamedTableReference"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain dotted name.</exception>
    public static NamedTableReference Table(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SelectExtensions.NamedTable(name, null);
    }

    /// <summary>A table name with an alias, such as <c>dbo.Assets a</c>.</summary>
    /// <param name="name">The table name.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <returns>A new <see cref="NamedTableReference"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name, or the alias is an unquoted reserved word.</exception>
    public static NamedTableReference Table(string name, string alias)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(alias);
        return SelectExtensions.NamedTable(name, alias);
    }

    /// <summary>A scalar subquery, such as <c>(SELECT MAX(x) FROM t)</c>. The query's body is used as given.</summary>
    /// <param name="query">The query. It must not have a WITH clause.</param>
    /// <returns>A new <see cref="ScalarSubquery"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="ArgumentException">The query has a WITH clause, or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE), or FOR BROWSE, which a subquery cannot have.</exception>
    public static ScalarSubquery Subquery(SelectStatement query) => SubqueryOf(query, nameof(query));

    /// <summary><c>EXISTS (SELECT ...)</c>. The query's body is used as given.</summary>
    /// <param name="query">The query. It must not have a WITH clause.</param>
    /// <returns>A new <see cref="ExistsPredicate"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="ArgumentException">The query has a WITH clause, or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE), or FOR BROWSE, which a subquery cannot have.</exception>
    public static BooleanExpression Exists(SelectStatement query) => new ExistsPredicate { Subquery = SubqueryOf(query, nameof(query)) };

    /// <summary>A scalar subquery around a query's body. Shared by the subquery, IN and EXISTS builders.</summary>
    internal static ScalarSubquery SubqueryOf(SelectStatement query, string paramName)
    {
        ArgumentNullException.ThrowIfNull(query, paramName);
        if (query.WithCtesAndXmlNamespaces is { CommonTableExpressions.Count: > 0 })
            throw new ArgumentException("A subquery cannot have a WITH clause. Use the query without With, or build the WITH outside the subquery.", paramName);
        if (DroppedClause(query) is { } clause)
            throw new ArgumentException(
                $"A subquery cannot take a query with {clause}: a subquery has no place for it, and dropping it would change the query.", paramName);
        if (IsNestedOrderBy(query.QueryExpression))
            throw new ArgumentException("A subquery cannot have ORDER BY unless it also has TOP or OFFSET: SQL Server rejects it (Msg 1033).", paramName);
        if (IsNestedForBrowse(query.QueryExpression))
            throw new ArgumentException("A subquery cannot have FOR BROWSE: SQL Server rejects it in a subquery (Msg 176).", paramName);
        return new ScalarSubquery { QueryExpression = query.QueryExpression };
    }

    /// <summary>
    /// True when a query body has ORDER BY without TOP or OFFSET. SQL Server rejects that in a subquery, a derived table and a CTE (Msg 1033),
    /// but accepts it at the top level.
    /// </summary>
    internal static bool IsNestedOrderBy(QueryExpression? body) =>
        body is { OrderByClause: not null, OffsetClause: null } && body is not QuerySpecification { TopRowFilter: not null };

    /// <summary>
    /// True when a query body has FOR BROWSE. SQL Server rejects it in a subquery, a derived table, a CTE and on either side of a set operation.
    /// The clause is on the body, a query block or a set operation (<see cref="QueryExpression.ForClause"/>), so the check reads that. FOR XML and
    /// FOR JSON are not covered: SQL Server accepts them in a subquery.
    /// </summary>
    internal static bool IsNestedForBrowse(QueryExpression? body) => body?.ForClause is BrowseForClause;

    /// <summary>
    /// The name of the first statement-level clause of a query that a builder keeping only its <see cref="SelectStatement.QueryExpression"/> would
    /// drop, or null when there is none. A builder that takes a query calls this and refuses rather than dropping the clause. It covers every
    /// member of <see cref="SelectStatement"/> other than <c>QueryExpression</c> that carries content: the WITH clause (its CTEs, its XMLNAMESPACES
    /// and its CHANGE_TRACKING_CONTEXT), the OPTION hints, COMPUTE, and SELECT INTO with its filegroup. ORDER BY, OFFSET and FOR XML live on the
    /// query body, so they are kept and are not reported here. Only the first clause in this order is named.
    /// </summary>
    internal static string? DroppedClause(SelectStatement query)
    {
        var with = query.WithCtesAndXmlNamespaces;
        if (with is not null)
        {
            if (with.CommonTableExpressions.Count > 0) return "WITH";
            if (with.XmlNamespaces is not null) return "WITH XMLNAMESPACES";
            if (with.ChangeTrackingContext is not null) return "WITH CHANGE_TRACKING_CONTEXT";
        }

        if (query.OptimizerHints.Count > 0) return "OPTION (...)";
        if (query.ComputeClauses.Count > 0) return "COMPUTE";
        if (query.Into is not null) return "INTO";
        if (query.On is not null) return "ON filegroup";
        return null;
    }

    private static SelectStatement NewSelect(List<SelectElement> items, string paramName)
    {
        if (items.Count == 0) throw new ArgumentException("A SELECT list needs at least one item.", paramName);
        var query = new QuerySpecification();
        foreach (var item in items) query.SelectElements.Add(item);
        return new SelectStatement { QueryExpression = query };
    }
}

/// <summary>Turns select-list names and expressions into select elements, the way the parser builds them.</summary>
internal static class SelectItems
{
    /// <summary>
    /// A name item: <c>*</c> is a plain star, <c>q.*</c> a qualified star, and anything else a column reference read by <see cref="Names"/>
    /// with the reserved-word rule.
    /// </summary>
    internal static SelectElement FromName(string name, string paramName)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);
        var text = name.Trim();
        if (text == "*") return new SelectStarExpression();
        var dot = text.LastIndexOf('.');
        if (dot >= 0 && text[(dot + 1)..].Trim() == "*")
        {
            var qualifier = Names.Parse(text[..dot], paramName, Names.MaxParts - 1);
            foreach (var part in qualifier)
            {
                if (part.QuoteType == QuoteType.NotQuoted) ReservedWords.Check(part.Value, paramName);
            }

            return new SelectStarExpression { Qualifier = Qualifier(qualifier) };
        }

        return new SelectScalarExpression { Expression = Sql.ColumnNamed(name, paramName) };
    }

    /// <summary>An expression item. A wildcard column such as <c>Sql.Star()</c> becomes a star item, as the parser builds it.</summary>
    internal static SelectElement FromExpression(ScalarExpression expression) => expression switch
    {
        ColumnReferenceExpression { ColumnType: ColumnType.Wildcard } star => new SelectStarExpression
        {
            Qualifier = star.MultiPartIdentifier is null || star.MultiPartIdentifier.Identifiers.Count == 0
                ? null
                : Qualifier(star.MultiPartIdentifier.Identifiers.Select(Names.CopyIdentifier).ToList()),
        },
        _ => new SelectScalarExpression { Expression = expression },
    };

    private static MultiPartIdentifier Qualifier(IEnumerable<Identifier> parts)
    {
        var multi = new MultiPartIdentifier();
        foreach (var part in parts) multi.Identifiers.Add(part);
        return multi;
    }
}
