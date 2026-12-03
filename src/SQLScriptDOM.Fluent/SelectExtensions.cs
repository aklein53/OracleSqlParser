using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Edits on a <c>SELECT</c>. Each method changes the statement's outer query block in place and returns it. A method throws, and leaves the
/// statement unchanged, when the body is not a query block (a UNION, say) or when the change would give SQL Server 2019 invalid SQL.
/// </summary>
/// <remarks>
/// Joins attach to the last item of <c>FROM</c>, as in Oracle Fluent, so <c>LeftJoin</c> after a join extends that join. <c>AndWhere</c>,
/// <c>OrWhere</c>, <c>AndHaving</c> and <c>OrHaving</c> group an existing condition in parentheses where it needs them. <c>GroupBy</c>
/// and <c>OrderBy</c> append. <c>Where</c> and <c>Having</c> replace.
/// <para>
/// A method that attaches a caller's condition, expression, query or table reference to the statement refuses it at the call when it contains
/// itself or the statement's query, with <see cref="InvalidOperationException"/>. The <c>Can*</c> predicate of such a method reports the same refusal.
/// Null arguments are refused first, in parameter order, with <see cref="ArgumentNullException"/> naming the parameter.
/// </para>
/// </remarks>
public static class SelectExtensions
{
    // ---- FROM and joins ----

    /// <summary>Adds a table to <c>FROM</c>, such as <c>dbo.Assets</c>. Appends to the FROM list.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name, one to four dotted parts.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain dotted name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement From(this SelectStatement statement, string table)
    {
        Refuse(CheckFromName(statement, table));
        return AddFrom(statement, NamedTable(table, null), "From");
    }

    /// <summary>
    /// Whether <see cref="From(SelectStatement, string)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    public static bool CanFrom(this SelectStatement statement, string table, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckFromName(statement, table), out reason);

    /// <summary>Adds an aliased table to <c>FROM</c>, such as <c>dbo.Assets a</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name, or the alias is a reserved word.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement From(this SelectStatement statement, string table, string alias)
    {
        Refuse(CheckFromAliased(statement, table, alias));
        return AddFrom(statement, NamedTable(table, alias), "From");
    }

    /// <summary>
    /// Whether <see cref="From(SelectStatement, string, string)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the alias is null.</exception>
    public static bool CanFrom(this SelectStatement statement, string table, string alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckFromAliased(statement, table, alias), out reason);

    /// <summary>Adds a table reference to <c>FROM</c>, such as a derived table from <see cref="AsDerivedTable(SelectStatement, string)"/>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table reference. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block. Or the table reference contains itself, or contains <paramref name="statement"/>.</exception>
    public static SelectStatement From(this SelectStatement statement, TableReference table)
    {
        Refuse(CheckFromTable(statement, table));
        return AddFrom(statement, table, "From");
    }

    /// <summary>
    /// Whether <see cref="From(SelectStatement, TableReference)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The table reference. It is used as given.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    public static bool CanFrom(this SelectStatement statement, TableReference table, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckFromTable(statement, table), out reason);

    /// <summary>Adds a derived table to <c>FROM</c>, such as <c>(SELECT ...) s</c>. The query is copied.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="subquery">The query. It must not have a WITH clause, or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...).</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the subquery or the alias is null.</exception>
    /// <exception cref="InvalidOperationException">The subquery has a WITH clause or another statement-level clause that would be dropped, or FOR BROWSE, or the body is not a query block. Or the subquery contains itself, or contains <paramref name="statement"/>.</exception>
    public static SelectStatement From(this SelectStatement statement, SelectStatement subquery, string alias)
    {
        Refuse(CheckFromDerived(statement, subquery, alias));
        return AddFrom(statement, Derive(subquery, AliasOf(alias)), "From");
    }

    /// <summary>
    /// Whether <see cref="From(SelectStatement, SelectStatement, string)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// The refusals are the ones <see cref="AsDerivedTable(SelectStatement, string)"/> gives, which is why the reason may name AsDerivedTable.
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="subquery">The query. It is not changed.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the subquery or the alias is null.</exception>
    public static bool CanFrom(this SelectStatement statement, SelectStatement subquery, string alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckFromDerived(statement, subquery, alias), out reason);

    /// <summary>Adds an inner join to the last FROM item: <c>JOIN table ON on</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The joined table reference. It is used as given.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to, or the body is not a query block.</exception>
    public static SelectStatement Join(this SelectStatement statement, TableReference table, BooleanExpression on) =>
        AddQualifiedJoin(statement, table, on, QualifiedJoinType.Inner, "Join");

    /// <summary>Adds an inner join to a named table: <c>JOIN table ON on</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement Join(this SelectStatement statement, string table, BooleanExpression on)
    {
        Refuse(CheckNamedJoin(statement, table, on, "Join"));
        return AddQualifiedJoin(statement, NamedTable(table, null), on, QualifiedJoinType.Inner, "Join");
    }

    /// <summary>Adds an inner join to an aliased table: <c>JOIN table alias ON on</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement Join(this SelectStatement statement, string table, string alias, BooleanExpression on)
    {
        Refuse(CheckAliasedJoin(statement, table, alias, on, "Join"));
        return AddQualifiedJoin(statement, NamedTable(table, alias), on, QualifiedJoinType.Inner, "Join");
    }

    /// <summary>Adds a left outer join to the last FROM item: <c>LEFT JOIN table ON on</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The joined table reference. It is used as given.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, TableReference table, BooleanExpression on) =>
        AddQualifiedJoin(statement, table, on, QualifiedJoinType.LeftOuter, "LeftJoin");

    /// <summary>
    /// Whether <see cref="LeftJoin(SelectStatement, TableReference, BooleanExpression)"/> would succeed with these arguments. It changes nothing, and returns
    /// false exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The joined table reference.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, TableReference table, BooleanExpression on, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckQualifiedJoin(statement, table, on, "LeftJoin"), out reason);

