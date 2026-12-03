using Oracle.ManagedDataAccess.Client;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// A query with <c>WITH FUNCTION</c> is valid only as the top-level statement. Oracle 23 rejects each nested form below with ORA-32034,
/// and Fluent refuses the same forms at the call. The top-level forms run, and a nested plain common table expression runs.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentWithFunctionOracleTests(OracleFixture db)
{
    private const string Fn = "WITH FUNCTION f RETURN NUMBER IS BEGIN RETURN 1; END; ";

    /// <summary>Nested forms Fluent refuses. Each must fail on Oracle with ORA-32034.</summary>
    public static TheoryData<string> NestedForms => new()
    {
        "SELECT * FROM (" + Fn + "SELECT f() AS v FROM dual) d",
        "SELECT 1 FROM dual WHERE EXISTS (" + Fn + "SELECT f() FROM dual)",
        "SELECT 1 FROM dual WHERE 1 IN (" + Fn + "SELECT f() FROM dual)",
        "SELECT (" + Fn + "SELECT f() FROM dual) AS x FROM dual",
        "WITH y AS (" + Fn + "SELECT f() a FROM dual) SELECT a FROM y",
        "SELECT 1 FROM dual UNION (" + Fn + "SELECT f() FROM dual)",
        "INSERT INTO zs_fn " + Fn + "SELECT f() FROM dual",
        "MERGE INTO zs_fn t USING (" + Fn + "SELECT f() AS v FROM dual) s ON (1 = 1) WHEN MATCHED THEN UPDATE SET t.v = s.v",
    };

    [SkippableTheory]
    [MemberData(nameof(NestedForms))]
    public async Task OracleRejectsANestedDeclarationWithOra32034(string nested)
    {
        db.SkipIfUnavailable();
        await WithTable(async c =>
        {
            var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, nested));
            Assert.Equal(32034, ex.Number);
        });
    }

    [SkippableFact]
    public async Task TopLevelDeclarationRuns()
    {
        db.SkipIfUnavailable();
        await WithTable(async c => await Run(c, Fn + "SELECT f() AS v FROM dual"));
    }

    [SkippableFact]
    public async Task NestedPlainCommonTableExpressionRuns()
    {
        db.SkipIfUnavailable();
        await WithTable(async c => await Run(c, "SELECT * FROM (WITH x AS (SELECT 1 a FROM dual) SELECT a FROM x) d"));
    }

    [SkippableFact]
    public async Task FluentRefusesTheNestedFormsItPrints()
    {
        db.SkipIfUnavailable();
        var declaring = (SelectStatement)SqlParser.ParseStatement(Fn + "SELECT f() AS v FROM dual");
        Assert.Throws<InvalidOperationException>(() => Sql.Select("*").From(declaring, "d"));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("*").From(declaring.AsDerivedTable("d")));
        Assert.Equal(Fn + "SELECT f() AS v FROM dual", declaring.ToSql(target: OracleVersion.Oracle19));
        await WithTable(async c => await Run(c, declaring.ToSql(target: OracleVersion.Oracle19)));
    }

    private async Task WithTable(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        await OracleFixture.ExecAsync(c, "CREATE TABLE zs_fn (v NUMBER)");
        try
        {
            await body(c);
        }
        finally
        {
            await OracleFixture.ExecAsync(c, "ROLLBACK");
            await OracleFixture.ExecAsync(c, "DROP TABLE zs_fn PURGE");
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
