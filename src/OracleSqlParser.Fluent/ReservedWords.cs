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

    /// <summary>True when the identifier is an unquoted reserved word. Quoted names are never reserved.</summary>
    internal static bool IsReserved(Identifier id) => !id.Quoted && Words.Contains(id.Value);

    /// <summary>
    /// True when an unquoted reserved word may appear in a RETURNING list. Oracle reads ROWID, SYSDATE, UID and USER there as
    /// values, so they are allowed; the other reserved words are not.
    /// </summary>
    internal static bool IsAllowedInReturning(Identifier id) => ReturningValues.Contains(id.Value);

    /// <summary>
    /// Throws when an unquoted reserved word is used as a name, such as an alias. Quoting the name (<c>"level"</c>) makes it legal.
    /// </summary>
    /// <exception cref="ArgumentException">The name is an unquoted reserved word.</exception>
    internal static void Refuse(Identifier id, string spelling, string paramName)
    {
        if (IsReserved(id))
            throw new ArgumentException(
                $"'{spelling}' is a reserved word, which Oracle does not accept unquoted as a name here. Quote it (\"{id.Value}\") to use it.",
                paramName);
    }
}