    /// <summary>Adds a left outer join to a named table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, string table, BooleanExpression on)
    {
        Refuse(CheckNamedJoin(statement, table, on, "LeftJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, null), on, QualifiedJoinType.LeftOuter, "LeftJoin");
    }

    /// <summary>
    /// Whether <see cref="LeftJoin(SelectStatement, string, BooleanExpression)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, string table, BooleanExpression on, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckNamedJoin(statement, table, on, "LeftJoin"), out reason);

    /// <summary>Adds a left outer join to an aliased table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, string table, string alias, BooleanExpression on)
    {
        Refuse(CheckAliasedJoin(statement, table, alias, on, "LeftJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, alias), on, QualifiedJoinType.LeftOuter, "LeftJoin");
    }

    /// <summary>
    /// Whether <see cref="LeftJoin(SelectStatement, string, string, BooleanExpression)"/> would succeed with these arguments. It changes nothing, and returns
    /// false exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, string table, string alias, BooleanExpression on, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAliasedJoin(statement, table, alias, on, "LeftJoin"), out reason);

    /// <summary>Adds a right outer join to the last FROM item.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The joined table reference. It is used as given.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, TableReference table, BooleanExpression on) =>
        AddQualifiedJoin(statement, table, on, QualifiedJoinType.RightOuter, "RightJoin");

    /// <summary>Adds a right outer join to a named table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, string table, BooleanExpression on)
    {
        Refuse(CheckNamedJoin(statement, table, on, "RightJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, null), on, QualifiedJoinType.RightOuter, "RightJoin");
    }

    /// <summary>Adds a right outer join to an aliased table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, string table, string alias, BooleanExpression on)
    {
        Refuse(CheckAliasedJoin(statement, table, alias, on, "RightJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, alias), on, QualifiedJoinType.RightOuter, "RightJoin");
    }

    /// <summary>Adds a full outer join to the last FROM item.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The joined table reference. It is used as given.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, TableReference table, BooleanExpression on) =>
        AddQualifiedJoin(statement, table, on, QualifiedJoinType.FullOuter, "FullJoin");

    /// <summary>Adds a full outer join to a named table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, string table, BooleanExpression on)
    {
        Refuse(CheckNamedJoin(statement, table, on, "FullJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, null), on, QualifiedJoinType.FullOuter, "FullJoin");
    }

    /// <summary>Adds a full outer join to an aliased table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, string table, string alias, BooleanExpression on)
    {
        Refuse(CheckAliasedJoin(statement, table, alias, on, "FullJoin"));
        return AddQualifiedJoin(statement, NamedTable(table, alias), on, QualifiedJoinType.FullOuter, "FullJoin");
    }

    /// <summary>Adds a cross join to the last FROM item: <c>CROSS JOIN table</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The joined table reference. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, TableReference table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        // The table is added to the statement's query block, so it must not contain itself or that block (the same rule as the other joins).
        Refuse(Validation.CycleRefusal(table, statement.QueryExpression));
        return AddCrossJoin(statement, table, "CrossJoin");
    }

    /// <summary>Adds a cross join to a named table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, string table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        return AddCrossJoin(statement, NamedTable(table, null), "CrossJoin");
    }

    /// <summary>Adds a cross join to an aliased table.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The table or alias is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">There is no FROM item to join to.</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        return AddCrossJoin(statement, NamedTable(table, alias), "CrossJoin");
    }

    // ---- WHERE and HAVING ----

    /// <summary>Sets the <c>WHERE</c> condition, replacing any earlier one.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement Where(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "Where"));
        QueryBlock(statement, "Where").WhereClause = new WhereClause { SearchCondition = condition };
        return statement;
    }

    /// <summary>Adds a condition to <c>WHERE</c> with AND, grouping an earlier OR in parentheses.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition to add.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AndWhere(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "AndWhere"));
        var query = QueryBlock(statement, "AndWhere");
        query.WhereClause = new WhereClause { SearchCondition = Conditions.And(query.WhereClause?.SearchCondition, condition) };
        return statement;
    }

    /// <summary>Adds a condition to <c>WHERE</c> with OR, grouping an earlier AND or OR in parentheses where needed.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition to add.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrWhere(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "OrWhere"));
        var query = QueryBlock(statement, "OrWhere");
        query.WhereClause = new WhereClause { SearchCondition = Conditions.Or(query.WhereClause?.SearchCondition, condition) };
        return statement;
    }

    /// <summary>Removes the <c>WHERE</c> clause.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement RemoveWhere(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        QueryBlock(statement, "RemoveWhere").WhereClause = null;
        return statement;
    }

    /// <summary>
    /// Whether <see cref="GroupBy(SelectStatement, string[])"/> would succeed with these names. It changes nothing, and returns false exactly when the method
    /// would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>). The names are an
    /// array here, not <c>params</c>, since a trailing <c>out</c> parameter must come last: pass an array.
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or a name is null.</exception>
    public static bool CanGroupBy(this SelectStatement statement, string[] columns, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckGroupByNames(statement, columns), out reason);

    /// <summary>Appends grouping columns to <c>GROUP BY</c>, creating the clause if needed.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or a name is null.</exception>
    /// <exception cref="ArgumentException">The array is empty, or a name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement GroupBy(this SelectStatement statement, params string[] columns)
    {
        Refuse(CheckGroupByNames(statement, columns));
        var expressions = columns.Select(c => (ScalarExpression)Sql.ColumnNamed(c, nameof(columns))).ToArray();
        return GroupBy(statement, expressions);
    }

    /// <summary>Appends grouping expressions to <c>GROUP BY</c>, creating the clause if needed. The nodes are used as given, so one node may appear in the select list and here.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expressions">The grouping expressions, in order.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or an expression is null.</exception>
    /// <exception cref="ArgumentException">The array is empty.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement GroupBy(this SelectStatement statement, params ScalarExpression[] expressions)
    {
        Refuse(CheckGroupByExpressions(statement, expressions));
        var query = QueryBlock(statement, "GroupBy");
        query.GroupByClause ??= new GroupByClause();
        foreach (var expression in expressions)
            query.GroupByClause.GroupingSpecifications.Add(new ExpressionGroupingSpecification { Expression = expression });
        return statement;
    }

    /// <summary>
    /// Whether <see cref="GroupBy(SelectStatement, ScalarExpression[])"/> would succeed with these expressions. It changes nothing, and returns false exactly
    /// when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// The expressions are an array here, not <c>params</c>: pass an array.
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="expressions">The grouping expressions.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or an expression is null.</exception>
    public static bool CanGroupBy(this SelectStatement statement, ScalarExpression[] expressions, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckGroupByExpressions(statement, expressions), out reason);

    /// <summary>Sets the <c>HAVING</c> condition, replacing any earlier one.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement Having(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "Having"));
        QueryBlock(statement, "Having").HavingClause = new HavingClause { SearchCondition = condition };
        return statement;
    }

    /// <summary>Adds a condition to <c>HAVING</c> with AND.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition to add.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AndHaving(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "AndHaving"));
        var query = QueryBlock(statement, "AndHaving");
        query.HavingClause = new HavingClause { SearchCondition = Conditions.And(query.HavingClause?.SearchCondition, condition) };
        return statement;
    }

    /// <summary>Adds a condition to <c>HAVING</c> with OR.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="condition">The condition to add.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the condition is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrHaving(this SelectStatement statement, BooleanExpression condition)
    {
        Refuse(CheckCondition(statement, condition, "OrHaving"));
        var query = QueryBlock(statement, "OrHaving");
        query.HavingClause = new HavingClause { SearchCondition = Conditions.Or(query.HavingClause?.SearchCondition, condition) };
        return statement;
    }

    /// <summary>Removes the <c>HAVING</c> clause.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement RemoveHaving(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        QueryBlock(statement, "RemoveHaving").HavingClause = null;
        return statement;
    }

    // ---- ORDER BY and row limits ----

