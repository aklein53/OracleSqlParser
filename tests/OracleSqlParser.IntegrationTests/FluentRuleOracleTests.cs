using Oracle.ManagedDataAccess.Client;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// The combinations OracleSqlParser.Fluent refuses, run on Oracle: each must fail, and the same statement without the problem
/// must run. Fluent follows 19c, which has no free image; these forms were checked by hand on Oracle XE 18 and 21, which
/// reject all of them. Oracle 23 builds differ in the error they raise (ORA-02014 before 23.26, ORA-01786 from 23.26), so a
/// form passes with either. Forms that newer 23 builds accept are not run here: plain FETCH FIRST n ROWS ONLY with
/// FOR UPDATE, and SELECT *, x (accepted from 23.26). Fluent refuses them because 18 and 21 reject them.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentRuleOracleTests(OracleFixture db)
{
    private static readonly int[] RowLimit = [2014, 1786];

    public static TheoryData<string, int[], string> RefusedForms => new()
    {
        { "SELECT a FROM zf_t OFFSET 1 ROWS FOR UPDATE", RowLimit, "SELECT a FROM zf_t FOR UPDATE" },
        { "SELECT a FROM zf_t ORDER BY a FETCH FIRST 1 ROWS WITH TIES FOR UPDATE", RowLimit, "SELECT a FROM zf_t ORDER BY a FOR UPDATE" },
        { "SELECT DISTINCT a FROM zf_t FOR UPDATE", [1786], "SELECT a FROM zf_t FOR UPDATE" },
        { "SELECT a FROM zf_t GROUP BY a FOR UPDATE", [1786], "SELECT a FROM zf_t FOR UPDATE" },
        { "SELECT a FROM zf_t UNION SELECT a FROM zf_u FOR UPDATE", [1786], "SELECT a FROM zf_t FOR UPDATE" },
        { "(SELECT DISTINCT a FROM zf_t) FOR UPDATE", [1786], "(SELECT a FROM zf_t) FOR UPDATE" },
        { "(SELECT a FROM zf_t ORDER BY a) FOR UPDATE", [907], "(SELECT a FROM zf_t) ORDER BY a FOR UPDATE" },
        { "INSERT INTO zf_t (a, a) VALUES (1, 2)", [957], "INSERT INTO zf_t (a, b) VALUES (1, 2)" },
        { "UPDATE zf_t SET a = 1, a = 2", [957], "UPDATE zf_t SET a = 1, b = 2" },
        // The alias LEVEL reads as a pseudo-column after the subquery, so the ON keyword is missing (ORA-00969 on 18 and 21).
        { "MERGE INTO zf_t t USING (SELECT a FROM zf_u) level ON (t.a = level.a) WHEN MATCHED THEN UPDATE SET t.b = 1", [969],
          "MERGE INTO zf_t t USING (SELECT a FROM zf_u) u ON (t.a = u.a) WHEN MATCHED THEN UPDATE SET t.b = 1" },
        // ORA-00905 on 18 and 21.
        { "MERGE INTO zf_t t USING zf_u u ON (t.a = u.a) WHEN MATCHED THEN UPDATE SET t.b = 1 WHEN MATCHED THEN UPDATE SET t.b = 2", [2000],
          "MERGE INTO zf_t t USING zf_u u ON (t.a = u.a) WHEN MATCHED THEN UPDATE SET t.b = 1" },
    };

    [SkippableTheory]
    [MemberData(nameof(RefusedForms))]
    public async Task OracleRejectsWhatFluentRefuses(string refused, int[] ora, string control)
    {
        db.SkipIfUnavailable();
        await WithTables(async c =>
        {
            var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, refused));
            Assert.Contains(ex.Number, ora);
            await Run(c, control);
        });
    }

    [SkippableFact]
    public async Task ForUpdateOnAParenthesizedQueryRuns()
    {
        db.SkipIfUnavailable();
        var sql = ((SelectStatement)SqlParser.ParseStatement("(SELECT a FROM zf_t WHERE a = 1)")).ForUpdate().ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("(SELECT a FROM zf_t WHERE a = 1) FOR UPDATE", sql);
        await WithTables(c => Run(c, sql));
    }

    private async Task WithTables(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        foreach (var s in new[] { "CREATE TABLE zf_t (a NUMBER, b NUMBER)", "CREATE TABLE zf_u (a NUMBER, b NUMBER)", "INSERT INTO zf_t VALUES (1, 1)", "INSERT INTO zf_t VALUES (2, 2)", "INSERT INTO zf_u VALUES (1, 5)", "COMMIT" })
            await OracleFixture.ExecAsync(c, s);
        try
        {
            await body(c);
        }
        finally
        {
            await OracleFixture.ExecAsync(c, "ROLLBACK");
            await OracleFixture.ExecAsync(c, "DROP TABLE zf_t PURGE");
            await OracleFixture.ExecAsync(c, "DROP TABLE zf_u PURGE");
        }
    }

    private static async Task Run(OracleConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        if (sql.StartsWith("SELECT") || sql.StartsWith("("))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) { }
        }
        else await cmd.ExecuteNonQueryAsync();
    }
}
