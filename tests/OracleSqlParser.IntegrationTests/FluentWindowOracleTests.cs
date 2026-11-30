using Oracle.ManagedDataAccess.Client;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// <c>DISTINCT</c> aggregates and <c>OVER</c> windows built by OracleSqlParser.Fluent, run on Oracle. The valid forms are printed
/// for Oracle 19 and their rows are checked. The refused forms must fail on Oracle. Fluent follows 19c, which has no free image;
/// the refusals were checked by hand on Oracle XE 18 and 21, and the same codes are accepted here for 23.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentWindowOracleTests(OracleFixture db)
{
    // ORA-30487 on 18, 21 and 23: only PARTITION BY is allowed in the window of a DISTINCT call.
    private static readonly int[] DistinctWindowOrder = [30487];
    // ORA-00909 on 18 and 21 for a wrong argument count. Accepted as well: 23 builds may raise the same code.
    private static readonly int[] ArgumentCount = [909];
    // ORA-00936 on 18 and 21 for COUNT(DISTINCT *).
    private static readonly int[] DistinctStar = [936];
    // ORA-30482 on 18, 21 and 23: DISTINCT is not allowed with a KEEP clause.
    private static readonly int[] DistinctKeep = [30482];

    public static TheoryData<string, int[], string> RefusedForms => new()
    {
        { "SELECT COUNT(DISTINCT dept) OVER (PARTITION BY grp ORDER BY sal) FROM zw_t", DistinctWindowOrder, "SELECT COUNT(DISTINCT dept) OVER (PARTITION BY grp) FROM zw_t" },
        { "SELECT COUNT(DISTINCT dept) OVER (ORDER BY sal) FROM zw_t", DistinctWindowOrder, "SELECT COUNT(DISTINCT dept) OVER (PARTITION BY grp) FROM zw_t" },
        { "SELECT COUNT(DISTINCT dept, grp) FROM zw_t", ArgumentCount, "SELECT COUNT(DISTINCT dept) FROM zw_t" },
        { "SELECT COUNT(DISTINCT) FROM zw_t", ArgumentCount, "SELECT COUNT(DISTINCT dept) FROM zw_t" },
        { "SELECT COUNT(DISTINCT *) FROM zw_t", DistinctStar, "SELECT COUNT(*) FROM zw_t" },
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
    public async Task DistinctWithKeepIsRejectedByOracle()
    {
        db.SkipIfUnavailable();
        // Distinct() refuses a KEEP call. The statement below is what it would have printed had it set the keyword, and Oracle
        // rejects it with ORA-30482 (checked on 18 and 21 too); the control is the same call without DISTINCT.
        var call = (FunctionCall)SqlParser.ParseExpression("MAX(sal) KEEP (DENSE_RANK FIRST ORDER BY id)");
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        call.Quantifier = QuantifierKind.Distinct;
        var refusedSql = new SqlScriptGenerator().Generate(Sql.Select(call.As("m")).From("zw_t"));
        Assert.Equal("SELECT MAX(DISTINCT sal) KEEP (DENSE_RANK FIRST ORDER BY id) AS m FROM zw_t", refusedSql);

        var control = (FunctionCall)SqlParser.ParseExpression("MAX(sal) KEEP (DENSE_RANK FIRST ORDER BY id)");
        var controlSql = Sql.Select(control.As("m")).From("zw_t").ToSql(target: OracleVersion.Oracle19);
        await WithTables(async c =>
        {
            var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, refusedSql));
            Assert.Contains(ex.Number, DistinctKeep);
            await Run(c, controlSql);
        });
    }

    [SkippableFact]
    public async Task CountDistinctAndPartitionOnlyWindowCountDistinctValues()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("id")
            .AddColumn(Sql.Func("COUNT", Sql.Col("dept")).Distinct().Over(Sql.Window().PartitionBy("grp")), "n")
            .From("zw_t")
            .OrderBy("id");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal(
                [["1", "2"], ["2", "2"], ["3", "2"], ["4", "1"]],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task CountDistinctAggregateCountsDistinctValues()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select(Sql.Func("COUNT", Sql.Col("dept")).Distinct().As("n")).From("zw_t").Where(Sql.Col("grp").Eq(Sql.Lit(1)));
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal([["2"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task RowNumberRestartsInEachPartition()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("id")
            .AddColumn(Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept").OrderByDesc("sal")), "rn")
            .From("zw_t")
            .OrderBy("id");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal(
                [["1", "2"], ["2", "1"], ["3", "2"], ["4", "1"]],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task WindowedCallInOrderByRuns()
    {
        db.SkipIfUnavailable();
        var sort = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept").OrderByDesc("sal"));
        var query = Sql.Select("id").From("zw_t").OrderBy(sort).OrderBy("id");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal([["2"], ["4"], ["1"], ["3"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task WindowedCallInComparisonInsideCaseRuns()
    {
        db.SkipIfUnavailable();
        var rank = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept").OrderByDesc("sal"));
        var position = Sql.Case().When(rank.Eq(Sql.Lit(1)), Sql.Lit("first")).Else(Sql.Lit("other")).End();
        var query = Sql.Select("id").AddColumn(position, "pos").From("zw_t").OrderBy("id");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal([["1", "other"], ["2", "first"], ["3", "other"], ["4", "first"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task WindowedCallInArithmeticAndEmptyWindowRun()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("id")
            .AddColumn(Sql.Func("ROW_NUMBER").Over(Sql.Window().OrderBy("id")).Plus(Sql.Lit(1)), "next")
            .AddColumn(Sql.Func("COUNT", Sql.Star()).Over(), "total")
            .From("zw_t")
            .OrderBy("id");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal([["1", "2", "4"], ["2", "3", "4"], ["3", "4", "4"], ["4", "5", "4"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task WindowedColumnAddedToParsedQueryRuns()
    {
        db.SkipIfUnavailable();
        var statement = (SelectStatement)SqlParser.ParseStatement("SELECT id FROM zw_t ORDER BY id");
        statement.AddColumn(Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept").OrderByDesc("sal")), "rn");
        await WithTables(async c =>
        {
            var result = await OracleFixture.QueryAsync(c, statement.ToSql(target: OracleVersion.Oracle19));
            Assert.Equal([["1", "2"], ["2", "1"], ["3", "2"], ["4", "1"]], result.Rows);
        });
    }

    private async Task WithTables(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        foreach (var s in new[]
                 {
                     "CREATE TABLE zw_t (id NUMBER, grp NUMBER, dept NUMBER, sal NUMBER)",
                     "INSERT INTO zw_t VALUES (1, 1, 10, 100)",
                     "INSERT INTO zw_t VALUES (2, 1, 10, 200)",
                     "INSERT INTO zw_t VALUES (3, 1, 20, 300)",
                     "INSERT INTO zw_t VALUES (4, 2, 20, 400)",
                     "COMMIT",
                 })
            await OracleFixture.ExecAsync(c, s);
        try
        {
            await body(c);
        }
        finally
        {
            await OracleFixture.ExecAsync(c, "ROLLBACK");
            await OracleFixture.ExecAsync(c, "DROP TABLE zw_t PURGE");
        }
    }

    private static async Task Run(OracleConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) { }
    }
}