    /// <summary>Appends an ascending sort key to <c>ORDER BY</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="column">The column name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the name is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, string column)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddSort(statement, Sql.ColumnNamed(column, nameof(column)), SortOrder.NotSpecified, "OrderBy");
    }

    /// <summary>Appends an ascending sort key to <c>ORDER BY</c>, given as an expression.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expression">The sort expression.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, ScalarExpression expression)
    {
        Refuse(CheckSortExpression(statement, expression));
        return AddSort(statement, expression, SortOrder.NotSpecified, "OrderBy");
    }

    /// <summary>Appends a descending sort key to <c>ORDER BY</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="column">The column name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the name is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, string column)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddSort(statement, Sql.ColumnNamed(column, nameof(column)), SortOrder.Descending, "OrderByDesc");
    }

    /// <summary>Appends a descending sort key to <c>ORDER BY</c>, given as an expression.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expression">The sort expression.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, ScalarExpression expression)
    {
        Refuse(CheckSortExpression(statement, expression));
        return AddSort(statement, expression, SortOrder.Descending, "OrderByDesc");
    }

    /// <summary>
    /// Removes <c>ORDER BY</c>, from a query block or from a set operation. It is refused when the query has <c>OFFSET</c> or any <c>TOP</c> (plain,
    /// PERCENT or WITH TIES): removing the order changes which rows a row limit returns. BrM's rule is "remove ORDER BY unless the template has TOP or
    /// OFFSET", so the caller checks for those before calling this.
    /// </summary>
    /// <param name="statement">The statement to change.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">The query has OFFSET or TOP.</exception>
    public static SelectStatement RemoveOrderBy(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var body = Body(statement, "RemoveOrderBy");
        if (body.OffsetClause is not null)
            throw new InvalidOperationException("RemoveOrderBy cannot remove ORDER BY from a query with OFFSET: SQL Server requires ORDER BY for OFFSET.");
        if (body is QuerySpecification { TopRowFilter: not null })
            throw new InvalidOperationException("RemoveOrderBy cannot remove ORDER BY from a query with TOP: removing the order changes which rows TOP returns.");
        body.OrderByClause = null;
        return statement;
    }

    /// <summary><c>TOP n</c>. It refuses to combine with OFFSET, which SQL Server also refuses.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="n">The number of rows, zero or more.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="n"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The query has OFFSET, or the body is not a query block.</exception>
    public static SelectStatement Top(this SelectStatement statement, long n)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), n, "TOP needs a row count of zero or more.");
        return SetTop(statement, Sql.Lit(n), percent: false, "Top");
    }

    /// <summary><c>TOP (expression)</c>. The expression is used as given.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="rows">The number of rows.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="InvalidOperationException">The query has OFFSET, or the body is not a query block.</exception>
    public static SelectStatement Top(this SelectStatement statement, ScalarExpression rows)
    {
        Refuse(CheckRowExpression(statement, rows, nameof(rows)));
        return SetTop(statement, rows, percent: false, "Top");
    }

    /// <summary><c>TOP n PERCENT</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="n">The percentage, from 0 to 100.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="n"/> is outside 0 to 100.</exception>
    /// <exception cref="InvalidOperationException">The query has OFFSET, or the body is not a query block.</exception>
    public static SelectStatement TopPercent(this SelectStatement statement, decimal n)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (n < 0 || n > 100) throw new ArgumentOutOfRangeException(nameof(n), n, "TOP PERCENT needs a percentage from 0 to 100.");
        return SetTop(statement, Sql.Lit(n), percent: true, "TopPercent");
    }

    /// <summary><c>TOP (expression) PERCENT</c>. The expression is used as given; the 0 to 100 range is not checked.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="percent">The percentage expression.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="InvalidOperationException">The query has OFFSET, or the body is not a query block.</exception>
    public static SelectStatement TopPercent(this SelectStatement statement, ScalarExpression percent)
    {
        Refuse(CheckRowExpression(statement, percent, nameof(percent)));
        return SetTop(statement, percent, percent: true, "TopPercent");
    }

    /// <summary><c>TOP n WITH TIES</c>, which needs both TOP and ORDER BY on the query.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">There is no TOP or no ORDER BY, or the body is not a query block.</exception>
    public static SelectStatement WithTies(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var query = QueryBlock(statement, "WithTies");
        if (query.TopRowFilter is null) throw new InvalidOperationException("WithTies needs TOP: call Top or TopPercent first.");
        if (query.OrderByClause is null) throw new InvalidOperationException("WithTies needs ORDER BY: SQL Server rejects TOP ... WITH TIES without it.");
        query.TopRowFilter.WithTies = true;
        return statement;
    }

    /// <summary><c>OFFSET n ROWS</c>. SQL Server requires ORDER BY and does not allow TOP with it, so both are checked here.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="rows">The number of rows to skip, zero or more.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">There is no ORDER BY, the query has TOP, or the body is not a query block.</exception>
    public static SelectStatement Offset(this SelectStatement statement, long rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), rows, "OFFSET needs a row count of zero or more (Msg 10742).");
        return SetOffset(statement, Sql.Lit(rows), "Offset");
    }

    /// <summary>
    /// <c>OFFSET expression ROWS</c>. A literal is checked as the number overload checks it. A column is refused (Msg 4115). Other expressions, such as
    /// a variable or a parameter, are used as given.
    /// </summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="rows">The number of rows to skip.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="ArgumentException">The row count is a column, or a literal that is not an integer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The row count is a negative integer literal.</exception>
    /// <exception cref="InvalidOperationException">There is no ORDER BY, the query has TOP, or the body is not a query block.</exception>
    public static SelectStatement Offset(this SelectStatement statement, ScalarExpression rows)
    {
        Refuse(CheckRowExpression(statement, rows, nameof(rows)));
        CheckRowCountLiteral(rows, fetch: false, nameof(rows));
        return SetOffset(statement, rows, "Offset");
    }

    /// <summary><c>FETCH FIRST n ROWS ONLY</c>. It needs an OFFSET clause, which SQL Server requires before FETCH. ScriptDom prints the clause as FETCH NEXT, which reads back the same.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="rows">The number of rows, one or more: SQL Server rejects zero.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> is less than one.</exception>
    /// <exception cref="InvalidOperationException">There is no OFFSET, or the body is not a query block.</exception>
    public static SelectStatement FetchFirst(this SelectStatement statement, long rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (rows < 1) throw new ArgumentOutOfRangeException(nameof(rows), rows, "FETCH FIRST needs a row count of one or more (Msg 10744).");
        return SetFetch(statement, Sql.Lit(rows), "FetchFirst");
    }

    /// <summary>
    /// <c>FETCH FIRST expression ROWS ONLY</c>. A literal is checked as the number overload checks it. A column is refused (Msg 4115). Other expressions are used as given.
    /// </summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="rows">The number of rows to return.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="ArgumentException">The row count is a column, or a literal that is not an integer.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The row count is a literal below one.</exception>
    /// <exception cref="InvalidOperationException">There is no OFFSET, or the body is not a query block.</exception>
    public static SelectStatement FetchFirst(this SelectStatement statement, ScalarExpression rows)
    {
        Refuse(CheckRowExpression(statement, rows, nameof(rows)));
        CheckRowCountLiteral(rows, fetch: true, nameof(rows));
        return SetFetch(statement, rows, "FetchFirst");
    }

    // ---- select list ----

    /// <summary>Appends a select item: an expression, with <c>*</c> becoming a star item.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expression">The expression.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, ScalarExpression expression)
    {
        Refuse(CheckAddColumn(statement, expression));
        QueryBlock(statement, "AddColumn").SelectElements.Add(SelectItems.FromExpression(expression));
        return statement;
    }

    /// <summary>
    /// Whether <see cref="AddColumn(SelectStatement, ScalarExpression)"/> would succeed with these arguments. It changes nothing. It returns false exactly when
    /// the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/>, and <paramref name="reason"/> is that message.
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, ScalarExpression expression, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAddColumn(statement, expression), out reason);

    /// <summary>Appends a select item with an alias, such as <c>a.x AS total</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The alias is not a single name, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, ScalarExpression expression, string alias)
    {
        Refuse(CheckAddColumnAs(statement, expression, alias));
        return AddElement(statement, expression.As(alias), "AddColumn");
    }

    /// <summary>
    /// Whether <see cref="AddColumn(SelectStatement, ScalarExpression, string)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, ScalarExpression expression, string alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAddColumnAs(statement, expression, alias), out reason);

    /// <summary>Appends a select item with an alias given as an identifier.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias identifier. It is copied.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The alias does not read back as its value, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, ScalarExpression expression, Identifier alias)
    {
        Refuse(CheckAddColumnAs(statement, expression, alias));
        return AddElement(statement, expression.As(alias), "AddColumn");
    }

    /// <summary>
    /// Whether <see cref="AddColumn(SelectStatement, ScalarExpression, Identifier)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias identifier.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, ScalarExpression expression, Identifier alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAddColumnAs(statement, expression, alias), out reason);

    /// <summary>Appends a column by name, such as <c>e.name</c>, or a star such as <c>t.*</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="column">The column name, not SQL text.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the name is null.</exception>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, string column)
    {
        Refuse(CheckAddColumnName(statement, column));
        return AddElement(statement, SelectItems.FromName(column, nameof(column)), "AddColumn");
    }

    /// <summary>
    /// Whether <see cref="AddColumn(SelectStatement, string)"/> would succeed with this name. It changes nothing, and returns false exactly when the method
    /// would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="column">The column name, not SQL text.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the name is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, string column, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAddColumnName(statement, column), out reason);

    /// <summary>Appends columns by name, in order.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or a name is null.</exception>
    /// <exception cref="ArgumentException">A name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement AddColumns(this SelectStatement statement, params string[] columns)
    {
        Refuse(CheckAddColumns(statement, columns));
        var elements = columns.Select(c => SelectItems.FromName(c, nameof(columns))).ToList();
        var query = QueryBlock(statement, "AddColumns");
        foreach (var element in elements) query.SelectElements.Add(element);
        return statement;
    }

    /// <summary>
    /// Whether <see cref="AddColumns"/> would succeed with these names. It changes nothing, and returns false exactly when the method would throw
    /// <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>). The names are not a
    /// <c>params</c> array here, since a trailing <c>out</c> parameter must come last: pass an array.
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or a name is null.</exception>
    public static bool CanAddColumns(this SelectStatement statement, string[] columns, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAddColumns(statement, columns), out reason);

    /// <summary>Makes the query <c>SELECT DISTINCT</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    public static SelectStatement Distinct(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        QueryBlock(statement, "Distinct").UniqueRowFilter = UniqueRowFilter.Distinct;
        return statement;
    }

    // ---- CTEs and set operations ----

    /// <summary>Adds a common table expression, <c>WITH name AS (query)</c>, in front of the statement.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="name">The CTE name, a single name.</param>
    /// <param name="query">The query for the CTE. It is used as given, and must not have a WITH clause or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...).</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The name is not a single name, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The query has its own WITH clause, or another statement-level clause that would be dropped, or FOR BROWSE. Or the query contains itself, or contains <paramref name="statement"/>.</exception>
    public static SelectStatement With(this SelectStatement statement, string name, SelectStatement query)
    {
        Refuse(CheckWith(statement, name, query));
        var cte = new CommonTableExpression { ExpressionName = CteName(name), QueryExpression = query.QueryExpression };
        statement.WithCtesAndXmlNamespaces ??= new WithCtesAndXmlNamespaces();
        statement.WithCtesAndXmlNamespaces.CommonTableExpressions.Add(cte);
        return statement;
    }

    /// <summary>
    /// Whether <see cref="With(SelectStatement, string, SelectStatement)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The statement the method would change.</param>
    /// <param name="name">The CTE name, a single name.</param>
    /// <param name="query">The query for the CTE. It is not changed.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static bool CanWith(this SelectStatement statement, string name, SelectStatement query, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckWith(statement, name, query), out reason);

    /// <summary><c>statement UNION other</c>. Neither side may have ORDER BY or OFFSET, which SQL Server only allows after the whole union.</summary>
    /// <param name="statement">The statement to change: its query becomes the left side.</param>
    /// <param name="other">The right side. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the other query is null.</exception>
    /// <exception cref="InvalidOperationException">A side has ORDER BY, OFFSET, FOR BROWSE or a WITH clause, the other query has a statement-level clause that would be dropped (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), or the statement has no query.</exception>
    public static SelectStatement Union(this SelectStatement statement, SelectStatement other) =>
        AddSetOperation(statement, other, BinaryQueryExpressionType.Union, all: false, "Union");

    /// <summary><c>statement UNION ALL other</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="other">The right side. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the other query is null.</exception>
    /// <exception cref="InvalidOperationException">A side has ORDER BY, OFFSET, FOR BROWSE or a WITH clause, the other query has a statement-level clause that would be dropped (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), or the statement has no query.</exception>
    public static SelectStatement UnionAll(this SelectStatement statement, SelectStatement other) =>
        AddSetOperation(statement, other, BinaryQueryExpressionType.Union, all: true, "UnionAll");

    /// <summary><c>statement INTERSECT other</c>.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="other">The right side. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the other query is null.</exception>
    /// <exception cref="InvalidOperationException">A side has ORDER BY, OFFSET, FOR BROWSE or a WITH clause, the other query has a statement-level clause that would be dropped (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), or the statement has no query.</exception>
    public static SelectStatement Intersect(this SelectStatement statement, SelectStatement other) =>
        AddSetOperation(statement, other, BinaryQueryExpressionType.Intersect, all: false, "Intersect");

    /// <summary><c>statement EXCEPT other</c>. T-SQL's name for the set difference; Oracle Fluent calls it Minus.</summary>
    /// <param name="statement">The statement to change.</param>
    /// <param name="other">The right side. It is used as given.</param>
    /// <returns>The same statement.</returns>
    /// <exception cref="ArgumentNullException">The statement or the other query is null.</exception>
    /// <exception cref="InvalidOperationException">A side has ORDER BY, OFFSET, FOR BROWSE or a WITH clause, the other query has a statement-level clause that would be dropped (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), or the statement has no query.</exception>
    public static SelectStatement Except(this SelectStatement statement, SelectStatement other) =>
        AddSetOperation(statement, other, BinaryQueryExpressionType.Except, all: false, "Except");

    /// <summary>
    /// The query as a derived table, <c>(SELECT ...) alias</c>, for use in FROM. The query is copied, so the table shares no node with it.
    /// </summary>
    /// <param name="statement">The query to copy.</param>
    /// <param name="alias">The alias identifier. It is copied.</param>
    /// <returns>A new <see cref="QueryDerivedTable"/>.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias does not read back as its value, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH clause, which a derived table cannot print with, so the caller falls back to text. Or the query has a statement-level clause that a derived table cannot hold (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), which would be dropped. Or the query has FOR BROWSE, or contains itself.</exception>
    public static QueryDerivedTable AsDerivedTable(this SelectStatement statement, Identifier alias)
    {
        Refuse(CheckAsDerivedTableIdentifier(statement, alias));
        return Derive(statement, Names.CopyIdentifier(alias));
    }

    /// <summary>
    /// Whether <see cref="AsDerivedTable(SelectStatement, Identifier)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The query to copy. It is not changed.</param>
    /// <param name="alias">The alias identifier.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    public static bool CanAsDerivedTable(this SelectStatement statement, Identifier alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAsDerivedTableIdentifier(statement, alias), out reason);

    /// <summary>
    /// The query as a derived table, <c>(SELECT ...) alias</c>, for use in FROM. The query is copied, so the table shares no node with it.
    /// </summary>
    /// <param name="statement">The query to copy.</param>
    /// <param name="alias">The alias, a single name. An unquoted reserved word is refused.</param>
    /// <returns>A new <see cref="QueryDerivedTable"/>.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias is not a single name, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH clause, which a derived table cannot print with, so the caller falls back to text. Or the query has a statement-level clause that a derived table cannot hold (XMLNAMESPACES, OPTION, INTO, COMPUTE, ...), which would be dropped. Or the query has FOR BROWSE, or contains itself.</exception>
    public static QueryDerivedTable AsDerivedTable(this SelectStatement statement, string alias)
    {
        Refuse(CheckAsDerivedTableName(statement, alias));
        return Derive(statement, AliasOf(alias));
    }

    /// <summary>
    /// Whether <see cref="AsDerivedTable(SelectStatement, string)"/> would succeed with these arguments. It changes nothing, and returns false
    /// exactly when the method would throw <see cref="InvalidOperationException"/> or an <see cref="ArgumentException"/> (not <see cref="ArgumentNullException"/>).
    /// </summary>
    /// <param name="statement">The query to copy. It is not changed.</param>
    /// <param name="alias">The alias, a single name.</param>
    /// <param name="reason">The message of the exception the method would throw, when the result is false.</param>
    /// <returns>True when the method would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    public static bool CanAsDerivedTable(this SelectStatement statement, string alias, [NotNullWhen(false)] out string? reason) =>
        Verdict(CheckAsDerivedTableName(statement, alias), out reason);

    // ---- helpers ----

    // ---- checks ----
    // Each check returns the refusal its method throws, or null, and changes nothing. A method throws the refusal and the matching Can* predicate
    // reports it, so each rule is written once. A check runs its tests in the order the method runs them, so the same refusal comes first.

    /// <summary>Throws the refusal a check found, if there is one.</summary>
    private static void Refuse(Exception? refusal)
    {
        if (refusal is not null) throw refusal;
    }

    /// <summary>
    /// The result of a Can* predicate: true when the check found no refusal. A null argument is not a refusal of the statement, so it is thrown,
    /// as the method throws it.
    /// </summary>
    private static bool Verdict(Exception? refusal, [NotNullWhen(false)] out string? reason)
    {
        if (refusal is ArgumentNullException) throw refusal;
        if (refusal is null)
        {
            reason = null;
            return true;
        }

        reason = refusal.Message;
        return false;
    }

    /// <summary>Runs a helper that reports a bad argument by throwing, and returns that exception. A null argument is not caught.</summary>
    private static Exception? Attempt(Action helper)
    {
        try
        {
            helper();
            return null;
        }
        catch (ArgumentException refusal) when (refusal is not ArgumentNullException)
        {
            return refusal;
        }
    }

    /// <summary>The first refusal among the items, in order, or null when none is refused.</summary>
    private static Exception? FirstRefusal<T>(IEnumerable<T> items, Func<T, Exception?> check) =>
        items.Select(check).FirstOrDefault(refusal => refusal is not null);

    private static Exception? NullArgument(object? value, string paramName) => value is null ? new ArgumentNullException(paramName) : null;

    /// <summary>The refusal for a body that is not a query block, or null.</summary>
    private static Exception? NotQueryBlock(SelectStatement statement, string member) =>
        statement.QueryExpression is QuerySpecification
            ? null
            : new InvalidOperationException(
                $"{member} requires a query specification; the statement body is a {statement.QueryExpression?.GetType().Name ?? "null"}.");

    /// <summary>The refusal for a query with no FROM item to join to, or null.</summary>
    private static Exception? NoFromItem(QuerySpecification query, string member) =>
        query.FromClause is { TableReferences.Count: > 0 }
            ? null
            : new InvalidOperationException($"{member} needs a FROM item to join to: call From first.");

    /// <summary>
    /// The refusal for a condition attached to a statement's query block, or null. Both arguments are read for null first. The condition must not
    /// contain itself or the block: it is added to that block, so a reference to the block would make a cycle. Then the body must be a query block.
    /// </summary>
    private static Exception? CheckCondition(SelectStatement? statement, BooleanExpression? condition, string member) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(condition, nameof(condition))
        ?? Validation.CycleRefusal(condition!, statement!.QueryExpression) ?? NotQueryBlock(statement!, member);

    /// <summary>The refusal for a sort expression attached to the statement's ORDER BY, or null: the arguments are non-null, and no cycle with the body.</summary>
    private static Exception? CheckSortExpression(SelectStatement? statement, ScalarExpression? expression) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(expression, nameof(expression))
        ?? Validation.CycleRefusal(expression!, statement!.QueryExpression);

    /// <summary>The refusal for a row-count or percentage expression attached to the statement's query, or null: the arguments are non-null, and no cycle.</summary>
    private static Exception? CheckRowExpression(SelectStatement? statement, ScalarExpression? rows, string paramName) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(rows, paramName)
        ?? Validation.CycleRefusal(rows!, statement!.QueryExpression);

    private static Exception? CheckAddColumn(SelectStatement? statement, ScalarExpression? expression) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(expression, nameof(expression))
        ?? Validation.CycleRefusal(expression!, statement!.QueryExpression) ?? NotQueryBlock(statement!, "AddColumn");

    private static Exception? CheckAddColumnAs(SelectStatement? statement, ScalarExpression? expression, string? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(expression, nameof(expression)) ?? NullArgument(alias, nameof(alias))
        ?? Validation.CycleRefusal(expression!, statement!.QueryExpression)
        ?? Attempt(() => expression!.As(alias!)) ?? NotQueryBlock(statement!, "AddColumn");

    private static Exception? CheckAddColumnAs(SelectStatement? statement, ScalarExpression? expression, Identifier? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(expression, nameof(expression)) ?? NullArgument(alias, nameof(alias))
        ?? Validation.CycleRefusal(expression!, statement!.QueryExpression)
        ?? Attempt(() => expression!.As(alias!)) ?? NotQueryBlock(statement!, "AddColumn");

    private static Exception? CheckAddColumnName(SelectStatement? statement, string? column) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(column, nameof(column))
        ?? Attempt(() => SelectItems.FromName(column!, nameof(column))) ?? NotQueryBlock(statement!, "AddColumn");

    private static Exception? CheckAddColumns(SelectStatement? statement, string[]? columns) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(columns, nameof(columns))
        ?? (columns!.Any(c => c is null) ? new ArgumentNullException(nameof(columns), "A column name is null.") : null)
        ?? FirstRefusal(columns!, c => Attempt(() => SelectItems.FromName(c, nameof(columns))))
        ?? NotQueryBlock(statement!, "AddColumns");

    private static Exception? CheckGroupByNames(SelectStatement? statement, string[]? columns) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(columns, nameof(columns))
        ?? (columns!.Any(c => c is null) ? new ArgumentNullException(nameof(columns), "A column name is null.") : null)
        ?? (columns!.Length == 0 ? new ArgumentException(EmptyGroupByMessage, nameof(columns)) : null)
        ?? FirstRefusal(columns!, c => Attempt(() => Sql.ColumnNamed(c, nameof(columns))))
        ?? NotQueryBlock(statement!, "GroupBy");

    private static Exception? CheckGroupByExpressions(SelectStatement? statement, ScalarExpression[]? expressions) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(expressions, nameof(expressions))
        ?? (expressions!.Any(e => e is null) ? new ArgumentNullException(nameof(expressions), "A grouping expression is null.") : null)
        ?? FirstRefusal(expressions!, e => Validation.CycleRefusal(e, statement!.QueryExpression))
        ?? (expressions!.Length == 0 ? new ArgumentException(EmptyGroupByMessage, nameof(expressions)) : null)
        ?? NotQueryBlock(statement!, "GroupBy");

    /// <summary>The refusal text for a GROUP BY with nothing to group by. An empty GROUP BY prints as SQL that does not parse.</summary>
    private const string EmptyGroupByMessage = "GROUP BY needs at least one expression.";

    /// <summary>
    /// A join to a table reference. The arguments are read for null first, in parameter order. The table and the condition must not contain
    /// themselves or the statement's query block: the join is added to that block's FROM, and the condition is stored there. Then the statement's
    /// body and FROM item. The string overloads pass a fresh table, which cannot be a cycle.
    /// </summary>
    private static Exception? CheckQualifiedJoin(SelectStatement? statement, TableReference? table, BooleanExpression? on, string member) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table)) ?? NullArgument(on, nameof(on))
        ?? Validation.CycleRefusal(table!, statement!.QueryExpression) ?? Validation.CycleRefusal(on!, statement!.QueryExpression)
        ?? JoinTarget(statement, member);

    /// <summary>
    /// A join to a named table. The arguments are read for null first, then the condition must not contain itself or the block, then the name is read,
    /// as the method reads it.
    /// </summary>
    private static Exception? CheckNamedJoin(SelectStatement? statement, string? table, BooleanExpression? on, string member) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table)) ?? NullArgument(on, nameof(on))
        ?? Validation.CycleRefusal(on!, statement!.QueryExpression)
        ?? Attempt(() => NamedTable(table!, null)) ?? JoinTarget(statement, member);

    /// <summary>
    /// A join to an aliased named table. The arguments are read for null first, then the condition must not contain itself or the block, then the name
    /// and alias are read, as the method reads them.
    /// </summary>
    private static Exception? CheckAliasedJoin(SelectStatement? statement, string? table, string? alias, BooleanExpression? on, string member) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table)) ?? NullArgument(alias, nameof(alias))
        ?? NullArgument(on, nameof(on)) ?? Validation.CycleRefusal(on!, statement!.QueryExpression)
        ?? Attempt(() => NamedTable(table!, alias!)) ?? JoinTarget(statement, member);

    /// <summary>The refusal for a statement that is not a query block, or has no FROM item to join to, or null.</summary>
    private static Exception? JoinTarget(SelectStatement? statement, string member) =>
        NotQueryBlock(statement!, member) ?? NoFromItem((QuerySpecification)statement!.QueryExpression!, member);

    /// <summary>The statement's outer query block. Edits need one; a set operation has none.</summary>
    private static QuerySpecification QueryBlock(SelectStatement statement, string member)
    {
        Refuse(NotQueryBlock(statement, member));
        return (QuerySpecification)statement.QueryExpression!;
    }

    /// <summary>The refusal for a query with its own WITH clause, which SQL Server does not nest, or null.</summary>
    private static Exception? WithClauseRefusal(SelectStatement query, string member) =>
        query.WithCtesAndXmlNamespaces is { CommonTableExpressions.Count: > 0 }
            ? new InvalidOperationException($"{member} cannot take a query with its own WITH clause: SQL Server does not nest WITH.")
            : null;

    /// <summary>
    /// The refusal for a query with a statement-level clause that a builder keeping only the query body would drop (see <see cref="Sql.DroppedClause"/>),
    /// or null. <paramref name="place"/> names where the query is going, for the message.
    /// </summary>
    private static Exception? DroppedClauseRefusal(SelectStatement query, string member, string place) =>
        Sql.DroppedClause(query) is { } clause
            ? new InvalidOperationException($"{member} cannot take a query with {clause}: {place} has no place for it, and dropping it would change the query.")
            : null;

    /// <summary>The refusal for a query body with ORDER BY and no TOP or OFFSET, which SQL Server rejects in a derived table or CTE (Msg 1033), or null.</summary>
    private static Exception? NestedOrderByRefusal(QueryExpression? body, string member) =>
        Sql.IsNestedOrderBy(body)
            ? new InvalidOperationException($"{member} cannot take a query with ORDER BY unless it also has TOP or OFFSET: SQL Server rejects it (Msg 1033).")
            : null;

    /// <summary>The refusal for a query body with FOR BROWSE in a derived table or CTE, which SQL Server rejects (Msg 176), or null.</summary>
    private static Exception? NestedForBrowseRefusal(QueryExpression? body, string member) =>
        Sql.IsNestedForBrowse(body)
            ? new InvalidOperationException($"{member} cannot take a query with FOR BROWSE: SQL Server rejects FOR BROWSE in a derived table, subquery or CTE (Msg 176).")
            : null;

    /// <summary>The refusal for a derived table or CTE body that is missing, or has unnamed or repeated columns, or null.</summary>
    private static Exception? DerivedBodyRefusal(QueryExpression? body, string member) =>
        body is null ? new InvalidOperationException($"{member} needs a query.") : UnnamedOrRepeatedColumns(body, member);

    internal static NamedTableReference NamedTable(string table, string? alias)
    {
        var parts = Names.Parse(table, "table");
        foreach (var part in parts)
        {
            if (part.QuoteType == QuoteType.NotQuoted) ReservedWords.Check(part.Value, "table");
        }

        var name = new SchemaObjectName();
        foreach (var part in parts) name.Identifiers.Add(part);
        var reference = new NamedTableReference { SchemaObject = name };
        if (alias is not null) reference.Alias = AliasOf(alias);
        return reference;
    }

    private static Identifier AliasOf(string alias)
    {
        var parts = Names.Parse(alias, "alias", maxParts: 1);
        if (parts[0].QuoteType == QuoteType.NotQuoted) ReservedWords.Check(parts[0].Value, "alias");
        return parts[0];
    }

    private static SelectStatement AddFrom(SelectStatement statement, TableReference table, string member)
    {
        var query = QueryBlock(statement, member);
        query.FromClause ??= new FromClause();
        query.FromClause.TableReferences.Add(table);
        return statement;
    }

    private static TableReference LastFromItem(QuerySpecification query, string member)
    {
        Refuse(NoFromItem(query, member));
        return query.FromClause!.TableReferences[^1];
    }

    private static SelectStatement AddQualifiedJoin(SelectStatement statement, TableReference table, BooleanExpression on, QualifiedJoinType type, string member)
    {
        Refuse(CheckQualifiedJoin(statement, table, on, member));
        var query = QueryBlock(statement, member);
        var last = LastFromItem(query, member);
        query.FromClause!.TableReferences[^1] = new QualifiedJoin
        {
            QualifiedJoinType = type,
            FirstTableReference = last,
            SecondTableReference = table,
            SearchCondition = on,
        };
        return statement;
    }

    private static SelectStatement AddCrossJoin(SelectStatement statement, TableReference table, string member)
    {
        var query = QueryBlock(statement, member);
        var last = LastFromItem(query, member);
        query.FromClause!.TableReferences[^1] = new UnqualifiedJoin
        {
            UnqualifiedJoinType = UnqualifiedJoinType.CrossJoin,
            FirstTableReference = last,
            SecondTableReference = table,
        };
        return statement;
    }

    private static SelectStatement AddSort(SelectStatement statement, ScalarExpression expression, SortOrder order, string member)
    {
        var body = Body(statement, member);
        body.OrderByClause ??= new OrderByClause();
        body.OrderByClause.OrderByElements.Add(new ExpressionWithSortOrder { Expression = expression, SortOrder = order });
        return statement;
    }

    private static SelectStatement AddElement(SelectStatement statement, SelectElement element, string member)
    {
        QueryBlock(statement, member).SelectElements.Add(element);
        return statement;
    }

    /// <summary>The statement's query, a query block or a set operation. ORDER BY and the row limits of a set operation apply to the whole query.</summary>
    private static QueryExpression Body(SelectStatement statement, string member) =>
        statement.QueryExpression ?? throw new InvalidOperationException($"{member} needs a query.");

    private static SelectStatement SetTop(SelectStatement statement, ScalarExpression rows, bool percent, string member)
    {
        var query = QueryBlock(statement, member);
        if (query.OffsetClause is not null)
            throw new InvalidOperationException("TOP cannot be used with OFFSET: SQL Server allows one or the other, not both.");
        // SQL Server needs parentheses around a TOP count that is not a literal, and the generator does not add them, so they are added here.
        var count = rows is IntegerLiteral or NumericLiteral or ParenthesisExpression ? rows : new ParenthesisExpression { Expression = rows };
        query.TopRowFilter = new TopRowFilter { Expression = count, Percent = percent };
        return statement;
    }

    private static SelectStatement SetOffset(SelectStatement statement, ScalarExpression rows, string member)
    {
        var body = Body(statement, member);
        if (body.OrderByClause is null)
            throw new InvalidOperationException("OFFSET needs ORDER BY: SQL Server rejects OFFSET without it. Call OrderBy first.");
        if (body is QuerySpecification { TopRowFilter: not null })
            throw new InvalidOperationException("OFFSET cannot be used with TOP: SQL Server allows one or the other, not both.");
        body.OffsetClause ??= new OffsetClause();
        body.OffsetClause.OffsetExpression = rows;
        return statement;
    }

    private static SelectStatement SetFetch(SelectStatement statement, ScalarExpression rows, string member)
    {
        var body = Body(statement, member);
        if (body.OffsetClause is null)
            throw new InvalidOperationException("FETCH FIRST needs OFFSET before it: call Offset first, with 0 for the first rows.");
        body.OffsetClause.FetchExpression = rows;
        return statement;
    }

    /// <summary>
    /// The checks of the row-count overloads, applied to a literal: an OFFSET count is an integer of zero or more, and a FETCH count is an integer of
    /// one or more. A column is refused (Msg 4115). Any other expression, such as a variable or a parameter, is left alone.
    /// </summary>
    private static void CheckRowCountLiteral(ScalarExpression rows, bool fetch, string paramName)
    {
        var literal = rows;
        var negative = false;
        if (rows is UnaryExpression { UnaryExpressionType: UnaryExpressionType.Negative, Expression: var inner })
        {
            negative = true;
            literal = inner;
        }

        switch (literal)
        {
            case ColumnReferenceExpression:
                throw new ArgumentException("A column cannot give a row count: SQL Server rejects it (Msg 4115). Use a literal, a variable or a parameter.", paramName);
            case IntegerLiteral integer:
                var value = decimal.TryParse(integer.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : decimal.MaxValue;
                if (negative) value = -value;
                if (fetch && value < 1)
                    throw new ArgumentOutOfRangeException(paramName, "FETCH FIRST needs a row count of one or more (Msg 10744).");
                if (!fetch && value < 0)
                    throw new ArgumentOutOfRangeException(paramName, "OFFSET needs a row count of zero or more (Msg 10742).");
                return;
            case Literal:
                throw new ArgumentException(
                    fetch ? "The FETCH FIRST row count must be an integer (Msg 1060)." : "The OFFSET row count must be an integer (Msg 10743).",
                    paramName);
        }
    }

    /// <summary>
    /// The refusal for the columns of a derived table or CTE, or null. Each must have a name (SQL Server rejects an unnamed column with
    /// Msg 8155), and the names must be unique, compared case-insensitively (Msg 8156); an unnamed column is reported first. The names
    /// come from the first query of a set operation. A star adds no name.
    /// </summary>
    private static Exception? UnnamedOrRepeatedColumns(QueryExpression body, string member)
    {
        var names = new List<string>();
        if (CollectColumnNames(body, names, member) is { } unnamed) return unnamed;
        var repeated = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return repeated is null
            ? null
            : new InvalidOperationException($"{member}: the column name '{repeated.Key}' appears more than once (SQL Server Msg 8156). Alias one of them.");
    }

    /// <summary>Adds the names of the first branch's select items to <paramref name="names"/>. Returns the refusal for the first unnamed item, or null.</summary>
    private static Exception? CollectColumnNames(QueryExpression query, List<string> names, string member)
    {
        switch (query)
        {
            case QuerySpecification spec:
                foreach (var element in spec.SelectElements)
                {
                    if (element is not SelectScalarExpression item) continue;
                    var name = item.ColumnName is not null ? item.ColumnName.Value : ColumnNameOf(item.Expression);
                    if (name is null)
                        return new InvalidOperationException($"{member}: a select item has no name (SQL Server Msg 8155). Alias it with AS, or select a column.");
                    names.Add(name);
                }

                return null;
            case BinaryQueryExpression set:
                return CollectColumnNames(set.FirstQueryExpression, names, member);
            case QueryParenthesisExpression parenthesis:
                return CollectColumnNames(parenthesis.QueryExpression, names, member);
            default:
                return null;
        }
    }

    /// <summary>The name a column reference gives its select item, looking through parentheses, or null when the item is not a plain column.</summary>
    private static string? ColumnNameOf(ScalarExpression expression)
    {
        var inner = expression;
        while (inner is ParenthesisExpression parenthesis) inner = parenthesis.Expression;
        return inner is ColumnReferenceExpression { ColumnType: ColumnType.Regular } column ? column.MultiPartIdentifier.Identifiers[^1].Value : null;
    }

    private static SelectStatement AddSetOperation(SelectStatement statement, SelectStatement other, BinaryQueryExpressionType type, bool all, string member)
    {
        Refuse(CheckSetOperation(statement, other, member));
        var left = statement.QueryExpression!;
        var right = other.QueryExpression!;
        // SQL Server binds INTERSECT tighter than UNION and EXCEPT, and ScriptDom's parser reads a chain left to right, so
        // the grouping is written with parentheses: a UNION or EXCEPT on the left of INTERSECT, and any set on the right.
        if (type == BinaryQueryExpressionType.Intersect && left is BinaryQueryExpression { BinaryQueryExpressionType: not BinaryQueryExpressionType.Intersect })
            left = new QueryParenthesisExpression { QueryExpression = left };
        if (right is BinaryQueryExpression)
            right = new QueryParenthesisExpression { QueryExpression = right };
        statement.QueryExpression = new BinaryQueryExpression
        {
            BinaryQueryExpressionType = type,
            All = all,
            FirstQueryExpression = left,
            SecondQueryExpression = right,
        };
        return statement;
    }

    /// <summary>
    /// The refusal for a set operation's arguments, or null. Both are read for null first. The other query must not contain itself; sharing the
    /// statement's body is allowed, since the set operation is a new node over both sides. Then the statement-level clauses of the
    /// other query, the two bodies, and the ORDER BY and FOR BROWSE rules on each side.
    /// </summary>
    private static Exception? CheckSetOperation(SelectStatement? statement, SelectStatement? other, string member) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(other, nameof(other))
        // Only a cycle inside the other query is refused. The set operation is a new node, so an other query that shares the statement's
        // body (s.Union(s), or a subquery over s) is a shared node, not a cycle, and prints as valid SQL.
        ?? (other!.QueryExpression is { } otherBody ? Validation.CycleRefusal(otherBody) : null)
        ?? WithClauseRefusal(other!, member) ?? DroppedClauseRefusal(other!, member, "a set operation")
        ?? (statement!.QueryExpression is null ? new InvalidOperationException($"{member} needs a query on the left side.") : null)
        ?? (other!.QueryExpression is null ? new InvalidOperationException($"{member} needs a query on the right side.") : null)
        ?? OrderingRefusal(statement!.QueryExpression!, member, "left") ?? OrderingRefusal(other!.QueryExpression!, member, "right")
        ?? ForBrowseRefusal(statement!.QueryExpression!, member, "left", "156") ?? ForBrowseRefusal(other!.QueryExpression!, member, "right", "198");

    /// <summary>The refusal for a set operation side with ORDER BY or OFFSET, which SQL Server allows only after the whole set operation, or null.</summary>
    private static Exception? OrderingRefusal(QueryExpression side, string member, string which) =>
        side.OrderByClause is not null || side.OffsetClause is not null
            ? new InvalidOperationException($"{member} cannot take a {which} side with ORDER BY or OFFSET: SQL Server allows them only after the whole set operation.")
            : null;

    /// <summary>
    /// The refusal for a set operation side with FOR BROWSE, or null. SQL Server rejects FOR BROWSE on a set operation: on the left side as a syntax
    /// error (Msg 156), and on the right side, printed unparenthesized, as Msg 198. ScriptDom reads it only after the whole set operation, so the side
    /// cannot be printed as itself. <paramref name="number"/> is the server's number for the side, as observed.
    /// </summary>
    private static Exception? ForBrowseRefusal(QueryExpression side, string member, string which, string number) =>
        Sql.IsNestedForBrowse(side)
            ? new InvalidOperationException($"{member} cannot take a {which} side with FOR BROWSE: SQL Server rejects it in a set operation (Msg {number}).")
            : null;

    /// <summary>The copy of a query as a derived table. The caller has run <see cref="DerivedTableRefusal"/>.</summary>
    private static QueryDerivedTable Derive(SelectStatement statement, Identifier alias) =>
        new() { QueryExpression = statement.QueryExpression!.DeepClone(), Alias = alias };

    /// <summary>
    /// The refusal for a query used as a derived table, or null. It reads the query and copies nothing, so the predicates can use it too.
    /// The message names AsDerivedTable, which is what <c>From(subquery, alias)</c> has always reported.
    /// </summary>
    private static Exception? DerivedTableRefusal(SelectStatement statement) =>
        WithClauseRefusal(statement, "AsDerivedTable")
        ?? DroppedClauseRefusal(statement, "AsDerivedTable", "a derived table")
        ?? NestedOrderByRefusal(statement.QueryExpression, "AsDerivedTable")
        ?? NestedForBrowseRefusal(statement.QueryExpression, "AsDerivedTable")
        ?? DerivedBodyRefusal(statement.QueryExpression, "AsDerivedTable");

    /// <summary>The name of a CTE: a single name, and an unquoted name must not be a reserved word.</summary>
    private static Identifier CteName(string name)
    {
        var parts = Names.Parse(name, nameof(name), maxParts: 1);
        if (parts[0].QuoteType == QuoteType.NotQuoted) ReservedWords.Check(parts[0].Value, nameof(name));
        return parts[0];
    }

    /// <summary>
    /// A derived table from a query. The cycle check runs after the alias checks and before the body's, since the body's rules walk the query.
    /// </summary>
    private static Exception? CheckAsDerivedTableName(SelectStatement? statement, string? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(alias, nameof(alias))
        ?? Attempt(() => AliasOf(alias!)) ?? Validation.CycleRefusal(statement!) ?? DerivedTableRefusal(statement!);

    private static Exception? CheckAsDerivedTableIdentifier(SelectStatement? statement, Identifier? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(alias, nameof(alias))
        ?? Attempt(() => Names.ValidatePart(alias!, nameof(alias))) ?? Validation.CycleRefusal(statement!) ?? DerivedTableRefusal(statement!);

    private static Exception? CheckFromName(SelectStatement? statement, string? table) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table))
        ?? Attempt(() => NamedTable(table!, null)) ?? NotQueryBlock(statement!, "From");

    private static Exception? CheckFromAliased(SelectStatement? statement, string? table, string? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table)) ?? NullArgument(alias, nameof(alias))
        ?? Attempt(() => NamedTable(table!, alias!)) ?? NotQueryBlock(statement!, "From");

    /// <summary>
    /// A table reference added as given, with no copy. The reference must not contain itself, or contain the statement's query block: the table
    /// is added to that block's FROM, so a reference that reaches the block makes a cycle. The cycle refusal comes after the null checks and before
    /// the body check.
    /// </summary>
    private static Exception? CheckFromTable(SelectStatement? statement, TableReference? table) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(table, nameof(table))
        ?? Validation.CycleRefusal(table!, statement!.QueryExpression) ?? NotQueryBlock(statement!, "From");

    /// <summary>
    /// A derived table from a subquery. The alias is read first, then the subquery must not contain itself or the statement it is added to (by reference).
    /// The subquery's derived-table refusals come before the statement's body.
    /// </summary>
    private static Exception? CheckFromDerived(SelectStatement? statement, SelectStatement? subquery, string? alias) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(subquery, nameof(subquery)) ?? NullArgument(alias, nameof(alias))
        ?? Attempt(() => AliasOf(alias!)) ?? Validation.CycleRefusal(subquery!, statement!)
        ?? CheckAsDerivedTableName(subquery, alias) ?? NotQueryBlock(statement!, "From");

    /// <summary>
    /// A CTE. The name is read first; then the query's WITH, ORDER BY, duplicate name and column rules are checked in the order <c>With</c> has always run them.
    /// </summary>
    private static Exception? CheckWith(SelectStatement? statement, string? name, SelectStatement? query) =>
        NullArgument(statement, nameof(statement)) ?? NullArgument(name, nameof(name)) ?? NullArgument(query, nameof(query))
        ?? Attempt(() => CteName(name!)) ?? Validation.CycleRefusal(query!, statement!) ?? WithClauseRefusal(query!, "With")
        ?? DroppedClauseRefusal(query!, "With", "a CTE") ?? NestedOrderByRefusal(query!.QueryExpression, "With")
        ?? NestedForBrowseRefusal(query!.QueryExpression, "With")
        ?? DuplicateCteRefusal(statement!, CteName(name!).Value) ?? DerivedBodyRefusal(query!.QueryExpression, "With");

    /// <summary>The refusal for a CTE name that the WITH already has, compared case-insensitively (SQL Server Msg 239), or null.</summary>
    private static Exception? DuplicateCteRefusal(SelectStatement statement, string cteName) =>
        statement.WithCtesAndXmlNamespaces?.CommonTableExpressions.Any(c => string.Equals(c.ExpressionName.Value, cteName, StringComparison.OrdinalIgnoreCase)) == true
            ? new InvalidOperationException($"With: the CTE name '{cteName}' is already in this WITH (SQL Server Msg 239).")
            : null;
}

