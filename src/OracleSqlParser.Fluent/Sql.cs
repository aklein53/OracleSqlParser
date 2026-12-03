namespace OracleSqlParser.Fluent;

/// <summary>Factories that create OracleSqlParser syntax-tree nodes for the fluent builders.</summary>
/// <remarks>
/// A <c>string</c> parameter here is a name, an alias or a literal value, never SQL text. The only call that takes SQL text
/// is <c>Sql.Expr</c>, which parses its input. Names follow the parser's identifier rules: unquoted parts are
/// upper-cased, and quoted parts (<c>"MixedCase"</c>) are kept exactly.
/// </remarks>
public static partial class Sql
{
    /// <summary>A column reference such as <c>e.sal</c>, or <c>"Order"."Id"</c> for quoted names.</summary>
    /// <param name="name">The dotted column name, such as <c>e.sal</c>.</param>
    /// <returns>A new <see cref="ColumnReference"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a plain dotted name of identifiers: it is empty, has a comment, or has an expression in it. An unquoted
    /// reserved word is refused, except as a bare name: ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed alone. A qualified
    /// name may hold an unquoted reserved word only as ROWID in its last part (<c>t.rowid</c>). A bare unquoted <c>NULL</c>,
    /// <c>TRUE</c> or <c>FALSE</c> is refused: Oracle reads it as a literal, so use <see cref="Null"/> or <see cref="Lit(bool)"/>.
    /// </exception>
    public static ColumnReference Col(string name) => ExpressionColumn(name, nameof(name));

