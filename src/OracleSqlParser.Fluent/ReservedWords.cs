namespace OracleSqlParser.Fluent;

/// <summary>
/// Unquoted words that Oracle does not accept as a name in the places Fluent takes one: an alias, a CTE name, a table name (any
/// part of it), a column on the left of <c>SET</c>, in an <c>INSERT</c> column list, in <c>FOR UPDATE OF</c>, in a <c>MERGE</c>
/// update, a <c>RETURNING</c> target (except ROWID, SYSDATE, UID and USER), and a bind name.
/// </summary>
/// <remarks>
/// The list is V$RESERVED_WORDS with <c>RESERVED = 'Y'</c> on Oracle 23, plus the pseudo-columns and words that Oracle 18 and 23
/// both reject in those places (LEVEL, ROWNUM, SYSDATE, USER, UID, ROWID, FILE and others). Each is rejected in the name
/// positions with ORA-00923, ORA-00903, ORA-01747, ORA-03050, ORA-00928 or ORA-01745 (bind names). Two exceptions:
/// <c>COLUMN_VALUE</c> and <c>NESTED_TABLE_ID</c> are accepted as names by both, so they are not here either.
/// <c>EXCEPT</c> is here although Oracle 18 accepts it as a name: Oracle 23 rejects it in every name position, and the same
/// application SQL runs on both versions, so Fluent refuses it everywhere and the SQL it builds is valid on 18 and 23.
/// Pseudo-columns are still valid in expression position, where <see cref="Sql.Col(string)"/> builds them.
/// </remarks>
internal static class ReservedWords
{
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "ACCESS", "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "AUDIT", "BETWEEN", "BY", "CHAR", "CHECK", "CLUSTER",
        "COLUMN", "COMMENT", "COMPRESS", "CONNECT", "CREATE", "CURRENT", "DATE", "DECIMAL", "DEFAULT", "DELETE", "DESC",
        "DISTINCT", "DROP", "ELSE", "EXCEPT", "EXCLUSIVE", "EXISTS", "FILE", "FLOAT", "FOR", "FROM", "GRANT", "GROUP", "HAVING",
        "IDENTIFIED", "IMMEDIATE", "IN", "INCREMENT", "INDEX", "INITIAL", "INSERT", "INTEGER", "INTERSECT", "INTO", "IS",
        "LEVEL", "LIKE", "LOCK", "LONG", "MAXEXTENTS", "MINUS", "MLSLABEL", "MODE", "MODIFY", "NOAUDIT", "NOCOMPRESS",
        "NOT", "NOWAIT", "NULL", "NUMBER", "OF", "OFFLINE", "ON", "ONLINE", "OPTION", "OR", "ORDER", "PCTFREE", "PRIOR",
        "PUBLIC", "RAW", "RENAME", "RESOURCE", "REVOKE", "ROW", "ROWID", "ROWNUM", "ROWS", "SELECT", "SESSION", "SET",
        "SHARE", "SIZE", "SMALLINT", "START", "SUCCESSFUL", "SYNONYM", "SYSDATE", "TABLE", "THEN", "TO", "TRIGGER", "UID",
        "UNION", "UNIQUE", "UPDATE", "USER", "VALIDATE", "VALUES", "VARCHAR", "VARCHAR2", "VIEW", "WHENEVER", "WHERE", "WITH",
    };

    /// <summary>The pseudo-columns Oracle accepts unquoted in a RETURNING list, where they are values rather than names.</summary>
    private static readonly HashSet<string> ReturningValues = new(StringComparer.Ordinal) { "ROWID", "SYSDATE", "UID", "USER" };

    /// <summary>The pseudo-columns Oracle reads as columns, unquoted, in expression position (a bare name in a select list or condition).</summary>
    private static readonly HashSet<string> ExpressionPseudoColumns = new(StringComparer.Ordinal)
    {
        "ROWID", "ROWNUM", "SYSDATE", "UID", "USER", "LEVEL",
    };

    /// <summary>True when the identifier is an unquoted reserved word. Quoted names are never reserved.</summary>
    internal static bool IsReserved(Identifier id) => !id.Quoted && Words.Contains(id.Value);

    /// <summary>
    /// True when an unquoted reserved word may appear in a RETURNING list. Oracle reads ROWID, SYSDATE, UID and USER there as
    /// values, so they are allowed; the other reserved words are not. Only as a single name: see <see cref="CheckReturningColumn"/>.
    /// </summary>
    internal static bool IsAllowedInReturning(Identifier id) => ReturningValues.Contains(id.Value);

    /// <summary>The text of a name as Oracle reads it: quoted parts keep their quotes, unquoted parts keep their spelling.</summary>
    internal static string Spell(IReadOnlyList<Identifier> parts) =>
        string.Join(".", parts.Select(p => p.Quoted ? "\"" + p.Value + "\"" : p.Text ?? p.Value));

    /// <summary>
    /// Throws when the part is an unquoted reserved word. The message names the part, and the whole name when it is dotted,
    /// so <c>hr.level</c> reports <c>'level' in 'hr.level'</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The part is an unquoted reserved word.</exception>
    internal static void Refuse(Identifier id, IReadOnlyList<Identifier> parts, string paramName)
    {
        if (!IsReserved(id)) return;
        string part = id.Text ?? id.Value;
        string where = parts.Count > 1 ? $"'{part}' in '{Spell(parts)}'" : $"'{part}'";
        throw new ArgumentException(
            $"{where} is a reserved word, which Oracle does not accept unquoted as a name here. Quote it (\"{id.Value}\") to use it.",
            paramName);
    }

    /// <summary>
    /// The rule for a column in expression position (<c>Sql.Col</c>). A single name may be a pseudo-column (ROWID, ROWNUM, SYSDATE,
    /// UID, USER, LEVEL), and every other unquoted reserved word is refused, as Oracle refuses it (ORA-00936). A qualified name may
    /// not have an unquoted reserved word in any part, except ROWID as its last part: Oracle rejects <c>t.sysdate</c> (ORA-03050)
    /// but reads <c>t.rowid</c>.
    /// </summary>
    internal static void CheckExpressionColumn(IReadOnlyList<Identifier> parts, string paramName)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (!IsReserved(part)) continue;
            bool allowed = parts.Count == 1
                ? ExpressionPseudoColumns.Contains(part.Value)
                : i == parts.Count - 1 && part.Value == "ROWID";
            if (!allowed) Refuse(part, parts, paramName);
        }
    }

    /// <summary>
    /// The rule for the qualifier of a star (<c>q.*</c>): no part may be an unquoted reserved word. Oracle rejects every one, ROWID
    /// included (ORA-03050 or ORA-01747).
    /// </summary>
    internal static void CheckStarQualifier(IReadOnlyList<Identifier> parts, string paramName)
    {
        foreach (var part in parts) Refuse(part, parts, paramName);
    }

    /// <summary>
    /// The rule for a function name (<c>Sql.Func</c>): no part may be an unquoted reserved word. Oracle never reads one as a function
    /// name, and the pseudo-columns give ORA-00923 when called (<c>SYSDATE(1)</c>).
    /// </summary>
    internal static void CheckFunctionName(IReadOnlyList<Identifier> parts, string paramName)
    {
        foreach (var part in parts) Refuse(part, parts, paramName);
    }

    /// <summary>
    /// The rule for a RETURNING column. ROWID, SYSDATE, UID and USER are read as values only as a single name, or as ROWID at the end
    /// of a qualified name. Oracle rejects <c>t.sysdate</c> (ORA-03050), <c>user.t</c> and <c>rowid.a</c> (ORA-01747).
    /// </summary>
    internal static void CheckReturningColumn(IReadOnlyList<Identifier> parts, string paramName)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (!IsReserved(part)) continue;
            bool allowed = parts.Count == 1
                ? IsAllowedInReturning(part)
                : i == parts.Count - 1 && part.Value == "ROWID";
            if (!allowed) Refuse(part, parts, paramName);
        }
    }
}
