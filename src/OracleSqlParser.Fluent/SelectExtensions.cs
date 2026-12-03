using System.Diagnostics.CodeAnalysis;

namespace OracleSqlParser.Fluent;

/// <summary>
/// Clause builders for <see cref="SelectStatement"/>. Each method changes the node in place and returns it, so calls chain
/// on built and parsed trees alike. Clauses of the query block (<c>DISTINCT</c>, <c>FROM</c>, joins, <c>WHERE</c>,
/// <c>GROUP BY</c>, <c>HAVING</c>, select items, <c>FOR UPDATE</c>) need a <see cref="QuerySpecification"/> body and throw
/// <see cref="InvalidOperationException"/> otherwise. Ordering, row limiting and <c>WITH</c> apply to any body except <c>VALUES</c>.
/// A method that throws leaves the statement unchanged.
/// </summary>
/// <remarks>
/// The builders reject Oracle-invalid SQL that their own methods would introduce: a bad name or alias, a bare <c>*</c> beside
/// other items, <c>FOR UPDATE</c> with <c>DISTINCT</c> or <c>GROUP BY</c>, and clauses that cannot follow a <c>VALUES</c>
/// body. They do not check the content of expressions the caller passes in, such as <c>Sql.Expr</c> or parsed trees.
/// Those are printed as given.
///
/// A builder that attaches a node you pass in (a condition, a row limit, an ORDER BY or select item, a join's table or ON condition, the
/// other query of a set operation) refuses it at the call when the node contains a cycle or contains the statement it is attached to. The
/// message says the tree "contains itself"; before, <c>ToSql</c> refused it later. The statement is not changed. A node may be shared with
/// other statements, as long as it does not lead back to the one it is attached to. A query with a <c>WITH FUNCTION</c> or
/// <c>WITH PROCEDURE</c> declaration is refused where it is nested (Oracle rejects it with ORA-32034); only the top-level statement may
/// declare one.
/// </remarks>
public static class SelectExtensions
{
    /// <summary><c>SELECT DISTINCT</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or the statement has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement Distinct(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        RejectForUpdate(statement, "Distinct");
        QueryBlock(statement, "Distinct").Quantifier = QuantifierKind.Distinct;
        return statement;
    }

    /// <summary>Adds a table to <c>FROM</c>, as a comma-separated item, such as <c>FROM emp</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name, such as <c>hr.emp</c>.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word (such as <c>level</c>).</exception>
    public static SelectStatement From(this SelectStatement statement, string table)
    {
        Validation.Throw(CheckFrom(statement, table));
        return AddFrom(statement, Sql.TableNamed(table, nameof(table)));
    }

    /// <summary>
    /// Reports whether <see cref="From(SelectStatement, string)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table name, such as <c>hr.emp</c>.</param>
    /// <param name="reason">The message of the refusal, or null when the table would be added.</param>
    /// <returns>True when the table would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    public static bool CanFrom(this SelectStatement statement, string table, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckFrom(statement, table), out reason);

    private static Exception? CheckFrom(SelectStatement statement, string table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        if (Validation.Try(() => Sql.TableNamed(table, nameof(table)), out var named) is { } error) return error;
        return CheckFrom(statement, named!);
    }

    /// <summary>Adds an aliased table to <c>FROM</c>, such as <c>FROM emp e</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The alias.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has an unquoted reserved word (such as <c>level</c>), or the alias does not read back as an alias.</exception>
    public static SelectStatement From(this SelectStatement statement, string table, string alias)
    {
        Validation.Throw(CheckFrom(statement, table, alias));
        return AddFrom(statement, Sql.TableNamed(table, alias, nameof(table)));
    }

    /// <summary>
    /// Reports whether <see cref="From(SelectStatement, string, string)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="reason">The message of the refusal, or null when the table would be added.</param>
    /// <returns>True when the table would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the alias is null.</exception>
    public static bool CanFrom(this SelectStatement statement, string table, string alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckFrom(statement, table, alias), out reason);

    private static Exception? CheckFrom(SelectStatement statement, string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.Try(() => Sql.TableNamed(table, alias, nameof(table)), out var named) is { } error) return error;
        return CheckFrom(statement, named!);
    }

    /// <summary>Adds a table reference to <c>FROM</c>. A join reference is parenthesized, so it keeps its shape.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The table contains itself, or contains the statement it is added to (which would make a cycle).</exception>
    public static SelectStatement From(this SelectStatement statement, TableReference table)
    {
        Validation.Throw(CheckFrom(statement, table));
        return AddFrom(statement, table);
    }

    /// <summary>
    /// Reports whether <see cref="From(SelectStatement, TableReference)"/> would succeed, without changing the statement or the table. It
    /// returns false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table reference, used as given (see the method). It is not changed.</param>
    /// <param name="reason">The message of the refusal, or null when the table would be added.</param>
    /// <returns>True when the table would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement or the table is null.</exception>
    public static bool CanFrom(this SelectStatement statement, TableReference table, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckFrom(statement, table), out reason);

    private static Exception? CheckFrom(SelectStatement statement, TableReference table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        if (Validation.CycleError(table, statement, intoBody: true) is { } cycleError) return cycleError;
        if (Validation.NestedWithFunctionError(table) is { } nestedError) return nestedError;
        if (TableReferenceError(table, nameof(table)) is { } tableError) return tableError;
        return BlockError(statement, "From");
    }

    /// <summary>Appends a checked table reference to the query block's <c>FROM</c>. The caller has run the checks.</summary>
    private static SelectStatement AddFrom(SelectStatement statement, TableReference table)
    {
        var query = QueryBlock(statement, "From");
        query.From ??= new FromClause();
        query.From.Tables.Add(table is JoinTable ? new ParenthesizedTable { Inner = table } : table);
        return statement;
    }

    /// <summary>Adds a subquery to <c>FROM</c>, such as <c>FROM (SELECT ...) s</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="subquery">The subquery.</param>
    /// <param name="alias">The required alias.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The subquery or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias is not a single name, or does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The subquery has <c>FOR UPDATE</c>. Oracle rejects that in a <c>FROM</c> subquery (ORA-00907).</exception>
    /// <exception cref="InvalidOperationException">The subquery contains itself, or contains the statement it is added to (which would make a cycle).</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static SelectStatement From(this SelectStatement statement, SelectStatement subquery, string alias)
    {
        Validation.Throw(CheckFrom(statement, subquery, alias));
        return AddFrom(statement, new SubqueryTable { Query = subquery, Alias = Sql.TableAlias(alias, nameof(alias)) });
    }

    /// <summary>
    /// Reports whether <see cref="From(SelectStatement, SelectStatement, string)"/> would succeed, without changing the statement or the
    /// subquery. It returns false exactly when that method would throw <see cref="InvalidOperationException"/> or
    /// <see cref="ArgumentException"/>, and <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="subquery">The subquery. It is not changed.</param>
    /// <param name="alias">The required alias.</param>
    /// <param name="reason">The message of the refusal, or null when the subquery would be added.</param>
    /// <returns>True when the subquery would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the subquery or the alias is null.</exception>
    public static bool CanFrom(this SelectStatement statement, SelectStatement subquery, string alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckFrom(statement, subquery, alias), out reason);

    private static Exception? CheckFrom(SelectStatement statement, SelectStatement subquery, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(subquery);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.CycleError(subquery, statement, intoBody: true) is { } cycleError) return cycleError;
        // The subquery's refusals come before the alias's format check; a null alias was reported above.
        if (Validation.DerivedTableQueryError(subquery) is { } queryError) return queryError;
        if (Validation.Try(() => Sql.TableAlias(alias, nameof(alias)), out var id) is { } aliasError) return aliasError;
        return CheckFrom(statement, new SubqueryTable { Query = subquery, Alias = id! });
    }

    /// <summary>
    /// The table reference that <c>From(subquery, alias)</c> adds to <c>FROM</c>: <c>(query) alias</c>, as a <see cref="SubqueryTable"/>.
    /// The statement is copied, not used as given: the result holds a deep copy of the query, so later changes to
    /// <paramref name="statement"/> (such as <c>Where</c>) do not show in it. This is the one place a query passed in is copied.
    /// Use the result with <c>From(TableReference)</c>, a join or <c>CrossJoin</c>, or anywhere else a table reference is taken.
    /// The statement itself is not changed.
    /// </summary>
    /// <remarks>
    /// The alias is trimmed of surrounding whitespace, as <c>From(subquery, alias)</c> does, and then checked the same way.
    /// A query with <c>FOR UPDATE</c> is refused, since Oracle rejects it in a <c>FROM</c> subquery (see the exceptions).
    /// </remarks>
    /// <param name="statement">The query to use as the derived table. It is copied, not changed.</param>
    /// <param name="alias">The required alias, one name. Surrounding whitespace is trimmed.</param>
    /// <returns>A new <see cref="SubqueryTable"/>, whose <see cref="SubqueryTable.Query"/> is a copy of <paramref name="statement"/>.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias is not a single name, or does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The query contains itself (a statement is inside its own tree).</exception>
    /// <exception cref="InvalidOperationException">
    /// The query has <c>FOR UPDATE</c>, which Oracle rejects in a <c>FROM</c> subquery (ORA-00907). The statement is not changed.
    /// </exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static SubqueryTable AsDerivedTable(this SelectStatement statement, string alias)
    {
        Validation.Throw(CheckAsDerivedTable(statement, alias));
        return new SubqueryTable { Query = statement.DeepClone<SelectStatement>(), Alias = Sql.TableAlias(alias, nameof(alias)) };
    }

    /// <summary>
    /// Reports whether <see cref="AsDerivedTable(SelectStatement, string)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message. The query is not copied: every check reads the statement as given.
    /// </summary>
    /// <param name="statement">The query that would be the derived table. It is not changed.</param>
    /// <param name="alias">The required alias, one name. Surrounding whitespace is trimmed.</param>
    /// <param name="reason">The message of the refusal, or null when the derived table would be made.</param>
    /// <returns>True when the derived table would be made.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    public static bool CanAsDerivedTable(this SelectStatement statement, string alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAsDerivedTable(statement, alias), out reason);

    /// <summary>The checks of <see cref="AsDerivedTable(SelectStatement, string)"/>, in the order they are applied. Nothing is changed.</summary>
    private static Exception? CheckAsDerivedTable(SelectStatement statement, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.CycleError(statement) is { } cycleError) return cycleError;
        if (Validation.DerivedTableQueryError(statement) is { } queryError) return queryError;
        if (Validation.Try(() => Sql.TableAlias(alias, nameof(alias)), out _) is { } error) return error;
        return null;
    }

    /// <summary>
    /// The table reference that <c>From(subquery, alias)</c> adds to <c>FROM</c>, with the alias given as an identifier node. As the
    /// <c>string</c> overload, except that the alias is not trimmed (it is a value, not text) and keeps the quoting of
    /// <see cref="Identifier.Quoted"/>. The query is copied, as in the <c>string</c> overload.
    /// </summary>
    /// <param name="statement">The query to use as the derived table. It is copied, not changed.</param>
    /// <param name="alias">The alias node. It is copied, and must be one name that reads back as an alias.</param>
    /// <returns>A new <see cref="SubqueryTable"/>, whose <see cref="SubqueryTable.Query"/> is a copy of <paramref name="statement"/>.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias is empty, not a valid name, an unquoted reserved word, or does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The query has <c>FOR UPDATE</c>, as for the <c>string</c> overload.</exception>
    /// <exception cref="InvalidOperationException">The query contains itself (a statement is inside its own tree).</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static SubqueryTable AsDerivedTable(this SelectStatement statement, Identifier alias)
    {
        Validation.Throw(CheckAsDerivedTable(statement, alias));
        return new SubqueryTable { Query = statement.DeepClone<SelectStatement>(), Alias = Sql.SingleAlias(alias, nameof(alias)) };
    }

    /// <summary>
    /// Reports whether <see cref="AsDerivedTable(SelectStatement, Identifier)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message. The query is not copied: every check reads the statement as given.
    /// </summary>
    /// <param name="statement">The query that would be the derived table. It is not changed.</param>
    /// <param name="alias">The alias node. It is not changed.</param>
    /// <param name="reason">The message of the refusal, or null when the derived table would be made.</param>
    /// <returns>True when the derived table would be made.</returns>
    /// <exception cref="ArgumentNullException">The statement or the alias is null.</exception>
    public static bool CanAsDerivedTable(this SelectStatement statement, Identifier alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAsDerivedTable(statement, alias), out reason);

    /// <summary>The checks of <see cref="AsDerivedTable(SelectStatement, Identifier)"/>, in the order they are applied. Nothing is changed.</summary>
    private static Exception? CheckAsDerivedTable(SelectStatement statement, Identifier alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.CycleError(statement) is { } cycleError) return cycleError;
        if (Validation.DerivedTableQueryError(statement) is { } queryError) return queryError;
        if (Validation.Try(() => Sql.SingleAlias(alias, nameof(alias)), out var id) is { } error) return error;
        return Sql.AliasReadsBackError(id!, id!.Text ?? id.Value, nameof(alias));
    }

    /// <summary>
    /// An inner join to the last <c>FROM</c> item: <c>FROM a JOIN b alias ON ...</c>. The condition is not checked for
    /// Oracle-only restrictions, such as the <c>(+)</c> outer-join marker in an ANSI join.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Join(this SelectStatement statement, string table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(on);
        return Join(statement, Sql.TableNamed(table, nameof(table)), on);
    }

    /// <summary>
    /// An inner join to the last <c>FROM</c> item: <c>FROM a JOIN b alias ON ...</c>. The condition is not checked for
    /// Oracle-only restrictions, such as the <c>(+)</c> outer-join marker in an ANSI join.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="ArgumentNullException">The alias is null.</exception>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or the alias is not a valid name or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Join(this SelectStatement statement, string table, string alias, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(on);
        return Join(statement, Sql.TableNamed(table, alias, nameof(table)), on);
    }

    /// <summary>An inner join to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="table"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Join(this SelectStatement statement, TableReference table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddJoin(statement, "Join", JoinKind.Inner, table, on);
    }

    /// <summary>A <c>LEFT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, string table, Expression on)
    {
        Validation.Throw(CheckLeftJoin(statement, table, on));
        return LeftJoin(statement, Sql.TableNamed(table, nameof(table)), on);
    }

    /// <summary>
    /// Reports whether <see cref="LeftJoin(SelectStatement, string, Expression)"/> would succeed, without changing the statement. It returns
    /// false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the refusal, or null when the join would succeed.</param>
    /// <returns>True when the join would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, string table, Expression on, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckLeftJoin(statement, table, on), out reason);

    private static Exception? CheckLeftJoin(SelectStatement statement, string table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(on);
        if (Validation.Try(() => Sql.TableNamed(table, nameof(table)), out var named) is { } error) return error;
        return CheckJoin(statement, "LeftJoin", JoinKind.Left, named!, on);
    }

    /// <summary>A <c>LEFT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="ArgumentNullException">The alias is null.</exception>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or the alias is not a valid name or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, string table, string alias, Expression on)
    {
        Validation.Throw(CheckLeftJoin(statement, table, alias, on));
        return LeftJoin(statement, Sql.TableNamed(table, alias, nameof(table)), on);
    }

    /// <summary>
    /// Reports whether <see cref="LeftJoin(SelectStatement, string, string, Expression)"/> would succeed, without changing the statement. It
    /// returns false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the refusal, or null when the join would succeed.</param>
    /// <returns>True when the join would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table, the alias or the condition is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, string table, string alias, Expression on, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckLeftJoin(statement, table, alias, on), out reason);

    private static Exception? CheckLeftJoin(SelectStatement statement, string table, string alias, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(on);
        if (Validation.Try(() => Sql.TableNamed(table, alias, nameof(table)), out var named) is { } error) return error;
        return CheckJoin(statement, "LeftJoin", JoinKind.Left, named!, on);
    }

    /// <summary>A <c>LEFT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="table"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement LeftJoin(this SelectStatement statement, TableReference table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddJoin(statement, "LeftJoin", JoinKind.Left, table, on);
    }

    /// <summary>
    /// Reports whether <see cref="LeftJoin(SelectStatement, TableReference, Expression)"/> would succeed, without changing the statement. It
    /// returns false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="table">The table reference, checked as <see cref="LeftJoin(SelectStatement, TableReference, Expression)"/> checks it.</param>
    /// <param name="on">The join condition.</param>
    /// <param name="reason">The message of the refusal, or null when the join would succeed.</param>
    /// <returns>True when the join would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the table or the condition is null.</exception>
    public static bool CanLeftJoin(this SelectStatement statement, TableReference table, Expression on, [NotNullWhen(false)] out string? reason)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return Validation.Report(CheckJoin(statement, "LeftJoin", JoinKind.Left, table, on), out reason);
    }

    /// <summary>A <c>RIGHT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, string table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(on);
        return RightJoin(statement, Sql.TableNamed(table, nameof(table)), on);
    }

    /// <summary>A <c>RIGHT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="ArgumentNullException">The alias is null.</exception>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or the alias is not a valid name or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, string table, string alias, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(on);
        return RightJoin(statement, Sql.TableNamed(table, alias, nameof(table)), on);
    }

    /// <summary>A <c>RIGHT OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="table"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement RightJoin(this SelectStatement statement, TableReference table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddJoin(statement, "RightJoin", JoinKind.Right, table, on);
    }

    /// <summary>A <c>FULL OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, string table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(on);
        return FullJoin(statement, Sql.TableNamed(table, nameof(table)), on);
    }

    /// <summary>A <c>FULL OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="ArgumentNullException">The alias is null.</exception>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or the alias is not a valid name or is an unquoted reserved word (such as <c>level</c>).</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="on"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, string table, string alias, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(on);
        return FullJoin(statement, Sql.TableNamed(table, alias, nameof(table)), on);
    }

    /// <summary>A <c>FULL OUTER JOIN</c> to the last <c>FROM</c> item. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <param name="on">The join condition.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table or the condition is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="table"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement FullJoin(this SelectStatement statement, TableReference table, Expression on)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddJoin(statement, "FullJoin", JoinKind.Full, table, on);
    }

    /// <summary>A <c>CROSS JOIN</c> to the last <c>FROM</c> item.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or is an unquoted reserved word (such as <c>level</c>).</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, string table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        return CrossJoin(statement, Sql.TableNamed(table, nameof(table)));
    }

    /// <summary>A <c>CROSS JOIN</c> to the last <c>FROM</c> item.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table name.</param>
    /// <param name="alias">The alias.</param>
    /// <exception cref="ArgumentNullException">The alias is null.</exception>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a valid name, or the alias is not a valid name or is an unquoted reserved word (such as <c>level</c>).</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(alias);
        return CrossJoin(statement, Sql.TableNamed(table, alias, nameof(table)));
    }

    /// <summary>A <c>CROSS JOIN</c> to the last <c>FROM</c> item.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <exception cref="InvalidOperationException">There is no <c>FROM</c> item to join to, or the body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name has no part or more than two, or the alias does not read back as an alias.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="table"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement CrossJoin(this SelectStatement statement, TableReference table)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddJoin(statement, "CrossJoin", JoinKind.Cross, table, on: null);
    }

    /// <summary>Sets the <c>WHERE</c> condition, replacing any existing one. The condition is not checked for Oracle-only restrictions.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The search condition.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Where(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        QueryBlock(statement, "Where").Where = new WhereClause { Condition = condition };
        return statement;
    }

    /// <summary>Adds an AND condition to <c>WHERE</c>. With no existing condition it acts as <see cref="Where"/>.</summary>
    /// <remarks>
    /// An existing <c>OR</c> condition is grouped, so <c>a = 1 OR b = 2</c> becomes <c>(a = 1 OR b = 2) AND c = 3</c>. The
    /// condition is not checked for Oracle-only restrictions, such as the <c>(+)</c> outer-join marker in an ANSI join.
    /// </remarks>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The condition to add.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement AndWhere(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        var query = QueryBlock(statement, "AndWhere");
        query.Where = new WhereClause { Condition = Conditions.And(query.Where?.Condition, condition) };
        return statement;
    }

    /// <summary>Adds an OR condition to <c>WHERE</c>. With no existing condition it acts as <see cref="Where"/>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The condition to add.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrWhere(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        var query = QueryBlock(statement, "OrWhere");
        query.Where = new WhereClause { Condition = Conditions.Or(query.Where?.Condition, condition) };
        return statement;
    }

    /// <summary>Removes the <c>WHERE</c> clause, if any.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement RemoveWhere(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        QueryBlock(statement, "RemoveWhere").Where = null;
        return statement;
    }

    /// <summary>Appends grouping expressions to <c>GROUP BY</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expressions">The grouping expressions, in order.</param>
    /// <exception cref="ArgumentException">No expression is given.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The array or one of its expressions is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expressions"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement GroupBy(this SelectStatement statement, params Expression[] expressions)
    {
        Validation.Throw(CheckGroupBy(statement, expressions));
        var query = QueryBlock(statement, "GroupBy");
        query.GroupBy ??= new GroupByClause();
        foreach (var expression in expressions) query.GroupBy.Items.Add(new ExpressionGrouping { Expression = expression });
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="GroupBy(SelectStatement, Expression[])"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="expressions">The grouping expressions, in order.</param>
    /// <param name="reason">The message of the refusal, or null when the grouping would succeed.</param>
    /// <returns>True when the grouping would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or one of its expressions is null.</exception>
    public static bool CanGroupBy(this SelectStatement statement, Expression[] expressions, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckGroupBy(statement, expressions), out reason);

    private static Exception? CheckGroupBy(SelectStatement statement, Expression[] expressions)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(expressions);
        if (expressions.Length == 0) return new ArgumentException("GROUP BY needs at least one expression.", nameof(expressions));
        if (expressions.Any(e => e is null)) throw new ArgumentNullException(nameof(expressions), "A grouping expression is null.");
        if (Validation.AttachError(statement, expressions, nameof(expressions), intoBody: true) is { } cycleError) return cycleError;
        if (ForUpdateError(statement, "GroupBy") is { } forUpdate) return forUpdate;
        return BlockError(statement, "GroupBy");
    }

    /// <summary>Appends grouping columns to <c>GROUP BY</c>, given as names.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <exception cref="ArgumentException">No name is given, or a name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The array or one of its names is null.</exception>
    /// <exception cref="ArgumentException">A name is not a plain name, or no name is given.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement GroupBy(this SelectStatement statement, params string[] columns)
    {
        Validation.Throw(CheckGroupBy(statement, columns));
        return GroupBy(statement, columns.Select(c => (Expression)Sql.ExpressionColumn(c, nameof(columns))).ToArray());
    }

    /// <summary>
    /// Reports whether <see cref="GroupBy(SelectStatement, string[])"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="columns">Column names, not SQL text.</param>
    /// <param name="reason">The message of the refusal, or null when the grouping would succeed.</param>
    /// <returns>True when the grouping would succeed.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or one of its names is null.</exception>
    public static bool CanGroupBy(this SelectStatement statement, string[] columns, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckGroupBy(statement, columns), out reason);

    private static Exception? CheckGroupBy(SelectStatement statement, string[] columns)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(columns);
        Validation.RejectNullNames(columns, nameof(columns));
        var expressions = new Expression[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            if (Validation.Try(() => Sql.ExpressionColumn(columns[i], nameof(columns)), out var column) is { } error) return error;
            expressions[i] = column!;
        }
        return CheckGroupBy(statement, expressions);
    }

    /// <summary>Sets the <c>HAVING</c> condition, replacing any existing one.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The search condition.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or the statement has <c>FOR UPDATE</c>, which Oracle rejects with <c>HAVING</c> (ORA-01786).</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Having(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        RejectForUpdateHaving(statement, "Having");
        QueryBlock(statement, "Having").Having = new HavingClause { Condition = condition };
        return statement;
    }

    /// <summary>
    /// Adds an AND condition to <c>HAVING</c>. With no existing condition it acts as <see cref="Having"/>. A query with
    /// <c>HAVING</c> and no <c>GROUP BY</c> is an aggregate query, which Oracle does not allow with <c>FOR UPDATE</c>.
    /// </summary>
    /// <remarks>
    /// An existing <c>OR</c> condition is grouped, so <c>a = 1 OR b = 2</c> becomes <c>(a = 1 OR b = 2) AND c = 3</c>. Without a
    /// <c>GROUP BY</c>, the whole result is one group, so the condition may use only aggregates and constants; the condition is
    /// not checked for that.
    /// </remarks>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The condition to add.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or the statement has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement AndHaving(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        RejectForUpdateHaving(statement, "AndHaving");
        var query = QueryBlock(statement, "AndHaving");
        query.Having = new HavingClause { Condition = Conditions.And(query.Having?.Condition, condition) };
        return statement;
    }

    /// <summary>
    /// Adds an OR condition to <c>HAVING</c>. With no existing condition it acts as <see cref="Having"/>.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="condition">The condition to add.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or the statement has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="condition"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrHaving(this SelectStatement statement, Expression condition)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(condition);
        Validation.Throw(Validation.AttachError(statement, condition, nameof(condition), intoBody: true));
        RejectForUpdateHaving(statement, "OrHaving");
        var query = QueryBlock(statement, "OrHaving");
        query.Having = new HavingClause { Condition = Conditions.Or(query.Having?.Condition, condition) };
        return statement;
    }

    /// <summary>Removes the <c>HAVING</c> clause, if any.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement RemoveHaving(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        QueryBlock(statement, "RemoveHaving").Having = null;
        return statement;
    }

    /// <summary>
    /// Appends an ascending sort key to <c>ORDER BY</c>. Works on any body except <c>VALUES</c>; on a set operation it orders the
    /// whole result. On an <c>ORDER SIBLINGS BY</c> query it appends to the siblings list.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The sort key is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, Expression expression)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddOrderItem(statement, expression, descending: false, nulls: null);
    }

    /// <summary>Appends an ascending sort key to <c>ORDER BY</c>, with an explicit nulls ordering.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The sort key is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, Expression expression, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddOrderItem(statement, expression, descending: false, nulls);
    }

    /// <summary>Appends a descending sort key to <c>ORDER BY</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The sort key is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, Expression expression)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddOrderItem(statement, expression, descending: true, nulls: null);
    }

    /// <summary>Appends a descending sort key to <c>ORDER BY</c>, with an explicit nulls ordering.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The sort key.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The sort key is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, Expression expression, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddOrderItem(statement, expression, descending: true, nulls);
    }

    /// <summary>Appends an ascending sort column, given as a name.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text. Use the <c>Expression</c> overload for an ordinal or expression.</param>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The column is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, string column)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(statement, Sql.ExpressionColumn(column, nameof(column)), descending: false, nulls: null);
    }

    /// <summary>Appends an ascending sort column, given as a name, with an explicit nulls ordering.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The column is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement OrderBy(this SelectStatement statement, string column, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(statement, Sql.ExpressionColumn(column, nameof(column)), descending: false, nulls);
    }

    /// <summary>Appends a descending sort column, given as a name.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The column is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, string column)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(statement, Sql.ExpressionColumn(column, nameof(column)), descending: true, nulls: null);
    }

    /// <summary>Appends a descending sort column, given as a name, with an explicit nulls ordering.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="column">A column name, not SQL text.</param>
    /// <param name="nulls">Where nulls sort.</param>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The column is null.</exception>
    /// <exception cref="InvalidOperationException">The body is a VALUES list, which cannot have ORDER BY.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement OrderByDesc(this SelectStatement statement, string column, NullsOrdering nulls)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        return AddOrderItem(statement, Sql.ExpressionColumn(column, nameof(column)), descending: true, nulls);
    }

    /// <summary>
    /// Removes the statement's <c>ORDER BY</c> and returns the statement. A statement with <c>OFFSET</c> or <c>FETCH</c> throws even when
    /// it has no <c>ORDER BY</c>. Otherwise, with no <c>ORDER BY</c>, the call does nothing.
    /// </summary>
    /// <remarks>
    /// Only the outer statement's <c>ORDER BY</c> is removed. An <c>ORDER BY</c> inside a parenthesized body, such as
    /// <c>(SELECT a FROM t ORDER BY a) ORDER BY b</c>, belongs to the inner query and is kept, so the call above leaves
    /// <c>(SELECT a FROM t ORDER BY a)</c>.
    /// <para>
    /// A statement with <c>OFFSET</c> or <c>FETCH</c> is refused. Oracle accepts a row limit without <c>ORDER BY</c>, but the rows
    /// it returns are then different, so removing the ordering would change the result. The check looks only at the statement's own
    /// <c>OFFSET</c> and <c>FETCH</c>, the same clauses the removed <c>ORDER BY</c> applies to.
    /// </para>
    /// </remarks>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="InvalidOperationException">The statement has <c>OFFSET</c> or <c>FETCH</c>. The statement is not changed.</exception>
    public static SelectStatement RemoveOrderBy(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.Offset is not null || statement.Fetch is not null)
            throw new InvalidOperationException(
                "RemoveOrderBy cannot be used with OFFSET or FETCH: removing the ORDER BY would change which rows the row limit returns.");
        statement.OrderBy = null;
        return statement;
    }

    /// <summary>
    /// <c>OFFSET n ROWS</c>, replacing any existing offset. Works on any body except <c>VALUES</c>. Use the <see cref="Expression"/>
    /// overload for a bind variable.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="rows">The number of rows to skip. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement Offset(this SelectStatement statement, long rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), "OFFSET cannot be negative.");
        return Offset(statement, Sql.Lit(rows));
    }

    /// <summary>
    /// <c>OFFSET expr ROWS</c>, replacing any existing offset, for example <c>OFFSET :off ROWS</c>. Works on any body except
    /// <c>VALUES</c>, and cannot be combined with <c>FOR UPDATE</c>.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="rows">The number of rows to skip, such as a bind variable. Used as-is.</param>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The row count is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="rows"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Offset(this SelectStatement statement, Expression rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(rows);
        Validation.Throw(Validation.AttachError(statement, rows, nameof(rows)));
        RejectValues(statement, "OFFSET");
        RejectForUpdateWithRowLimit(statement, "OFFSET");
        statement.Offset = new OffsetClause { Offset = rows };
        return statement;
    }

    /// <summary>
    /// <c>FETCH FIRST n ROWS ONLY</c>, replacing any existing <c>FETCH</c> clause, so <c>WITH TIES</c>, <c>PERCENT</c> and
    /// <c>WITH TARGET ACCURACY</c> on it are dropped. Works on any body except <c>VALUES</c>. Use the <see cref="Expression"/>
    /// overload for a bind variable.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="rows">The number of rows to return. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement FetchFirst(this SelectStatement statement, long rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), "FETCH cannot be negative.");
        return FetchFirst(statement, Sql.Lit(rows));
    }

    /// <summary>
    /// <c>FETCH FIRST expr ROWS ONLY</c>, replacing any existing <c>FETCH</c> clause, for example <c>FETCH FIRST :n ROWS ONLY</c>.
    /// Works on any body except <c>VALUES</c>, and cannot be combined with <c>FOR UPDATE</c>.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="rows">The number of rows to return, such as a bind variable. Used as-is.</param>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The row count is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="rows"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement FetchFirst(this SelectStatement statement, Expression rows)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(rows);
        Validation.Throw(Validation.AttachError(statement, rows, nameof(rows)));
        RejectValues(statement, "FETCH");
        RejectForUpdateWithRowLimit(statement, "FETCH");
        statement.Fetch = new FetchClause { Count = rows };
        return statement;
    }

    /// <summary>
    /// <c>FETCH FIRST n PERCENT ROWS ONLY</c>, replacing any existing <c>FETCH</c> clause, so <c>WITH TIES</c>, <c>APPROX</c> and
    /// <c>WITH TARGET ACCURACY</c> on it are dropped.
    /// Works on any body except <c>VALUES</c>, and cannot be combined with <c>FOR UPDATE</c>. Oracle accepts a percent above 100
    /// and returns every row. Use the <see cref="Expression"/> overload for a bind variable.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="percent">The percentage of rows to return, from 0 up. Must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="percent"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement FetchFirstPercent(this SelectStatement statement, decimal percent)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (percent < 0) throw new ArgumentOutOfRangeException(nameof(percent), "FETCH PERCENT cannot be negative.");
        return FetchFirstPercent(statement, Sql.Lit(percent));
    }

    /// <summary>
    /// <c>FETCH FIRST expr PERCENT ROWS ONLY</c>, replacing any existing <c>FETCH</c> clause, for example
    /// <c>FETCH FIRST :p PERCENT ROWS ONLY</c>. Works on any body except <c>VALUES</c>, and cannot be combined with <c>FOR UPDATE</c>.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="percent">The percentage of rows to return, such as a bind variable. Used as-is.</param>
    /// <exception cref="InvalidOperationException">The statement is a <c>VALUES</c> list or has <c>FOR UPDATE</c>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The percentage is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="percent"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement FetchFirstPercent(this SelectStatement statement, Expression percent)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(percent);
        Validation.Throw(Validation.AttachError(statement, percent, nameof(percent)));
        RejectValues(statement, "FETCH");
        RejectForUpdateWithRowLimit(statement, "FETCH");
        statement.Fetch = new FetchClause { Count = percent, Percent = true };
        return statement;
    }

    /// <summary>
    /// Sets <c>WITH TIES</c> on the existing <c>FETCH</c> clause, so the last rows that tie with the final row are returned too.
    /// Ties exist only with an <c>ORDER BY</c>. Oracle accepts <c>WITH TIES</c> without one and returns the same number of rows
    /// as the plain <c>FETCH</c>, so no error is raised; the clause just has no effect.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">
    /// The statement has no <c>FETCH</c> clause; or it has <c>FOR UPDATE</c>, which Oracle does not allow with a row limit; or
    /// the <c>FETCH</c> has <c>WITH TARGET ACCURACY</c>, which the printed text cannot combine with <c>WITH TIES</c>.
    /// </exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement WithTies(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        RejectForUpdateWithRowLimit(statement, "WITH TIES");
        var fetch = statement.Fetch
            ?? throw new InvalidOperationException("WithTies needs a FETCH clause; call FetchFirst or FetchFirstPercent first.");
        if (fetch.TargetAccuracy is not null)
            throw new InvalidOperationException("WITH TIES cannot be combined with WITH TARGET ACCURACY; the printed SQL would not parse.");
        fetch.WithTies = true;
        return statement;
    }

    /// <summary>
    /// Sets <c>FOR UPDATE</c> with no column list and the default wait, replacing any existing <c>FOR UPDATE</c> clause, so an
    /// <c>OF</c> list or <c>NOWAIT</c> on it is dropped.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">
    /// The body is not a query block or a parenthesized query; the query block has <c>DISTINCT</c>, <c>UNIQUE</c> or
    /// <c>GROUP BY</c> or <c>HAVING</c>, which Oracle does not allow with <c>FOR UPDATE</c>; or the statement has <c>OFFSET</c> or <c>FETCH</c>,
    /// which Oracle does not allow either. A parenthesized body, such as <c>(SELECT ...) FOR UPDATE</c>, is checked the same
    /// way inside the parentheses, where an <c>ORDER BY</c> is also refused.
    /// </exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement ForUpdate(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        Validation.CheckForUpdate(statement);
        statement.ForUpdate = new ForUpdateClause();
        return statement;
    }

    /// <summary>
    /// Sets <c>FOR UPDATE OF</c> with the given columns, after the same checks as <see cref="ForUpdate"/>. It
    /// replaces any existing <c>FOR UPDATE</c> clause, so a wait option set before it is dropped; set the wait option after it.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="columns">Column names, not SQL text, such as <c>e.sal</c> or <c>hr.emp.sal</c>.</param>
    /// <exception cref="ArgumentException">No column is given, a name is not a plain name, a name part is an unquoted reserved word (such as <c>level</c>), or it has more than three parts.</exception>
    /// <exception cref="InvalidOperationException">The same conditions as <see cref="ForUpdate"/>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The array or one of its names is null.</exception>
    public static SelectStatement ForUpdateOf(this SelectStatement statement, params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0) throw new ArgumentException("FOR UPDATE OF needs at least one column.", nameof(columns));
        Validation.RejectNullNames(columns, nameof(columns));
        return ForUpdateOf(statement, columns.Select(c => Sql.TargetColumn(c, nameof(columns))).ToArray());
    }

    /// <summary>
    /// Sets <c>FOR UPDATE OF</c> with the given columns, after the same checks as <see cref="ForUpdate"/>. It
    /// replaces any existing <c>FOR UPDATE</c> clause, so a wait option set before it is dropped; set the wait option after it.
    /// </summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="columns">
    /// The columns. This overload is a deliberate exception to the rule that passed nodes are used as given: each part is checked for
    /// an unquoted reserved word (refused by Oracle in FOR UPDATE OF), and the other shape checks apply too (one to three parts, no
    /// outer-join marker, no attribute). These checks belong with the overload's existing shape checks.
    /// </param>
    /// <exception cref="ArgumentException">
    /// No column is given; a column has no name parts or more than three (<c>[schema.]table.column</c>); a name part is not valid
    /// (see <see cref="Sql.Col(Identifier[])"/>) or is an unquoted reserved word (such as <c>level</c>); or a column has an outer-join marker or an attribute (<c>%ROWCOUNT</c>), which
    /// <c>FOR UPDATE OF</c> does not take.
    /// </exception>
    /// <exception cref="InvalidOperationException">The same conditions as <see cref="ForUpdate"/>.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The array or one of its columns is null.</exception>
    public static SelectStatement ForUpdateOf(this SelectStatement statement, params ColumnReference[] columns)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Length == 0) throw new ArgumentException("FOR UPDATE OF needs at least one column.", nameof(columns));
        if (columns.Any(c => c is null)) throw new ArgumentNullException(nameof(columns), "A column is null.");
        foreach (var column in columns)
        {
            if (column.Parts.Count is 0 or > 3)
                throw new ArgumentException("A FOR UPDATE OF column has one to three name parts: [schema.]table.column.", nameof(columns));
            foreach (var part in column.Parts)
            {
                Sql.ValidatePart(part, nameof(columns));
                ReservedWords.Refuse(part, column.Parts, nameof(columns));
            }
            if (column.OuterJoin) throw new ArgumentException("FOR UPDATE OF cannot take an outer-join marker (+).", nameof(columns));
            if (column.Attribute is not null) throw new ArgumentException("FOR UPDATE OF cannot take an attribute such as %ROWCOUNT.", nameof(columns));
        }
        ForUpdate(statement);
        statement.ForUpdate!.Of = [.. columns];
        return statement;
    }

    /// <summary>Sets <c>NOWAIT</c> on the existing <c>FOR UPDATE</c> clause, replacing any earlier wait option.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">The statement has no <c>FOR UPDATE</c> clause.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement NoWait(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return SetLockWait(statement, "NoWait", LockWait.NoWait, null);
    }

    /// <summary>Sets <c>SKIP LOCKED</c> on the existing <c>FOR UPDATE</c> clause, replacing any earlier wait option.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <exception cref="InvalidOperationException">The statement has no <c>FOR UPDATE</c> clause.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement SkipLocked(this SelectStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return SetLockWait(statement, "SkipLocked", LockWait.SkipLocked, null);
    }

    /// <summary>Sets <c>WAIT n</c> on the existing <c>FOR UPDATE</c> clause, replacing any earlier wait option.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="seconds">The number of seconds to wait for a locked row. Zero is accepted by Oracle 18, 21 and 23.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The statement has no <c>FOR UPDATE</c> clause.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    public static SelectStatement Wait(this SelectStatement statement, int seconds)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds), "WAIT cannot be negative.");
        return SetLockWait(statement, "Wait", LockWait.Wait, Sql.Lit(seconds));
    }

    /// <summary>Sets the wait option of the existing <c>FOR UPDATE</c> clause, or throws when there is none.</summary>
    private static SelectStatement SetLockWait(SelectStatement statement, string member, LockWait wait, Expression? seconds)
    {
        var clause = statement.ForUpdate
            ?? throw new InvalidOperationException($"{member} needs a FOR UPDATE clause; call ForUpdate or ForUpdateOf first.");
        clause.Wait = wait;
        clause.WaitSeconds = seconds;
        return statement;
    }

    /// <summary>Rejects <c>OFFSET</c> or <c>FETCH</c> on a statement that already has <c>FOR UPDATE</c>, which Oracle rejects.</summary>
    private static void RejectForUpdateWithRowLimit(SelectStatement statement, string clause)
    {
        if (statement.ForUpdate is not null)
            throw new InvalidOperationException($"{clause} cannot be added to a query with FOR UPDATE: Oracle rejects that combination.");
    }

    /// <summary>Appends a common table expression to <c>WITH</c>, such as <c>WITH x AS (SELECT ...)</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="name">The name of the common table expression. A quoted and an unquoted name that fold to the same name are duplicates.</param>
    /// <param name="query">The query that defines it.</param>
    /// <exception cref="ArgumentException">The name is not a plain name, or a common table expression with that name already exists.</exception>
    /// <exception cref="InvalidOperationException">The body is a <c>VALUES</c> list.</exception>
    /// <exception cref="InvalidOperationException">The query contains itself, or contains the statement it is added to (which would make a cycle).</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The name or the query is null.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static SelectStatement With(this SelectStatement statement, string name, SelectStatement query)
    {
        Validation.Throw(CheckWith(statement, name, query));
        statement.With ??= new WithClause();
        statement.With.Ctes.Add(new CommonTableExpression { Name = Sql.SingleName(name, nameof(name)), Query = query });
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="With(SelectStatement, string, SelectStatement)"/> would succeed, without changing the statement or the
    /// query. It returns false exactly when that method would throw <see cref="InvalidOperationException"/> or
    /// <see cref="ArgumentException"/>, and <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="name">The name of the common table expression. A quoted and an unquoted name that fold to the same name are duplicates.</param>
    /// <param name="query">The query that defines it. It is not changed.</param>
    /// <param name="reason">The message of the refusal, or null when the common table expression would be added.</param>
    /// <returns>True when the common table expression would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the name or the query is null.</exception>
    public static bool CanWith(this SelectStatement statement, string name, SelectStatement query, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckWith(statement, name, query), out reason);

    /// <summary>The checks of <see cref="With(SelectStatement, string, SelectStatement)"/>, in the order they are applied. Nothing is changed.</summary>
    private static Exception? CheckWith(SelectStatement statement, string name, SelectStatement query)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(query);
        if (Validation.Try(() => Sql.SingleName(name, nameof(name)), out var cte) is { } nameError) return nameError;
        if (Validation.CycleError(query, statement) is { } cycleError) return cycleError;
        if (Validation.NestedWithFunctionError(query) is { } nestedError) return nestedError;
        if (ValuesError(statement, "WITH") is { } valuesError) return valuesError;
        if (statement.With?.Ctes.Any(c => c.Name.Value == cte!.Value) == true)
            return new ArgumentException($"A common table expression named {cte!.Value} already exists in this query.", nameof(name));
        return null;
    }

    /// <summary><c>this UNION other</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <remarks>
    /// The other query is used as given, not copied. If it has no <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c>, <c>FOR UPDATE</c>
    /// or <c>WITH</c> when this is called, its query block joins the set operation directly. Later changes to that block (such as
    /// <c>Where</c>) show in the result, but later changes to its <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c> or <c>WITH</c> do not.
    /// If it has one of those clauses, or is itself a set operation, the whole other query is printed in parentheses, and later
    /// changes to it show.
    /// </remarks>
    /// <param name="other">The query on the right, used as given (see the remarks).</param>
    /// <exception cref="InvalidOperationException">This query has ORDER BY, OFFSET, FETCH or FOR UPDATE, or the other query has a PL/SQL label, which a set operation would drop.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The other query is null.</exception>
    /// <exception cref="ArgumentException">The other query is this statement; pass a separate one.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="other"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Union(this SelectStatement statement, SelectStatement other)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddSetOperation(statement, other, SetOperator.Union, all: false, "Union");
    }

    /// <summary><c>this UNION ALL other</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <remarks>
    /// The other query is used as given, not copied. If it has no <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c>, <c>FOR UPDATE</c>
    /// or <c>WITH</c> when this is called, its query block joins the set operation directly. Later changes to that block (such as
    /// <c>Where</c>) show in the result, but later changes to its <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c> or <c>WITH</c> do not.
    /// If it has one of those clauses, or is itself a set operation, the whole other query is printed in parentheses, and later
    /// changes to it show.
    /// </remarks>
    /// <param name="other">The query on the right, used as given (see the remarks).</param>
    /// <exception cref="InvalidOperationException">This query has ORDER BY, OFFSET, FETCH or FOR UPDATE, or the other query has a PL/SQL label, which a set operation would drop.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The other query is null.</exception>
    /// <exception cref="ArgumentException">The other query is this statement; pass a separate one.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="other"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement UnionAll(this SelectStatement statement, SelectStatement other)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddSetOperation(statement, other, SetOperator.Union, all: true, "UnionAll");
    }

    /// <summary><c>this INTERSECT other</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <remarks>
    /// The other query is used as given, not copied. If it has no <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c>, <c>FOR UPDATE</c>
    /// or <c>WITH</c> when this is called, its query block joins the set operation directly. Later changes to that block (such as
    /// <c>Where</c>) show in the result, but later changes to its <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c> or <c>WITH</c> do not.
    /// If it has one of those clauses, or is itself a set operation, the whole other query is printed in parentheses, and later
    /// changes to it show.
    /// </remarks>
    /// <param name="other">The query on the right, used as given (see the remarks).</param>
    /// <exception cref="InvalidOperationException">This query has ORDER BY, OFFSET, FETCH or FOR UPDATE, or the other query has a PL/SQL label, which a set operation would drop.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The other query is null.</exception>
    /// <exception cref="ArgumentException">The other query is this statement; pass a separate one.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="other"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Intersect(this SelectStatement statement, SelectStatement other)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddSetOperation(statement, other, SetOperator.Intersect, all: false, "Intersect");
    }

    /// <summary><c>this MINUS other</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <remarks>
    /// The other query is used as given, not copied. If it has no <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c>, <c>FOR UPDATE</c>
    /// or <c>WITH</c> when this is called, its query block joins the set operation directly. Later changes to that block (such as
    /// <c>Where</c>) show in the result, but later changes to its <c>ORDER BY</c>, <c>OFFSET</c>, <c>FETCH</c> or <c>WITH</c> do not.
    /// If it has one of those clauses, or is itself a set operation, the whole other query is printed in parentheses, and later
    /// changes to it show.
    /// </remarks>
    /// <param name="other">The query on the right, used as given (see the remarks).</param>
    /// <exception cref="InvalidOperationException">This query has ORDER BY, OFFSET, FETCH or FOR UPDATE, or the other query has a PL/SQL label, which a set operation would drop.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The other query is null.</exception>
    /// <exception cref="ArgumentException">The other query is this statement; pass a separate one.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="other"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement Minus(this SelectStatement statement, SelectStatement other)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return AddSetOperation(statement, other, SetOperator.Minus, all: false, "Minus");
    }

    /// <summary>Appends a select item to the select list, such as <c>b</c>. A bare star can only be the whole list.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The expression. A bare star adds a star item.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or a bare star would sit beside other items.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The expression is null.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, Expression expression)
    {
        Validation.Throw(CheckAddColumn(statement, expression));
        AddItems(QueryBlock(statement, "AddColumn"), [SelectItems.FromExpression(expression)]);
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="AddColumn(SelectStatement, Expression)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="expression">The expression. A bare star adds a star item.</param>
    /// <param name="reason">The message of the refusal, or null when the column would be added.</param>
    /// <returns>True when the column would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement or the expression is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, Expression expression, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAddColumn(statement, expression), out reason);

    private static Exception? CheckAddColumn(SelectStatement statement, Expression expression)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(expression);
        if (Validation.AttachError(statement, expression, nameof(expression), intoBody: true) is { } cycleError) return cycleError;
        if (BlockError(statement, "AddColumn") is { } block) return block;
        return MixedStarError((QuerySpecification)statement.Body, [SelectItems.FromExpression(expression)]);
    }

    /// <summary>Appends an aliased select item to the select list, such as <c>b AS bb</c>.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The expression. A bare star cannot take an alias.</param>
    /// <param name="alias">The alias.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or a bare star would sit beside other items.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The expression or the alias is null.</exception>
    /// <exception cref="ArgumentException">The expression is a star, or the alias is not a single name, or is an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, Expression expression, string alias)
    {
        Validation.Throw(CheckAddColumn(statement, expression, alias));
        AddItems(QueryBlock(statement, "AddColumn"), [expression.As(alias)]);
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="AddColumn(SelectStatement, Expression, string)"/> would succeed, without changing the statement. It returns
    /// false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="expression">The expression. A bare star cannot take an alias.</param>
    /// <param name="alias">The alias.</param>
    /// <param name="reason">The message of the refusal, or null when the column would be added.</param>
    /// <returns>True when the column would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the expression or the alias is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, Expression expression, string alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAddColumn(statement, expression, alias), out reason);

    private static Exception? CheckAddColumn(SelectStatement statement, Expression expression, string alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.AttachError(statement, expression, nameof(expression), intoBody: true) is { } cycleError) return cycleError;
        if (BlockError(statement, "AddColumn") is { } block) return block;
        if (Validation.Try(() => expression.As(alias), out var item) is { } error) return error;
        return MixedStarError((QuerySpecification)statement.Body, [item!]);
    }

    /// <summary>Appends an aliased select item to the select list, with the alias given as an identifier node.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="expression">The expression. A bare star cannot take an alias.</param>
    /// <param name="alias">The alias node; its <see cref="Identifier.Quoted"/> decides the quoting.</param>
    /// <exception cref="InvalidOperationException">The body is not a query block, or a bare star would sit beside other items.</exception>
    /// <exception cref="ArgumentNullException">The statement, the expression or the alias is null.</exception>
    /// <exception cref="ArgumentException">The expression is a star, or the alias is empty, not a valid name, or an unquoted reserved word.</exception>
    /// <exception cref="InvalidOperationException">The <paramref name="expression"/> contains itself, or contains the statement it is attached to; the cycle is refused at the call.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, Expression expression, Identifier alias)
    {
        Validation.Throw(CheckAddColumn(statement, expression, alias));
        AddItems(QueryBlock(statement, "AddColumn"), [expression.As(alias)]);
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="AddColumn(SelectStatement, Expression, Identifier)"/> would succeed, without changing the statement. It
    /// returns false exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="expression">The expression. A bare star cannot take an alias.</param>
    /// <param name="alias">The alias node; its <see cref="Identifier.Quoted"/> decides the quoting.</param>
    /// <param name="reason">The message of the refusal, or null when the column would be added.</param>
    /// <returns>True when the column would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the expression or the alias is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, Expression expression, Identifier alias, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAddColumn(statement, expression, alias), out reason);

    private static Exception? CheckAddColumn(SelectStatement statement, Expression expression, Identifier alias)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(alias);
        if (Validation.AttachError(statement, expression, nameof(expression), intoBody: true) is { } cycleError) return cycleError;
        if (BlockError(statement, "AddColumn") is { } block) return block;
        if (Validation.Try(() => expression.As(alias), out var item) is { } error) return error;
        return MixedStarError((QuerySpecification)statement.Body, [item!]);
    }

    /// <summary>Appends a column, given as a name, or <c>*</c> / <c>q.*</c>, to the select list.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="column">A name, not SQL text.</param>
    /// <exception cref="ArgumentException">The name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block, or a bare <c>*</c> would sit beside other items.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The column is null.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement AddColumn(this SelectStatement statement, string column)
    {
        Validation.Throw(CheckAddColumn(statement, column));
        var item = SelectItems.FromName(column, nameof(column));
        AddItems(QueryBlock(statement, "AddColumn"), [item]);
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="AddColumn(SelectStatement, string)"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="column">A name, not SQL text.</param>
    /// <param name="reason">The message of the refusal, or null when the column would be added.</param>
    /// <returns>True when the column would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement or the column is null.</exception>
    public static bool CanAddColumn(this SelectStatement statement, string column, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAddColumn(statement, column), out reason);

    private static Exception? CheckAddColumn(SelectStatement statement, string column)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(column);
        if (Validation.Try(() => SelectItems.FromName(column, nameof(column)), out var item) is { } error) return error;
        if (BlockError(statement, "AddColumn") is { } block) return block;
        return MixedStarError((QuerySpecification)statement.Body, [item!]);
    }

    /// <summary>Appends several columns, each given as a name, to the select list. Every name is checked before any is added.</summary>
    /// <param name="statement">The statement to change, which is returned.</param>
    /// <param name="columns">Names, not SQL text.</param>
    /// <exception cref="ArgumentException">A name is not a plain name.</exception>
    /// <exception cref="InvalidOperationException">The body is not a query block, or a bare <c>*</c> would sit beside other items.</exception>
    /// <exception cref="ArgumentNullException">The statement is null.</exception>
    /// <exception cref="ArgumentNullException">The array or one of its names is null.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement AddColumns(this SelectStatement statement, params string[] columns)
    {
        Validation.Throw(CheckAddColumns(statement, columns));
        var items = columns.Select(c => SelectItems.FromName(c, nameof(columns))).ToList();
        AddItems(QueryBlock(statement, "AddColumns"), items);
        return statement;
    }

    /// <summary>
    /// Reports whether <see cref="AddColumns(SelectStatement, string[])"/> would succeed, without changing the statement. It returns false
    /// exactly when that method would throw <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, and
    /// <paramref name="reason"/> is the exception's message. Every name is checked before any is added, as the method does.
    /// </summary>
    /// <param name="statement">The statement that would change. It is not changed.</param>
    /// <param name="columns">Names, not SQL text.</param>
    /// <param name="reason">The message of the refusal, or null when the columns would be added.</param>
    /// <returns>True when the columns would be added.</returns>
    /// <exception cref="ArgumentNullException">The statement, the array or one of its names is null.</exception>
    public static bool CanAddColumns(this SelectStatement statement, string[] columns, [NotNullWhen(false)] out string? reason) =>
        Validation.Report(CheckAddColumns(statement, columns), out reason);

    private static Exception? CheckAddColumns(SelectStatement statement, string[] columns)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(columns);
        var items = new SelectItem[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            if (Validation.Try(() => SelectItems.FromName(columns[i], nameof(columns)), out var item) is { } error) return error;
            items[i] = item!;
        }
        if (BlockError(statement, "AddColumns") is { } block) return block;
        return MixedStarError((QuerySpecification)statement.Body, items);
    }

    /// <summary>
    /// The body as a query block. Throws with the body's type name when it is a set operation, a parenthesized query or a
    /// <c>VALUES</c> list, so the message says what the statement is.
    /// </summary>
    private static QuerySpecification QueryBlock(SelectStatement statement, string member)
    {
        Validation.Throw(BlockError(statement, member));
        return (QuerySpecification)statement.Body;
    }

    /// <summary>The error for a body that is not a query block, or null. The message says what the body is.</summary>
    private static InvalidOperationException? BlockError(SelectStatement statement, string member) =>
        statement.Body is QuerySpecification
            ? null
            : new InvalidOperationException($"{member} requires a query block; the statement body is a {statement.Body.GetType().Name}.");

    /// <summary>Rejects <c>HAVING</c> on a statement that already has <c>FOR UPDATE</c>. Oracle rejects that with ORA-01786, with or without <c>GROUP BY</c>.</summary>
    private static void RejectForUpdateHaving(SelectStatement statement, string member)
    {
        if (statement.ForUpdate is not null)
            throw new InvalidOperationException($"{member} cannot be added to a query with FOR UPDATE: Oracle rejects HAVING with FOR UPDATE (ORA-01786).");
    }

    /// <summary>Rejects <c>DISTINCT</c> and <c>GROUP BY</c> on a statement that already has <c>FOR UPDATE</c>, which Oracle rejects.</summary>
    private static void RejectForUpdate(SelectStatement statement, string member) => Validation.Throw(ForUpdateError(statement, member));

    /// <summary>The error for <c>DISTINCT</c> or <c>GROUP BY</c> on a statement with <c>FOR UPDATE</c>, or null.</summary>
    private static InvalidOperationException? ForUpdateError(SelectStatement statement, string member) =>
        statement.ForUpdate is null
            ? null
            : new InvalidOperationException($"{member} cannot be added to a query with FOR UPDATE; call ForUpdate after it instead.");

    /// <summary>Rejects a clause that would print after a <c>VALUES</c> body, which the parser does not read back.</summary>
    private static void RejectValues(SelectStatement statement, string clause) => Validation.Throw(ValuesError(statement, clause));

    /// <summary>The error for a clause that would print after a <c>VALUES</c> body, or null.</summary>
    private static InvalidOperationException? ValuesError(SelectStatement statement, string clause) =>
        statement.Body is ValuesQuery
            ? new InvalidOperationException($"{clause} cannot follow a VALUES body: the printed text would not parse.")
            : null;

    /// <summary>
    /// Checks the shape of a table reference that the caller passed in: one or two name parts, and an alias that reads back as an
    /// alias. The node is otherwise used as given; reserved words in a passed node are not inspected (only names given as strings are).
    /// </summary>
    private static Exception? TableReferenceError(TableReference table, string paramName)
    {
        if (table is NamedTable { Name.Count: 0 or > 2 })
            return new ArgumentException("A table name must have one or two parts (table or schema.table).", paramName);
        if (table is not JoinTable && table.Alias is { } alias)
            return Sql.AliasReadsBackError(alias, alias.Text ?? alias.Value, paramName);
        return null;
    }

    /// <summary>The error for a bare <c>*</c> that would sit beside another item in the list, or null.</summary>
    private static InvalidOperationException? MixedStarError(QuerySpecification query, IReadOnlyList<SelectItem> items) =>
        SelectItems.MixesBareStar([.. query.SelectList, .. items])
            ? new InvalidOperationException("A bare * cannot be combined with other select items; use a qualified star such as t.* instead.")
            : null;

    /// <summary>Appends select items after checking that the result has no bare <c>*</c> beside another item.</summary>
    private static void AddItems(QuerySpecification query, IReadOnlyList<SelectItem> items)
    {
        Validation.Throw(MixedStarError(query, items));
        query.SelectList.AddRange(items);
    }

    /// <summary>
    /// The checks of a join, in the order they are applied: the null arguments, the table, its name and alias, the body, then the
    /// <c>FROM</c> item. Returns the first error, or null. Nothing is changed.
    /// </summary>
    private static Exception? CheckJoin(SelectStatement statement, string member, JoinKind kind, TableReference table, Expression? on)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (kind != JoinKind.Cross) ArgumentNullException.ThrowIfNull(on);
        if (Validation.CycleError(table, statement, intoBody: true) is { } cycleError) return cycleError;
        if (on is not null && Validation.AttachError(statement, on, nameof(on), intoBody: true) is { } onError) return onError;
        if (Validation.NestedWithFunctionError(table) is { } nestedError) return nestedError;
        if (TableReferenceError(table, nameof(table)) is { } tableError) return tableError;
        if (BlockError(statement, member) is { } block) return block;
        if (((QuerySpecification)statement.Body).From is not { Tables.Count: > 0 })
            return new InvalidOperationException($"{member} needs a FROM item to join to; call From first.");
        return null;
    }

    private static SelectStatement AddJoin(SelectStatement statement, string member, JoinKind kind, TableReference table, Expression? on)
    {
        Validation.Throw(CheckJoin(statement, member, kind, table, on));
        var from = QueryBlock(statement, member).From!;
        // A join on the right must stay parenthesized, or the printed text would read back with a different shape.
        var right = table is JoinTable ? new ParenthesizedTable { Inner = table } : table;
        from.Tables[^1] = new JoinTable { Left = from.Tables[^1], Kind = kind, Right = right, On = on };
        return statement;
    }

    private static SelectStatement AddOrderItem(SelectStatement statement, Expression expression, bool descending, NullsOrdering? nulls)
    {
        Validation.Throw(Validation.AttachError(statement, expression, nameof(expression)));
        RejectValues(statement, "ORDER BY");
        statement.OrderBy ??= new OrderByClause();
        statement.OrderBy.Items.Add(new OrderByItem { Expression = expression, Descending = descending, Nulls = nulls });
        return statement;
    }

    private static SelectStatement AddSetOperation(SelectStatement statement, SelectStatement other, SetOperator op, bool all, string member)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(statement, other))
            throw new ArgumentException("A query cannot be combined with itself; pass a second query built or parsed separately.", nameof(other));
        Validation.Throw(Validation.AttachError(statement, other, nameof(other)));
        if (statement.OrderBy is not null || statement.Offset is not null || statement.Fetch is not null || statement.ForUpdate is not null)
            throw new InvalidOperationException(
                $"{member} cannot follow a left query with ORDER BY, OFFSET, FETCH or FOR UPDATE: that clause would apply to the " +
                "left query alone, or would move to the whole set operation. Add the ORDER BY after the set operation instead.");
        // The operand keeps its own row limiting, ordering and WITH, and a nested set operation keeps its grouping, so each
        // of those is printed inside parentheses. A plain query body joins the set operation directly.
        bool needsParentheses = other.OrderBy is not null || other.Offset is not null || other.Fetch is not null
            || other.ForUpdate is not null || other.With is not null || other.Body is SetOperation;
        // Only a plain body joins without its statement, so only then is a PL/SQL label on the other query lost. In parentheses the
        // label is not printed either, but the printed SQL then fails its read-back check, so the caller is told at print time.
        if (!needsParentheses && other.Labels.Count > 0)
            throw new InvalidOperationException(
                $"{member} cannot take a query with a PL/SQL label (<<{other.Labels[0].Value}>>): a set operation has no place for it, " +
                "and dropping it would change the query.");
        QueryExpression right = needsParentheses ? new ParenthesizedQuery { Query = other } : other.Body;
        statement.Body = new SetOperation { Left = statement.Body, Operator = op, All = all, Right = right };
        return statement;
    }
}