    /// <summary>
    /// The rules of <see cref="Col(string)"/>, reporting <paramref name="paramName"/> for a bad name. Used by the builders that take a
    /// name as their own parameter (OrderBy, GroupBy, PartitionBy and the others), so the report names their parameter.
    /// </summary>
    internal static ColumnReference ExpressionColumn(string name, string paramName)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);
        RejectLiteralWord(name.Trim(), name, paramName);
        var parts = Names.Parse(name, paramName);
        ReservedWords.CheckExpressionColumn(parts, paramName);
        return new() { Parts = parts };
    }

    /// <summary>
    /// Refuses a bare unquoted <c>NULL</c>, <c>TRUE</c> or <c>FALSE</c> as a column. It prints as the literal, which reads back as
    /// a literal, so the tree would not round-trip. A quoted name (<c>"NULL"</c>) is a column and is allowed. A dotted name is checked by
    /// the qualified-name rule, which refuses <c>e.NULL</c> as Oracle does.
    /// </summary>
    private static void RejectLiteralWord(string text, string original, string paramName)
    {
        if (text.Contains('.') || text.StartsWith('"')) return;
        switch (text.ToUpperInvariant())
        {
            case "NULL":
                throw new ArgumentException(
                    $"'{original}' is the NULL literal, not a column. Use Sql.Null for the NULL literal, or quote the name (\"NULL\") for a column.",
                    paramName);
            case "TRUE":
            case "FALSE":
                throw new ArgumentException(
                    $"'{original}' is a boolean literal, not a column. Use Sql.Lit(bool) for the literal, or quote the name (\"{text.ToUpperInvariant()}\") for a column.",
                    paramName);
        }
    }

    /// <summary>A column reference from identifier nodes, for callers who already have them. The nodes are used as-is.</summary>
    /// <param name="parts">The name parts, qualifier first.</param>
    /// <returns>A new <see cref="ColumnReference"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="parts"/> is null, or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">
    /// No part is given, or a part is not a valid name: a quoted part is empty or has a double quote, or an unquoted part does not read
    /// back as its value. A single unquoted part of <c>NULL</c>, <c>TRUE</c> or <c>FALSE</c> is refused, as for <see cref="Col(string)"/>.
    /// </exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static ColumnReference Col(params Identifier[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Length == 0) throw new ArgumentException("A column reference needs at least one name part.", nameof(parts));
        if (parts.Any(p => p is null)) throw new ArgumentNullException(nameof(parts), "A name part is null.");
        if (parts.Length == 1 && !parts[0].Quoted && parts[0].Value is not null)
            RejectLiteralWord(parts[0].Value, parts[0].Text ?? parts[0].Value, nameof(parts));
        foreach (var part in parts) ValidatePart(part, nameof(parts));
        ReservedWords.CheckExpressionColumn(parts, nameof(parts));
        return new ColumnReference { Parts = [.. parts.Select(CopyIdentifier)] };
    }

    /// <summary>
    /// Checks a caller's identifier before it is printed. A quoted part must be non-empty and have no double quote. An
    /// unquoted part is printed as its spelling, so that spelling must read back as one plain name whose folded value is
    /// <see cref="Identifier.Value"/>.
    /// </summary>
    internal static void ValidatePart(Identifier part, string paramName)
    {
        if (part.Value is null) throw new ArgumentException("A name part has no value.", paramName);
        if (part.Quoted)
        {
            if (part.Value.Length == 0) throw new ArgumentException("A quoted name part cannot be empty.", paramName);
            if (part.Value.Contains('"')) throw new ArgumentException($"A quoted name part cannot contain a double quote: {part.Value}", paramName);
            // Oracle rejects a NUL in a quoted name (ORA-01740): the client ends the statement text there, so it is refused here.
            if (part.Value.Contains('\0')) throw new ArgumentException("A quoted name part cannot hold a NUL character, which Oracle rejects (ORA-01740).", paramName);
            // The value must read back, inside quotes, as the same name. The parser refuses a newline, a NUL and other text it
            // cannot hold in a quoted name, and the printed SQL would fail later in ToSql, so the check is made here.
            List<Identifier> quotedRead;
            try
            {
                quotedRead = Names.Parse("\"" + part.Value + "\"", paramName);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"A quoted name part cannot hold this text: {Show(part.Value)}. {ex.Message}", paramName);
            }
            if (quotedRead.Count != 1 || !quotedRead[0].Quoted || quotedRead[0].Value != part.Value)
                throw new ArgumentException($"A quoted name part cannot hold this text: {Show(part.Value)}.", paramName);
            return;
        }
        var spelling = part.Text ?? part.Value;
        if (spelling.Length == 0 || spelling.Trim() != spelling)
            throw new ArgumentException($"'{spelling}' is not an unquoted name.", paramName);
        var read = Names.Parse(spelling, paramName);
        if (read.Count != 1 || read[0].Quoted || read[0].Value != part.Value)
            throw new ArgumentException(
                $"'{spelling}' does not read back as the unquoted name '{part.Value}'. Use Quoted = true for names that are not plain upper-case identifiers.",
                paramName);
    }

    /// <summary>Shows a name's text for a message, with control characters written as escapes.</summary>
    private static string Show(string text) => string.Concat(text.Select(c => char.IsControl(c) ? $"\\u{(int)c:X4}" : c.ToString()));

    /// <summary>A copy of an identifier node, holding only its value, quoting and spelling. Callers keep their own nodes.</summary>
    internal static Identifier CopyIdentifier(Identifier part) => new() { Value = part.Value, Quoted = part.Quoted, Text = part.Text };

    /// <summary>A single name, such as <c>emp</c> or <c>"MixedCase"</c>. Throws <see cref="ArgumentException"/> when the text is not one name.</summary>
    /// <remarks>
    /// This does not check for reserved words. Oracle rejects an unquoted reserved word as an alias or a CTE name, so the builders
    /// that take such a name refuse it; a quoted name such as <c>"LEVEL"</c> is always allowed.
    /// </remarks>
    /// <param name="name">The name.</param>
    /// <returns>A new <see cref="Identifier"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The text is empty, has dots, or is not a plain name.</exception>
    public static Identifier Id(string name)
    {
        var parts = Names.Parse(name);
        if (parts.Count != 1) throw new ArgumentException($"'{name}' must be a single name, without dots.", nameof(name));
        return parts[0];
    }

    /// <summary>A script of statements, in the order given. Print it with <c>ToSql</c>, which checks each statement.</summary>
    /// <param name="statements">The statements, in order. The nodes are used as-is.</param>
    /// <returns>A new <see cref="SqlScript"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="statements"/> is null, or a statement in it is null.</exception>
    public static SqlScript Script(params Statement[] statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        if (statements.Any(s => s is null)) throw new ArgumentNullException(nameof(statements), "A statement is null.");
        return new SqlScript { Statements = [.. statements] };
    }

    /// <summary>A table or view name such as <c>hr.emp</c>, with no alias.</summary>
    /// <param name="name">The table name: one or two parts (<c>table</c> or <c>schema.table</c>). Throws <see cref="ArgumentException"/> when it is not a plain name.</param>
    /// <returns>A new <see cref="NamedTable"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The name has more than two parts, or has an unquoted reserved word (such as <c>level</c>).</exception>
    public static NamedTable Table(string name) => new() { Name = TableName(name, nameof(name)) };

    /// <summary>A table or view name such as <c>hr.emp</c>, with an alias.</summary>
    /// <param name="name">The table name: one or two parts (<c>table</c> or <c>schema.table</c>). Throws <see cref="ArgumentException"/> when it is not a plain name.</param>
    /// <param name="alias">The alias: one name that Oracle reads back as an alias (not a keyword such as <c>LEVEL</c>, which is read as a pseudo-column).</param>
    /// <returns>A new <see cref="NamedTable"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException">The name has more than two parts, has an unquoted reserved word (such as <c>level</c>), or the alias would not read back as an alias.</exception>
    public static NamedTable Table(string name, string alias)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(alias);
        return new NamedTable { Name = TableName(name, nameof(name)), Alias = TableAlias(alias, nameof(alias)) };
    }

    /// <summary>
    /// Reads a table name: one or two parts, such as <c>t</c> or <c>schema.t</c>. No part may be an unquoted reserved word:
    /// Oracle rejects <c>FROM level</c>, <c>FROM date.t</c> and the rest with ORA-00903 (and ORA-00906 or ORA-02227 for
    /// <c>TABLE</c> and <c>CLUSTER</c>), on 23c as checked by the integration tests. Quoted names are always allowed.
    /// </summary>
    /// <exception cref="ArgumentException">The name has more than two parts, or a part is an unquoted reserved word.</exception>
    /// <summary>
    /// A table name given as text, for a caller whose parameter is not called <c>name</c>. The name is checked as
    /// <paramref name="paramName"/>, so a refusal names the caller's <c>table</c> parameter and not <c>Sql.Table</c>'s.
    /// </summary>
    internal static NamedTable TableNamed(string table, string paramName) => new() { Name = TableName(table, paramName) };

    /// <summary>The aliased form of <see cref="TableNamed(string, string)"/>; the alias is checked as <c>alias</c>.</summary>
    internal static NamedTable TableNamed(string table, string alias, string paramName) =>
        new() { Name = TableName(table, paramName), Alias = TableAlias(alias, nameof(alias)) };

    internal static List<Identifier> TableName(string name, string paramName)
    {
        var parts = Names.Parse(name, paramName);
        if (parts.Count > 2) throw new ArgumentException($"'{name}' has {parts.Count} parts; a table name is at most schema.table.", paramName);
        foreach (var part in parts) ReservedWords.Refuse(part, parts, paramName);
        return parts;
    }

    /// <summary>Reads a table alias, one name that must print and read back as that alias.</summary>
    internal static Identifier TableAlias(string alias, string paramName)
    {
        var id = SingleName(alias, paramName);
        CheckAliasReadsBack(id, alias, paramName);
        return id;
    }

    /// <summary>
    /// Checks that a table alias reads back as itself in each place the builders print one: last in <c>FROM</c>, before a
    /// comma, and before a join keyword. Oracle reads some words (LEVEL, ROWNUM, JOIN, LEFT, NATURAL, ...) as something else
    /// in one of those places. Checking by parsing keeps the rule exact, with no word list to maintain.
    /// </summary>
    internal static void CheckAliasReadsBack(Identifier id, string alias, string paramName) =>
        Validation.Throw(AliasReadsBackError(id, alias, paramName));

    /// <summary>The error <see cref="CheckAliasReadsBack"/> throws, or null when the alias reads back in every context.</summary>
    internal static ArgumentException? AliasReadsBackError(Identifier id, string alias, string paramName)
    {
        // Printed the way the generator prints a name: quoted names keep their case, and unquoted ones their spelling.
        string text = id.Quoted ? "\"" + id.Value + "\"" : id.Text ?? id.Value;
        foreach (var context in AliasContexts)
        {
            if (!ReadsBack(id, text, context.Suffix, context.Pick))
                return new ArgumentException(
                    $"'{alias}' cannot be a table alias: Oracle would not read it back as the alias {text}.", paramName);
        }
        return null;
    }

    private static readonly (string Suffix, Func<FromClause, TableReference?> Pick)[] AliasContexts =
    [
        ("", from => from.Tables.Count == 1 ? from.Tables[0] : null),
        (", u", from => from.Tables.Count == 2 ? from.Tables[0] : null),
        (" JOIN u ON 1 = 1", from => from.Tables.Count == 1 && from.Tables[0] is JoinTable { Kind: JoinKind.Inner, Natural: false } join ? join.Left : null),
    ];

    private static bool ReadsBack(Identifier id, string text, string suffix, Func<FromClause, TableReference?> pick)
    {
        try
        {
            // The text is not escaped: a quoted name with an embedded double quote is not doubled here, so the text either does not parse
            // or reads back as some other statement. Doubling it would read back as one alias with a double quote, which the other builders
            // refuse (ValidatePart), so such an alias is refused with the same "does not read back" message as before.
            if (SqlParser.ParseStatement("SELECT 1 FROM t " + text + suffix) is not SelectStatement parsed) return false;
            // The text may add a set operation (for example "x UNION SELECT 1 FROM dual"), whose body is not a query block: it does not
            // read back as the alias.
            if (parsed.Body is not QuerySpecification query) return false;
            var from = query.From;
            var table = from is null ? null : pick(from);
            return table is NamedTable { Alias: { } read } && read.Value == id.Value && read.Quoted == id.Quoted;
        }
        catch (ParseException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads a name that must be one part and not an unquoted reserved word: an alias, or a CTE name. Oracle rejects
    /// <c>AS level</c> and <c>WITH rowid AS</c>, so those are refused here.
    /// </summary>
    /// <exception cref="ArgumentException">The name has dots, or is an unquoted reserved word.</exception>
    internal static Identifier SingleName(string name, string paramName)
    {
        var parts = Names.Parse(name, paramName);
        if (parts.Count != 1) throw new ArgumentException($"'{name}' must be a single name, without dots.", paramName);
        ReservedWords.Refuse(parts[0], parts, paramName);
        return parts[0];
    }

    /// <summary>
    /// Checks an alias given as an identifier node, with the same rules as <see cref="SingleName"/>: an unquoted name must read back as
    /// its value and must not be a reserved word; a quoted name is kept as given. The quoting is <see cref="Identifier.Quoted"/>. A copy is
    /// returned, so the caller's node is not shared with the tree.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is empty, is not a valid name, or is an unquoted reserved word.</exception>
    internal static Identifier SingleAlias(Identifier alias, string paramName)
    {
        ArgumentNullException.ThrowIfNull(alias, paramName);
        ValidatePart(alias, paramName);
        ReservedWords.Refuse(alias, [alias], paramName);
        return CopyIdentifier(alias);
    }

    /// <summary>
    /// Reads a column named as the target of a <c>SET</c>, an <c>INSERT</c> column list, <c>FOR UPDATE OF</c> or a <c>MERGE</c>
    /// update. Each part must not be an unquoted reserved word, since Oracle rejects those as targets (ORA-01747, ORA-00928).
    /// Expression positions are not checked: <see cref="Col(string)"/> keeps the pseudo-columns.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a plain name, or a part is an unquoted reserved word.</exception>
    internal static ColumnReference TargetColumn(string name, string paramName)
    {
        var parts = Names.Parse(name, paramName);
        foreach (var part in parts) ReservedWords.Refuse(part, parts, paramName);
        return new ColumnReference { Parts = parts };
    }

    /// <summary>
    /// Reads a column named in a <c>RETURNING</c> list. As <see cref="TargetColumn"/>, except that ROWID, SYSDATE, UID and USER
    /// are allowed unquoted, because Oracle reads them there as values.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a plain name, or a part is an unquoted reserved word.</exception>
    internal static ColumnReference ReturningColumn(string name, string paramName)
    {
        var parts = Names.Parse(name, paramName);
        ReservedWords.CheckReturningColumn(parts, paramName);
        return new ColumnReference { Parts = parts };
    }
}
