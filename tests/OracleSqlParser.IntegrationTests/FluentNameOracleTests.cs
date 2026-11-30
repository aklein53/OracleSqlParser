using System.Data;
using Oracle.ManagedDataAccess.Client;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// The reserved-word, bind-name and numeric-literal rules OracleSqlParser.Fluent applies, run on Oracle. Each form Fluent
/// refuses must fail on Oracle with one of the codes listed; the controls must run. The codes are those of Oracle 23 and
/// Oracle XE 18: they differ only in the ORA-03050 (23) and ORA-01747 (18) raised for a reserved column name in SET,
/// FOR UPDATE OF and MERGE.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentNameOracleTests(OracleFixture db)
{
    /// <summary>The unquoted reserved words that Fluent refuses as aliases, CTE names, SET and INSERT targets, and bind names.</summary>
    private static readonly string[] ReservedNames = ["level", "rownum", "sysdate", "user", "uid", "rowid", "mode", "size", "date"];

    public static TheoryData<string, string, int[]> RefusedNameForms => new()
    {
        { "alias", "SELECT x AS {0} FROM zf_t", new[] { 923 } },
        { "cte", "WITH {0} AS (SELECT 1 x FROM dual) SELECT x FROM {0}", new[] { 903 } },
        { "set", "UPDATE zf_t SET {0} = 1", new[] { 1747, 3050 } },
        { "insert", "INSERT INTO zf_t ({0}) VALUES (1)", new[] { 928 } },
        { "for update of", "SELECT a FROM zf_t FOR UPDATE OF {0}", new[] { 1747, 3050 } },
        { "merge update", "MERGE INTO zf_t USING zf_u u ON (1 = 1) WHEN MATCHED THEN UPDATE SET {0} = 1", new[] { 1747, 3050 } },
    };

    [SkippableTheory]
    [MemberData(nameof(RefusedNameForms))]
    public async Task OracleRejectsUnquotedReservedNames(string form, string template, int[] codes)
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            foreach (var word in ReservedNames)
            {
                var sql = string.Format(template, word);
                var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, sql));
                Assert.True(Array.IndexOf(codes, ex.Number) >= 0, $"{form} '{word}': ORA-{ex.Number:D5} from: {sql}");
            }
        });
    }

    [SkippableTheory]
    [InlineData("SELECT a AS \"level\" FROM zf_t")]
    [InlineData("WITH \"level\" AS (SELECT 1 x FROM dual) SELECT x FROM \"level\"")]
    [InlineData("UPDATE zf_t SET \"Q\" = 1")]
    [InlineData("INSERT INTO zf_t (\"Q\") VALUES (1)")]
    [InlineData("SELECT a FROM zf_t FOR UPDATE OF \"Q\"")]
    public async Task QuotedNamesRun(string sql)
    {
        db.SkipIfUnavailable();
        await WithTables(c => Run(c, sql));
    }

    [SkippableFact]
    public async Task PseudoColumnsRunInExpressionPosition()
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            await Run(c, "SELECT SYSDATE, ROWNUM, LEVEL, USER, UID, ROWID FROM zf_t CONNECT BY LEVEL <= 1");
            await Run(c, "SELECT a FROM zf_t WHERE ROWNUM <= 1");
        });
    }

    [SkippableTheory]
    [InlineData("date")]
    [InlineData("level")]
    [InlineData("uid")]
    [InlineData("rowid")]
    public async Task OracleRejectsReservedBindNames(string name)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await using var cmd = c.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"SELECT 1 FROM dual WHERE 1 = :{name}";
        cmd.Parameters.Add(new OracleParameter(name, 1));
        var ex = await Assert.ThrowsAsync<OracleException>(async () =>
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) { }
        });
        Assert.Equal(1745, ex.Number);
    }

    [SkippableFact]
    public async Task OracleRunsNonReservedBindName()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await using var cmd = c.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = "SELECT 1 FROM dual WHERE 1 = :min";
        cmd.Parameters.Add(new OracleParameter("min", 1));
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
    }

    [SkippableTheory]
    [InlineData("9.99E125")]
    [InlineData("-9.99E125")]
    [InlineData("1E125")]
    [InlineData("1E-130")]
    [InlineData("1E-131")]
    public async Task OracleAcceptsNumberLiteralsInRange(string literal)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Run(c, $"SELECT {literal} FROM dual");
    }

    [SkippableTheory]
    [InlineData("1E126")]
    [InlineData("-1E126")]
    [InlineData("1.7976931348623157E+308")]
    public async Task OracleRejectsNumberLiteralsOutOfRange(string literal)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT {literal} FROM dual"));
        Assert.Equal(1426, ex.Number);
    }

    [SkippableFact]
    public async Task FluentLitDoubleBoundaryMatchesOracle()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Run(c, "SELECT " + Sql.Lit(9.99E125).ToSql() + " FROM dual");
        await Run(c, "SELECT " + Sql.Lit(-9.99E125).ToSql() + " FROM dual");
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(1E126));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(-1E126));
    }

    /// <summary>RETURNING reads ROWID, SYSDATE, UID and USER as values, but rejects the other reserved words (ORA-00976 for pseudo-columns, ORA-00936 for the rest).</summary>
    [SkippableTheory]
    [InlineData("level", 976)]
    [InlineData("rownum", 976)]
    [InlineData("date", 936)]
    public async Task OracleRejectsReservedNamesInReturning(string word, int code)
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            var ex = await Assert.ThrowsAsync<OracleException>(() => RunReturning(c, word));
            Assert.Equal(code, ex.Number);
        });
    }

    [SkippableTheory]
    [InlineData("rowid")]
    [InlineData("sysdate")]
    [InlineData("uid")]
    [InlineData("user")]
    public async Task OracleAcceptsPseudoColumnsInReturning(string word)
    {
        db.SkipIfUnavailable();
        await WithTables(c => RunReturning(c, word));
    }

    /// <summary>
    /// Every word in Fluent's reserved list (ReservedWords.cs, which includes EXCEPT). Oracle 23 rejects each one as a table
    /// name or as a schema part, with ORA-00903; TABLE gives ORA-00906 and CLUSTER gives ORA-02227 as their first error.
    /// </summary>
    private static readonly string[] ReservedTableWords =
    [
        "access", "add", "all", "alter", "and", "any", "as", "asc", "audit", "between", "by", "char", "check",
        "cluster", "column", "comment", "compress", "connect", "create", "current", "date", "decimal", "default",
        "delete", "desc", "distinct", "drop", "else", "except", "exclusive", "exists", "file", "float", "for", "from",
        "grant", "group", "having", "identified", "immediate", "in", "increment", "index", "initial", "insert",
        "integer", "intersect", "into", "is", "level", "like", "lock", "long", "maxextents", "minus", "mlslabel",
        "mode", "modify", "noaudit", "nocompress", "not", "nowait", "null", "number", "of", "offline", "on", "online",
        "option", "or", "order", "pctfree", "prior", "public", "raw", "rename", "resource", "revoke", "row", "rowid",
        "rownum", "rows", "select", "session", "set", "share", "size", "smallint", "start", "successful", "synonym",
        "sysdate", "table", "then", "to", "trigger", "uid", "union", "unique", "update", "user", "validate", "values",
        "varchar", "varchar2", "view", "whenever", "where", "with",
    ];

    [SkippableFact]
    public async Task OracleRejectsEveryFluentReservedWordAsTableName()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        foreach (var word in ReservedTableWords)
        {
            foreach (var sql in new[] { $"SELECT 1 FROM {word}", $"SELECT 1 FROM {word}.zf_t" })
            {
                var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, sql));
                Assert.True(ex.Number is 903 or 906 or 2227, $"table '{word}': ORA-{ex.Number:D5} from: {sql}");
            }
            Assert.Throws<ArgumentException>(() => Sql.Table(word));
            Assert.Throws<ArgumentException>(() => Sql.Table(word + ".zf_t"));
        }
    }

    [SkippableTheory]
    [InlineData("SELECT 1 FROM \"LEVEL\"")]
    [InlineData("SELECT 1 FROM \"LEVEL\".zf_t")]
    [InlineData("SELECT 1 FROM offset")]
    [InlineData("SELECT 1 FROM zf_nosuch")]
    public async Task OracleReadsQuotedAndNonReservedTableNamesAsTables(string sql)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, sql));
        Assert.Equal(942, ex.Number);
    }

    [SkippableFact]
    public async Task OracleRejectsExceptInEveryNamePosition()
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            // Oracle 23 rejects EXCEPT everywhere (Oracle 18 accepts it as a name, which is why Fluent refuses it on both).
            var cases = new (string Sql, int[] Codes)[]
            {
                ("SELECT x AS except FROM zf_t", [928]),
                ("WITH except AS (SELECT 1 x FROM dual) SELECT x FROM except", [903]),
                ("UPDATE zf_t SET except = 1", [1747, 3050]),
                ("INSERT INTO zf_t (except) VALUES (1)", [928]),
                ("SELECT a FROM zf_t FOR UPDATE OF except", [1747, 3050]),
                ("MERGE INTO zf_t USING zf_u u ON (1 = 1) WHEN MATCHED THEN UPDATE SET except = 1", [1747, 3050]),
                ("SELECT 1 FROM except", [903]),
            };
            foreach (var (sql, codes) in cases)
            {
                var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, sql));
                Assert.True(Array.IndexOf(codes, ex.Number) >= 0, $"ORA-{ex.Number:D5} from: {sql}");
            }
        });
        await using var quoted = await db.OpenAppAsync();
        await Run(quoted, "SELECT 1 AS \"EXCEPT\" FROM dual");
    }

    /// <summary>The words Oracle reads bare in expression position: pseudo-columns and NULL (LEVEL is checked separately, it needs CONNECT BY).</summary>
    private static readonly string[] BareExpressionWords = ["rowid", "rownum", "sysdate", "uid", "user", "null"];

    [SkippableFact]
    public async Task OracleRejectsEveryOtherReservedWordAsBareColumn()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        foreach (var word in ReservedTableWords)
        {
            if (Array.IndexOf(BareExpressionWords, word) >= 0 || word == "level") continue;
            await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT {word} FROM dual"));
            Assert.Throws<ArgumentException>(() => Sql.Col(word));
        }
    }

    [SkippableTheory]
    [InlineData("rowid")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    [InlineData("uid")]
    [InlineData("user")]
    public async Task OracleReadsBarePseudoColumnsAndFluentBuildsThem(string word)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Run(c, $"SELECT {word} FROM dual");
        Assert.NotNull(Sql.Col(word));
    }

    [SkippableFact]
    public async Task OracleReadsLevelAsAPseudoColumnAndFluentBuildsIt()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Run(c, "SELECT LEVEL FROM dual CONNECT BY LEVEL <= 1");
        Assert.NotNull(Sql.Col("LEVEL"));
    }

    [SkippableFact]
    public async Task OracleRejectsEveryReservedWordAsQualifiedColumnExceptRowid()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Run(c, "SELECT dual.rowid FROM dual");
        Assert.NotNull(Sql.Col("dual.rowid"));
        foreach (var word in ReservedTableWords)
        {
            if (word == "rowid") continue;
            await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT dual.{word} FROM dual"));
            Assert.Throws<ArgumentException>(() => Sql.Col("dual." + word));
        }
    }

    [SkippableFact]
    public async Task OracleRejectsEveryReservedWordAsAQualifierAndAStar()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        foreach (var word in ReservedTableWords)
        {
            await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT {word}.x FROM dual"));
            Assert.Throws<ArgumentException>(() => Sql.Col(word + ".x"));
            await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT {word}.* FROM dual"));
            Assert.Throws<ArgumentException>(() => Sql.Star(word));
        }
    }

    [SkippableTheory]
    [InlineData("except")]
    [InlineData("mode")]
    [InlineData("level")]
    [InlineData("sysdate")]
    [InlineData("date")]
    public async Task OracleRejectsAReservedWordAsAFunctionNameAndFluentRefusesIt(string word)
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Assert.ThrowsAsync<OracleException>(() => Run(c, $"SELECT {word}(1) FROM dual"));
        Assert.Throws<ArgumentException>(() => Sql.Func(word, Sql.Lit(1)));
        Assert.Throws<ArgumentException>(() => Sql.Func("dual." + word, Sql.Lit(1)));
    }

    [SkippableFact]
    public async Task OracleRejectsSelectOfBareExceptAndFluentRefusesIt()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        await Assert.ThrowsAsync<OracleException>(() => Run(c, "SELECT except FROM dual"));
        Assert.Throws<ArgumentException>(() => Sql.Select("except"));
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("zf_t").OrderBy("except"));
    }

    /// <summary>RETURNING reads a bare ROWID, SYSDATE, UID or USER as a value, and a qualified name only with ROWID last (R1).</summary>
    [SkippableTheory]
    [InlineData("zf_t.rowid")]
    [InlineData("rowid")]
    [InlineData("sysdate")]
    [InlineData("uid")]
    [InlineData("user")]
    public async Task OracleAcceptsReturningColumnsThatFluentAccepts(string column)
    {
        db.SkipIfUnavailable();
        await WithTables(c => RunReturning(c, column));
        Assert.NotNull(Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning([column], [":out"]));
    }

    [SkippableTheory]
    [InlineData("zf_t.sysdate")]
    [InlineData("zf_t.user")]
    [InlineData("zf_t.uid")]
    [InlineData("sysdate.x")]
    [InlineData("user.t")]
    [InlineData("rowid.a")]
    public async Task OracleRejectsReturningColumnsThatFluentRefuses(string column)
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            await Assert.ThrowsAsync<OracleException>(() => RunReturning(c, column));
        });
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning([column], [":out"]));
    }

    /// <summary>A quoted alias holding CR or tab is read by Oracle, and Fluent prints it as the same name.</summary>
    [SkippableTheory]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    public async Task OracleReadsQuotedControlCharacterAliases(string value)
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select(Sql.Lit(1).As(new Identifier { Value = value, Quoted = true })).From("dual").ToSql(target: OracleVersion.Oracle19);
        await using var c = await db.OpenAppAsync();
        await Run(c, sql);
    }

    /// <summary>NUL in a quoted alias: Oracle rejects it (ORA-01740), so Fluent refuses the name at the call.</summary>
    [SkippableFact]
    public async Task OracleRejectsNulInAQuotedAliasAndFluentRefusesIt()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, "SELECT 1 AS \"a\0b\" FROM dual"));
        Assert.Equal(1740, ex.Number);
        Assert.Throws<ArgumentException>(() => Sql.Lit(1).As(new Identifier { Value = "a\0b", Quoted = true }));
    }

    private static async Task RunReturning(OracleConnection c, string word)
    {
        await using var cmd = c.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"DELETE FROM zf_t WHERE 1 = 0 RETURNING {word} INTO :x";
        cmd.Parameters.Add(new OracleParameter("x", OracleDbType.Varchar2, 4000) { Direction = ParameterDirection.Output });
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task WithTables(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        foreach (var s in new[] { "CREATE TABLE zf_t (a NUMBER, \"Q\" NUMBER)", "CREATE TABLE zf_u (a NUMBER)", "COMMIT" })
            await OracleFixture.ExecAsync(c, s);
        try
        {
            await body(c);
        }
        finally
        {
            await OracleFixture.ExecAsync(c, "DROP TABLE zf_t PURGE");
            await OracleFixture.ExecAsync(c, "DROP TABLE zf_u PURGE");
        }
    }

    private static async Task Run(OracleConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        if (sql.StartsWith("SELECT") || sql.StartsWith("WITH"))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) { }
        }
        else await cmd.ExecuteNonQueryAsync();
    }
}
