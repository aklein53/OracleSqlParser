using Oracle.ManagedDataAccess.Client;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// The SELECT builders added for mixed select lists, FOR UPDATE options, FETCH PERCENT, WITH TIES and AND/OR HAVING. Each form
/// is built with Fluent, printed for Oracle 19c, and run on Oracle 23 with its row results checked. The refusals must be
/// rejected by Oracle. Fluent follows 19c; the same forms were checked by hand on Oracle XE 18 and 21.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentSelectOracleTests(OracleFixture db)
{
    private static readonly int[] RowLimit = [2014, 1786];

    /// <summary>Forms Fluent refuses. Each must fail on Oracle with one of the codes; the control must run.</summary>
    public static TheoryData<string, int[], string> RefusedForms => new()
    {
        // HAVING without GROUP BY is an aggregate query; Oracle 18 and 21 reject FOR UPDATE on it (ORA-01786).
        { "SELECT COUNT(*) FROM zs_emp HAVING COUNT(*) > 1 FOR UPDATE", [1786], "SELECT COUNT(*) FROM zs_emp HAVING COUNT(*) > 1" },
        // PERCENT is a row limit, so FOR UPDATE is refused like FETCH FIRST n ROWS ONLY on 18 and 21.
        { "SELECT id FROM zs_emp FETCH FIRST 40 PERCENT ROWS ONLY FOR UPDATE", RowLimit, "SELECT id FROM zs_emp FOR UPDATE" },
        // FOR UPDATE OF takes at most schema.table.column; a fourth part is an invalid identifier (ORA-00904 on 21).
        { "SELECT id FROM zs_emp FOR UPDATE OF a.zs_emp.sal.x", [904], "SELECT id FROM zs_emp FOR UPDATE OF zs_emp.sal" },
        // WITH TIES is a row limit too, so WithTies refuses a statement that has FOR UPDATE.
        { "SELECT id FROM zs_emp ORDER BY id FETCH FIRST 1 ROWS WITH TIES FOR UPDATE", RowLimit, "SELECT id FROM zs_emp ORDER BY id FOR UPDATE" },
        // FOR UPDATE is not allowed in a FROM subquery: Oracle raises ORA-00907 (missing right parenthesis). From and AsDerivedTable refuse it.
        { "SELECT * FROM (SELECT id FROM zs_emp FOR UPDATE) s", [907], "SELECT * FROM (SELECT id FROM zs_emp) s" },
    };

    [Fact]
    public void FromSubqueryWithForUpdateIsRefusedByFluent()
    {
        var locked = Sql.Select("id").From("ZS_EMP").ForUpdate();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("*").From(locked, "s"));
        Assert.Throws<InvalidOperationException>(() => locked.AsDerivedTable("s"));
    }

    [SkippableFact]
    public async Task DerivedTableWithAWithClauseRunsOnOracle()
    {
        db.SkipIfUnavailable();
        var inner = (SelectStatement)SqlParser.ParseStatement("WITH x AS (SELECT id, sal FROM zs_emp WHERE sal > 150) SELECT id FROM x");
        var sql = Sql.Select("*").From(inner, "d").ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("SELECT * FROM (WITH x AS (SELECT id, sal FROM zs_emp WHERE sal > 150) SELECT id FROM x) d", sql);
        await WithEmp(async c => Assert.Equal(new[] { 2, 3, 4, 5 }, Sorted(await Ids(c, sql))));

        // AsDerivedTable accepts the same query, and its printed form runs the same way.
        var derived = Sql.Select("*").From(inner.AsDerivedTable("d")).ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(sql, derived);
        await WithEmp(async c => Assert.Equal(new[] { 2, 3, 4, 5 }, Sorted(await Ids(c, derived))));
    }

    [SkippableTheory]
    [MemberData(nameof(RefusedForms))]
    public async Task OracleRejectsWhatFluentRefuses(string refused, int[] ora, string control)
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            var ex = await Assert.ThrowsAsync<OracleException>(() => Run(c, refused));
            Assert.Contains(ex.Number, ora);
            await Run(c, control);
        });
    }

    [SkippableFact]
    public async Task MixedSelectListRuns()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select(Sql.Col("ID"), Sql.Col("SAL").Times(Sql.Lit(12)).As("ANNUAL"))
            .From("ZS_EMP")
            .ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("SELECT ID, SAL * 12 AS ANNUAL FROM ZS_EMP", sql);
        await WithEmp(async c => Assert.Equal(5, (await Ids(c, sql)).Length));
    }

    [SkippableFact]
    public async Task FetchFirstPercentReturnsThatShareOfRows()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            // 5 rows: 40 percent is 2 rows, and the first two by SAL are ids 1 and 2.
            var forty = Sql.Select("ID").From("ZS_EMP").OrderBy("SAL").FetchFirstPercent(40m).ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT ID FROM ZS_EMP ORDER BY SAL FETCH FIRST 40 PERCENT ROWS ONLY", forty);
            Assert.Equal(new[] { 1, 2 }, Sorted(await Ids(c, forty)));

            // 12.5 percent of 5 rounds up to 1 row.
            var small = Sql.Select("ID").From("ZS_EMP").OrderBy("SAL").FetchFirstPercent(12.5m).ToSql(target: OracleVersion.Oracle19);
            Assert.Equal(new[] { 1 }, await Ids(c, small));

            // Oracle accepts a percent above 100 and returns every row.
            var over = Sql.Select("ID").From("ZS_EMP").OrderBy("SAL").FetchFirstPercent(150m).ToSql(target: OracleVersion.Oracle19);
            Assert.Equal(5, (await Ids(c, over)).Length);
        });
    }

    [SkippableFact]
    public async Task WithTiesKeepsTheRowsThatTieWithTheLast()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            // ORDER BY SAL: 100, 200, 300, 300, 400. Three rows, and the second 300 ties with the third.
            var rows = Sql.Select("ID").From("ZS_EMP").OrderBy("SAL").FetchFirst(3).WithTies().ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT ID FROM ZS_EMP ORDER BY SAL FETCH FIRST 3 ROWS WITH TIES", rows);
            Assert.Equal(new[] { 1, 2, 3, 4 }, Sorted(await Ids(c, rows)));

            // 60 percent of 5 is 3 rows, and the tie adds id 4.
            var percent = Sql.Select("ID").From("ZS_EMP").OrderBy("SAL").FetchFirstPercent(60m).WithTies().ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT ID FROM ZS_EMP ORDER BY SAL FETCH FIRST 60 PERCENT ROWS WITH TIES", percent);
            Assert.Equal(new[] { 1, 2, 3, 4 }, Sorted(await Ids(c, percent)));

            // Without ORDER BY Oracle raises no error; the row count is the plain FETCH count.
            var unordered = Sql.Select("ID").From("ZS_EMP").FetchFirst(2).WithTies().ToSql(target: OracleVersion.Oracle19);
            Assert.Equal(2, (await Ids(c, unordered)).Length);
        });
    }

    [SkippableFact]
    public async Task AndHavingAndOrHavingGroupLikeWhere()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            // Groups by DEPT: 10 has SUM 300 and MIN 100; 20 has SUM 600 and MIN 300; 30 has SUM 400 and MIN 400.
            // (SUM < 350 OR SUM = 400) AND MIN > 150 keeps dept 30 only. Without the grouping, dept 10 would stay.
            var sql = Sql.Select("DEPT").From("ZS_EMP").GroupBy("DEPT")
                .Having(Sql.Func("SUM", Sql.Col("SAL")).Lt(Sql.Lit(350)))
                .OrHaving(Sql.Func("SUM", Sql.Col("SAL")).Eq(Sql.Lit(400)))
                .AndHaving(Sql.Func("MIN", Sql.Col("SAL")).Gt(Sql.Lit(150)))
                .ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT DEPT FROM ZS_EMP GROUP BY DEPT HAVING (SUM(SAL) < 350 OR SUM(SAL) = 400) AND MIN(SAL) > 150", sql);
            Assert.Equal(new[] { 30 }, await Ids(c, sql));
        });
    }

    [SkippableFact]
    public async Task HavingWithoutGroupByRuns()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            var sql = Sql.Select(Sql.Func("COUNT", Sql.Col("ID")).As("N"))
                .From("ZS_EMP")
                .Having(Sql.Func("COUNT", Sql.Col("ID")).Gt(Sql.Lit(1)))
                .ToSql(target: OracleVersion.Oracle19);
            Assert.Equal(new[] { 5 }, await Ids(c, sql));
        });
    }

    [SkippableFact]
    public async Task ForUpdateOptionsRun()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            var forms = new[]
            {
                Sql.Select("ID").From("ZS_EMP").ForUpdateOf("SAL").ToSql(target: OracleVersion.Oracle19),
                Sql.Select("ID").From("ZS_EMP").ForUpdateOf("ZS_EMP.SAL", "NAME").NoWait().ToSql(target: OracleVersion.Oracle19),
                Sql.Select("ID").From("ZS_EMP").ForUpdate().SkipLocked().ToSql(target: OracleVersion.Oracle19),
                Sql.Select("ID").From("ZS_EMP").ForUpdate().Wait(0).ToSql(target: OracleVersion.Oracle19),
                Sql.Select("ID").From("ZS_EMP").ForUpdate().Wait(5).ToSql(target: OracleVersion.Oracle19),
            };
            Assert.Equal("SELECT ID FROM ZS_EMP FOR UPDATE OF SAL", forms[0]);
            Assert.Equal("SELECT ID FROM ZS_EMP FOR UPDATE OF ZS_EMP.SAL, NAME NOWAIT", forms[1]);
            Assert.Equal("SELECT ID FROM ZS_EMP FOR UPDATE SKIP LOCKED", forms[2]);
            Assert.Equal("SELECT ID FROM ZS_EMP FOR UPDATE WAIT 0", forms[3]);
            Assert.Equal("SELECT ID FROM ZS_EMP FOR UPDATE WAIT 5", forms[4]);
            foreach (var sql in forms)
                Assert.Equal(5, (await Ids(c, sql)).Length);

            // OF on a parenthesized query: Fluent checks the query inside the parentheses, as ForUpdate does.
            var parenthesized = ((SelectStatement)SqlParser.ParseStatement("(SELECT ID FROM ZS_EMP)")).ForUpdateOf("ID")
                .ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("(SELECT ID FROM ZS_EMP) FOR UPDATE OF ID", parenthesized);
            Assert.Equal(5, (await Ids(c, parenthesized)).Length);
        });
    }

    [SkippableFact]
    public async Task AsDerivedTableRunsAsAFromItem()
    {
        db.SkipIfUnavailable();
        await WithEmp(async c =>
        {
            // Rows with SAL above 150 are ids 2 to 5. The alias is unquoted, then quoted, to cover both identifier forms.
            var plain = Sql.Select("ID", "SAL").From("ZS_EMP").Where(Sql.Col("SAL").Gt(Sql.Lit(150))).AsDerivedTable("S");
            var sql = Sql.Select("*").From(plain).ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT * FROM (SELECT ID, SAL FROM ZS_EMP WHERE SAL > 150) S", sql);
            Assert.Equal(new[] { 2, 3, 4, 5 }, Sorted(await Ids(c, sql)));

            var quoted = Sql.Select("ID", "SAL").From("ZS_EMP").Where(Sql.Col("SAL").Gt(Sql.Lit(150)))
                .AsDerivedTable(new Identifier { Value = "Mixed", Quoted = true });
            var quotedSql = Sql.Select("*").From(quoted).ToSql(target: OracleVersion.Oracle19);
            Assert.Equal("SELECT * FROM (SELECT ID, SAL FROM ZS_EMP WHERE SAL > 150) \"Mixed\"", quotedSql);
            Assert.Equal(new[] { 2, 3, 4, 5 }, Sorted(await Ids(c, quotedSql)));
        });
    }

    /// <summary>Creates ZS_EMP with five rows and runs the body. The rows are rolled back and the table dropped afterwards.</summary>
    private async Task WithEmp(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        foreach (var s in new[]
        {
            "CREATE TABLE zs_emp (id NUMBER, name VARCHAR2(20), sal NUMBER, dept NUMBER)",
            "INSERT INTO zs_emp VALUES (1, 'a', 100, 10)",
            "INSERT INTO zs_emp VALUES (2, 'b', 200, 10)",
            "INSERT INTO zs_emp VALUES (3, 'c', 300, 20)",
            "INSERT INTO zs_emp VALUES (4, 'd', 300, 20)",
            "INSERT INTO zs_emp VALUES (5, 'e', 400, 30)",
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
            await OracleFixture.ExecAsync(c, "DROP TABLE zs_emp PURGE");
        }
    }

    private static int[] Sorted(IEnumerable<int> values) => values.Order().ToArray();

    /// <summary>Runs a query whose first column is a number and returns that column's values.</summary>
    private static async Task<int[]> Ids(OracleConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await using var r = await cmd.ExecuteReaderAsync();
        var values = new List<int>();
        while (await r.ReadAsync()) values.Add((int)r.GetDecimal(0));
        return values.ToArray();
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