/// <summary>Checks on select-list items. A bare star is <c>*</c> with no qualifier. A qualified star such as <c>t.*</c> is not a bare star.</summary>
public static class SelectItemExtensions
{
    /// <summary>True when the select item is a bare star: <c>*</c>, with no qualifier. <c>t.*</c> is not a bare star.</summary>
    /// <remarks>SQL Server accepts a bare star beside other items, so this is information only: no builder refuses <c>SELECT *, x</c>.</remarks>
    /// <param name="item">The select item.</param>
    /// <returns>True for an unqualified star.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public static bool IsBareStar(this SelectElement item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item is SelectStarExpression star && (star.Qualifier is null || star.Qualifier.Identifiers.Count == 0);
    }

    /// <summary>True when the list has more than one item and one of them is a bare star, as in <c>SELECT *, x</c>.</summary>
    /// <remarks>SQL Server accepts this form, so it is information only: no builder refuses it.</remarks>
    /// <param name="items">The select list.</param>
    /// <returns>True when a bare star is mixed with other items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null, or an item in it is null.</exception>
    public static bool MixesBareStar(this IEnumerable<SelectElement> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var count = 0;
        var bareStar = false;
        foreach (var item in items)
        {
            count++;
            if (item.IsBareStar()) bareStar = true;
        }

        return count > 1 && bareStar;
    }
}
