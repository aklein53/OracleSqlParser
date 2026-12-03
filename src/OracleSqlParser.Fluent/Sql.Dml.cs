namespace OracleSqlParser.Fluent;

public static partial class Sql
{
    /// <summary>An <c>INSERT INTO</c> statement for a table, with no alias. Add columns and rows with the chain.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <returns>A new <see cref="InsertStatement"/> with no rows yet.</returns>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word.</exception>
    public static InsertStatement InsertInto(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return InsertInto(TableNamed(table, nameof(table)));
    }

    /// <summary>An <c>INSERT INTO</c> statement for a table, with an alias. Add columns and rows with the chain.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The single-name alias.</param>
    /// <returns>A new <see cref="InsertStatement"/> with no rows yet.</returns>
    /// <exception cref="ArgumentNullException">The table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word; or the alias is not a single name that reads back as an alias.</exception>
    public static InsertStatement InsertInto(string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(table);
        return InsertInto(TableNamed(table, alias, nameof(table)));
    }

    /// <summary>An <c>INSERT INTO</c> statement for a table reference.</summary>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <returns>A new <see cref="InsertStatement"/> with no rows yet.</returns>
    public static InsertStatement InsertInto(TableReference table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new InsertStatement { Target = table };
    }

    /// <summary>An <c>UPDATE</c> statement for a table, with no alias. Add assignments with <c>Set</c>.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <returns>A new <see cref="UpdateStatement"/> with no assignments yet.</returns>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word.</exception>
    public static UpdateStatement Update(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Update(TableNamed(table, nameof(table)));
    }

    /// <summary>An <c>UPDATE</c> statement for a table, with an alias. Add assignments with <c>Set</c>.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The single-name alias.</param>
    /// <returns>A new <see cref="UpdateStatement"/> with no assignments yet.</returns>
    /// <exception cref="ArgumentNullException">The table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word; or the alias is not a single name that reads back as an alias.</exception>
    public static UpdateStatement Update(string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Update(TableNamed(table, alias, nameof(table)));
    }

    /// <summary>An <c>UPDATE</c> statement for a table reference.</summary>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <returns>A new <see cref="UpdateStatement"/> with no assignments yet.</returns>
    public static UpdateStatement Update(TableReference table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new UpdateStatement { Target = table, Set = new SetClause { Items = [] } };
    }

    /// <summary>A <c>DELETE FROM</c> statement for a table, with no alias.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <returns>A new <see cref="DeleteStatement"/> with no condition.</returns>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word.</exception>
    public static DeleteStatement DeleteFrom(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return DeleteFrom(TableNamed(table, nameof(table)));
    }

    /// <summary>A <c>DELETE FROM</c> statement for a table, with an alias.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The single-name alias.</param>
    /// <returns>A new <see cref="DeleteStatement"/> with no condition.</returns>
    /// <exception cref="ArgumentNullException">The table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word; or the alias is not a single name that reads back as an alias.</exception>
    public static DeleteStatement DeleteFrom(string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(table);
        return DeleteFrom(TableNamed(table, alias, nameof(table)));
    }

    /// <summary>A <c>DELETE FROM</c> statement for a table reference.</summary>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <returns>A new <see cref="DeleteStatement"/> with no condition.</returns>
    public static DeleteStatement DeleteFrom(TableReference table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new DeleteStatement { Target = table };
    }

    /// <summary>A <c>MERGE INTO</c> statement for a table, with no alias. Set the source with <c>Using</c> and the join with <c>On</c>.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <returns>A new <see cref="MergeStatement"/> with no source, condition or clauses yet.</returns>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word.</exception>
    public static MergeStatement MergeInto(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return MergeInto(TableNamed(table, nameof(table)));
    }

    /// <summary>A <c>MERGE INTO</c> statement for a table, with an alias. Set the source with <c>Using</c> and the join with <c>On</c>.</summary>
    /// <param name="table">The dotted table name, such as <c>hr.emp</c>.</param>
    /// <param name="alias">The single-name alias.</param>
    /// <returns>A new <see cref="MergeStatement"/> with no source, condition or clauses yet.</returns>
    /// <exception cref="ArgumentNullException">The table or the alias is null.</exception>
    /// <exception cref="ArgumentException">The table name is not a plain name, has more than two parts, or has an unquoted reserved word; or the alias is not a single name that reads back as an alias.</exception>
    public static MergeStatement MergeInto(string table, string alias)
    {
        ArgumentNullException.ThrowIfNull(table);
        return MergeInto(TableNamed(table, alias, nameof(table)));
    }

    /// <summary>A <c>MERGE INTO</c> statement for a table reference.</summary>
    /// <param name="table">The table reference, used as given: ToSql checks that the printed SQL reads back as this tree, but it does not catch a reserved name inside a node you pass in: Oracle rejects, for example, FROM level with ORA-00903.</param>
    /// <returns>A new <see cref="MergeStatement"/> with no source, condition or clauses yet.</returns>
    public static MergeStatement MergeInto(TableReference table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new MergeStatement { Target = table, Source = Placeholders.NewSource(), On = Placeholders.NewCondition() };
    }
}
