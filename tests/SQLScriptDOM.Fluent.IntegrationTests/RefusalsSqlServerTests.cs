using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit;

namespace SQLScriptDOM.Fluent.IntegrationTests;

/// <summary>
/// Each construct the builders refuse, with the SQL the caller would have produced without the refusal. SQL Server must reject that SQL with the
/// number asserted, and the corrected form (the control) must run. The number asserted is the one the server returns, on both 2019 and 2022. Where a
/// message in the library names a different number, the comment says so, and the report lists it.
/// </summary>
public abstract class RefusalsSqlServerTests(SqlServerFixture db)
{
    /// <summary>The server rejects <paramref name="sql"/> with <paramref name="number"/>, and <paramref name="control"/> runs.</summary>
    private async Task AssertRejectedThenControlRuns(string sql, int number, string control)
    {
        await SqlServerTestSupport.EnsureSchemaAsync(db);
        Assert.Equal(number, await db.ErrorNumberOf(sql));
        Assert.Null(await db.ErrorNumberOf(control));
    }

    // ---- row limits ----

    [SkippableFact]
    public async Task OffsetWithoutOrderByIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("id").From("dbo.T").Offset(0));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T OFFSET 0 ROWS", 102,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS");
    }

    [SkippableFact]
    public async Task OffsetNonIntegerLiteralIsRefused()
    {
        db.SkipIfUnavailable();
        // Library claims Msg 10743 for a non-integer OFFSET. Observed: 10743.
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(Sql.Lit(1.5m)));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 1.5 ROWS", 10743,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 1 ROWS");
    }

    [SkippableFact]
    public async Task NegativeOffsetIsRefused()
    {
        db.SkipIfUnavailable();
        // Library claims Msg 10743 for a negative OFFSET. Observed: 10742 ("may not be negative"), so the library's number is wrong.
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(-1));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET -1 ROWS", 10742,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS");
    }

    [SkippableFact]
    public async Task OffsetColumnIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(Sql.Col("id")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET id ROWS", 4115,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS");
    }

    [SkippableFact]
    public async Task ZeroFetchIsRefused()
    {
        db.SkipIfUnavailable();
        // Library claims Msg 10744 for FETCH below one. Observed: 10744.
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0).FetchFirst(0));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 0 ROWS ONLY", 10744,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
    }

    [SkippableFact]
    public async Task NegativeFetchIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0).FetchFirst(-1));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT -1 ROWS ONLY", 10744,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
    }

    [SkippableFact]
    public async Task NonIntegerFetchLiteralIsRefused()
    {
        db.SkipIfUnavailable();
        // Library claims Msg 10742 for a non-integer FETCH. Observed: 1060 ("must be an integer"), so the library's number is wrong.
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0).FetchFirst(Sql.Lit(1.5m)));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1.5 ROWS ONLY", 1060,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
    }

    [SkippableFact]
    public async Task FetchColumnIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0).FetchFirst(Sql.Col("id")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT id ROWS ONLY", 4115,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
    }

    [SkippableFact]
    public async Task FetchWithoutOffsetIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").FetchFirst(1));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id FETCH NEXT 1 ROWS ONLY", 153,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY");
    }

    [SkippableFact]
    public async Task TopWithOffsetIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0).Top(1));
        await AssertRejectedThenControlRuns(
            "SELECT TOP 1 id FROM dbo.T ORDER BY id OFFSET 0 ROWS", 10741,
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS");
    }

    [SkippableFact]
    public async Task WithTiesWithoutOrderByIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("id").From("dbo.T").Top(1).WithTies());
        await AssertRejectedThenControlRuns(
            "SELECT TOP 1 WITH TIES id FROM dbo.T", 1062,
            "SELECT TOP 1 WITH TIES id FROM dbo.T ORDER BY id");
    }

    [SkippableFact]
    public async Task TopPercentAboveOneHundredIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").TopPercent(101m));
        await AssertRejectedThenControlRuns(
            "SELECT TOP 101 PERCENT id FROM dbo.T", 1031,
            "SELECT TOP 100 PERCENT id FROM dbo.T");
    }

    [SkippableFact]
    public async Task NegativeTopIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").Top(-1));
        await AssertRejectedThenControlRuns(
            "SELECT TOP (-1) id FROM dbo.T", 127,
            "SELECT TOP (0) id FROM dbo.T");
    }

    // ---- ORDER BY in a subquery, derived table or CTE (Msg 1033) ----

    [SkippableFact]
    public async Task OrderByInDerivedTableIsRefused()
    {
        db.SkipIfUnavailable();
        var inner = Sql.Select("id").From("dbo.T").OrderBy("id");
        Assert.Throws<InvalidOperationException>(() => Sql.Select("s.id").From(inner, "s"));
        await AssertRejectedThenControlRuns(
            "SELECT s.id FROM (SELECT id FROM dbo.T ORDER BY id) AS s", 1033,
            "SELECT s.id FROM (SELECT TOP 4 id FROM dbo.T ORDER BY id) AS s");
    }

    [SkippableFact]
    public async Task OrderByInCommonTableExpressionIsRefused()
    {
        db.SkipIfUnavailable();
        var statement = Sql.Select("c.id").From("c", "c");
        Assert.Throws<InvalidOperationException>(() => statement.With("c", Sql.Select("id").From("dbo.T").OrderBy("id")));
        await AssertRejectedThenControlRuns(
            "WITH c AS (SELECT id FROM dbo.T ORDER BY id) SELECT c.id FROM c", 1033,
            "WITH c AS (SELECT TOP 4 id FROM dbo.T ORDER BY id) SELECT c.id FROM c");
    }

    [SkippableFact]
    public async Task OrderByInInSubqueryIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Col("id").In(Sql.Select("id").From("dbo.U").OrderBy("id")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T WHERE id IN (SELECT id FROM dbo.U ORDER BY id)", 1033,
            "SELECT id FROM dbo.T WHERE id IN (SELECT TOP 4 id FROM dbo.U ORDER BY id)");
    }

    [SkippableFact]
    public async Task OrderByInExistsIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Exists(Sql.Select("id").From("dbo.U").OrderBy("id")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T WHERE EXISTS (SELECT id FROM dbo.U ORDER BY id)", 1033,
            "SELECT id FROM dbo.T WHERE EXISTS (SELECT TOP 4 id FROM dbo.U ORDER BY id)");
    }

    [SkippableFact]
    public async Task OrderByInScalarSubqueryIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Subquery(Sql.Select("id").From("dbo.U").OrderBy("id")));
        await AssertRejectedThenControlRuns(
            "SELECT (SELECT id FROM dbo.U ORDER BY id) AS s", 1033,
            "SELECT (SELECT TOP 1 id FROM dbo.U ORDER BY id) AS s");
    }

    // ---- derived-table and CTE columns (8155, 8156, 239) ----

    [SkippableFact]
    public async Task UnnamedDerivedColumnIsRefused()
    {
        db.SkipIfUnavailable();
        var inner = Sql.Select(Sql.Col("id").Plus(Sql.Lit(1))).From("dbo.T");
        Assert.Throws<InvalidOperationException>(() => Sql.Select("s.id").From(inner, "s"));
        await AssertRejectedThenControlRuns(
            "SELECT * FROM (SELECT id + 1 FROM dbo.T) AS s", 8155,
            "SELECT * FROM (SELECT id + 1 AS v FROM dbo.T) AS s");
    }

    [SkippableFact]
    public async Task UnnamedCommonTableExpressionColumnIsRefused()
    {
        db.SkipIfUnavailable();
        var statement = Sql.Select("c.v").From("c", "c");
        Assert.Throws<InvalidOperationException>(() => statement.With("c", Sql.Select(Sql.Lit(1))));
        await AssertRejectedThenControlRuns(
            "WITH c AS (SELECT 1) SELECT * FROM c", 8155,
            "WITH c AS (SELECT 1 AS v) SELECT * FROM c");
    }

    [SkippableFact]
    public async Task DuplicateDerivedColumnsAreRefused()
    {
        db.SkipIfUnavailable();
        var inner = Sql.Select("t.id", "u.id").From("dbo.T", "t").CrossJoin("dbo.U", "u");
        Assert.Throws<InvalidOperationException>(() => inner.AsDerivedTable("s"));
        await AssertRejectedThenControlRuns(
            "SELECT * FROM (SELECT t.id, u.id FROM dbo.T AS t CROSS JOIN dbo.U AS u) AS s", 8156,
            "SELECT * FROM (SELECT t.id AS tid, u.id AS uid FROM dbo.T AS t CROSS JOIN dbo.U AS u) AS s");
    }

    [SkippableFact]
    public async Task DuplicateDerivedColumnsDifferingOnlyInCaseAreRefused()
    {
        db.SkipIfUnavailable();
        var inner = Sql.Select(Sql.Lit(1).As("a"), Sql.Lit(2).As("A"));
        Assert.Throws<InvalidOperationException>(() => inner.AsDerivedTable("s"));
        await AssertRejectedThenControlRuns(
            "SELECT * FROM (SELECT 1 AS a, 2 AS A) AS s", 8156,
            "SELECT * FROM (SELECT 1 AS a, 2 AS b) AS s");
    }

    [SkippableFact]
    public async Task DuplicateCommonTableExpressionNameIsRefused()
    {
        db.SkipIfUnavailable();
        var statement = Sql.Select("x").From("c").With("c", Sql.Select(Sql.Lit(1).As("x")));
        Assert.Throws<InvalidOperationException>(() => statement.With("C", Sql.Select(Sql.Lit(2).As("x"))));
        await AssertRejectedThenControlRuns(
            "WITH c AS (SELECT 1 AS x), C AS (SELECT 2 AS x) SELECT x FROM c", 239,
            "WITH c AS (SELECT 1 AS x) SELECT x FROM c");
    }

    // ---- names, binds and functions ----

    [SkippableFact]
    public async Task QuotedUnqualifiedFunctionNameIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Func("[MAX]", Sql.Col("id")));
        await AssertRejectedThenControlRuns(
            "SELECT [MAX](id) FROM dbo.T", 102,
            "SELECT MAX(id) FROM dbo.T");
    }

    [SkippableFact]
    public async Task DoubleQuotedUnqualifiedFunctionNameIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Func("\"MAX\"", Sql.Col("id")));
        await AssertRejectedThenControlRuns(
            "SELECT \"MAX\"(id) FROM dbo.T", 102,
            "SELECT MAX(id) FROM dbo.T");
    }

    [SkippableFact]
    public async Task BindNameOf128CharactersIsRefused()
    {
        db.SkipIfUnavailable();
        // The name counts its @: 128 characters in all is the most SQL Server allows (Msg 103). So 127 letters are the longest name.
        var tooLong = new string('a', 128);
        var longest = new string('a', 127);
        Assert.ThrowsAny<ArgumentException>(() => Sql.Bind(tooLong));
        Assert.Equal("@" + longest, Sql.Bind(longest).Name);
        await AssertRejectedThenControlRuns(
            $"DECLARE @{tooLong} int = 1; SELECT 1", 103,
            $"DECLARE @{longest} int = 1; SELECT 1");
    }

    // ---- reserved words, as an alias, a column and a table ----

    [SkippableTheory]
    [MemberData(nameof(ReservedWordCases.Cases), MemberType = typeof(ReservedWordCases))]
    public async Task ReservedWordUnquotedIsRefused(string word, string context)
    {
        db.SkipIfUnavailable();
        // INDEX is a different error: a reserved word that also names an index statement gives Msg 1018. Every other word gives Msg 156.
        var number = word == "INDEX" ? 1018 : 156;
        switch (context)
        {
            case "alias":
                Assert.ThrowsAny<ArgumentException>(() => Sql.Id(word));
                await AssertRejectedThenControlRuns($"SELECT 1 AS {word}", number, $"SELECT 1 AS [{word}]");
                break;
            case "column":
                Assert.ThrowsAny<ArgumentException>(() => Sql.Col(word));
                await AssertRejectedThenControlRuns($"SELECT {word} FROM dbo.Rw", number, $"SELECT [{word}] FROM dbo.Rw");
                break;
            case "table":
                Assert.ThrowsAny<ArgumentException>(() => Sql.Table($"dbo.{word}"));
                await AssertRejectedThenControlRuns($"SELECT x FROM dbo.{word}", number, $"SELECT x FROM dbo.[{word}]");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(context), context, null);
        }
    }

    // ---- FOR BROWSE in a nested query (Msg 176), or on a set operation side (Msg 198 on the right, Msg 156 on the left) ----

    /// <summary>A query on dbo.U with a FOR BROWSE on its body, which the builders never set, so it is set here.</summary>
    private static SelectStatement BrowseOnU()
    {
        var query = Sql.Select("id").From("dbo.U");
        ((QuerySpecification)query.QueryExpression!).ForClause = new BrowseForClause();
        return query;
    }

    [SkippableFact]
    public async Task ForBrowseInASubqueryIsRefused()
    {
        db.SkipIfUnavailable();
        var browse = BrowseOnU();
        Assert.ThrowsAny<ArgumentException>(() => Sql.Select("id").From("dbo.T").Where(Sql.Col("id").In(browse)));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T WHERE id IN (SELECT id FROM dbo.U FOR BROWSE)", 176,
            "SELECT id FROM dbo.T WHERE id IN (SELECT id FROM dbo.U)");
    }

    [SkippableFact]
    public async Task ForBrowseInADerivedTableIsRefused()
    {
        db.SkipIfUnavailable();
        var browse = BrowseOnU();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("s.id").From(browse, "s"));
        await AssertRejectedThenControlRuns(
            "SELECT s.id FROM (SELECT id FROM dbo.U FOR BROWSE) AS s", 176,
            "SELECT s.id FROM (SELECT id FROM dbo.U) AS s");
    }

    [SkippableFact]
    public async Task ForBrowseInACommonTableExpressionIsRefused()
    {
        db.SkipIfUnavailable();
        var browse = BrowseOnU();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("c.id").From("c").With("c", browse));
        await AssertRejectedThenControlRuns(
            "WITH c AS (SELECT id FROM dbo.U FOR BROWSE) SELECT c.id FROM c", 176,
            "WITH c AS (SELECT id FROM dbo.U) SELECT c.id FROM c");
    }

    [SkippableFact]
    public async Task ForBrowseOnTheRightSideOfAUnionIsRefused()
    {
        db.SkipIfUnavailable();
        var left = Sql.Select("id").From("dbo.T");
        Assert.Throws<InvalidOperationException>(() => left.Union(BrowseOnU()));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T UNION SELECT id FROM dbo.U FOR BROWSE", 198,
            "SELECT id FROM dbo.T UNION SELECT id FROM dbo.U");
    }

    [SkippableFact]
    public async Task ForBrowseOnTheLeftSideOfAUnionIsRefused()
    {
        db.SkipIfUnavailable();
        var left = Sql.Select("id").From("dbo.T");
        ((QuerySpecification)left.QueryExpression!).ForClause = new BrowseForClause();
        Assert.Throws<InvalidOperationException>(() => left.Union(Sql.Select("id").From("dbo.U")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T FOR BROWSE UNION SELECT id FROM dbo.U", 156,
            "SELECT id FROM dbo.T UNION SELECT id FROM dbo.U");
    }

    [SkippableFact]
    public async Task ForXmlAndForJsonInAScalarSubqueryRun()
    {
        // The control for the refusals above: FOR XML and FOR JSON are legal in a subquery, so they are not refused and they run.
        db.SkipIfUnavailable();
        Assert.Null(await db.ErrorNumberOf("SELECT (SELECT id FROM dbo.U FOR XML PATH('')) AS s"));
        Assert.Null(await db.ErrorNumberOf("SELECT (SELECT id FROM dbo.U FOR JSON PATH) AS s"));
    }

    // ---- set operations: ORDER BY, OFFSET and WITH on one side ----

    [SkippableFact]
    public async Task OrderByOnASetOperationSideIsRefused()
    {
        db.SkipIfUnavailable();
        var left = Sql.Select("id").From("dbo.T").OrderBy("id");
        Assert.Throws<InvalidOperationException>(() => left.Union(Sql.Select("id").From("dbo.U")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id UNION SELECT id FROM dbo.U", 156,
            "SELECT id FROM dbo.T UNION SELECT id FROM dbo.U ORDER BY id");
    }

    [SkippableFact]
    public async Task OffsetOnASetOperationSideIsRefused()
    {
        db.SkipIfUnavailable();
        var left = Sql.Select("id").From("dbo.T").OrderBy("id").Offset(0);
        Assert.Throws<InvalidOperationException>(() => left.Union(Sql.Select("id").From("dbo.U")));
        await AssertRejectedThenControlRuns(
            "SELECT id FROM dbo.T ORDER BY id OFFSET 0 ROWS UNION SELECT id FROM dbo.U", 156,
            "SELECT id FROM dbo.T UNION SELECT id FROM dbo.U ORDER BY id");
    }

    [SkippableFact]
    public async Task WithOnASubqueryIsRefused()
    {
        db.SkipIfUnavailable();
        var withClause = () => Sql.Select("x").From("c").With("c", Sql.Select(Sql.Lit(1).As("x")));
        Assert.ThrowsAny<ArgumentException>(() => Sql.Subquery(withClause()));
        await AssertRejectedThenControlRuns(
            "SELECT (WITH c AS (SELECT 1 AS x) SELECT x FROM c) AS s", 156,
            "WITH c AS (SELECT 1 AS x) SELECT (SELECT x FROM c) AS s");
    }

    [SkippableFact]
    public async Task WithOnADerivedTableIsRefused()
    {
        db.SkipIfUnavailable();
        var withClause = () => Sql.Select("x").From("c").With("c", Sql.Select(Sql.Lit(1).As("x")));
        Assert.Throws<InvalidOperationException>(() => withClause().AsDerivedTable("s"));
        await AssertRejectedThenControlRuns(
            "SELECT * FROM (WITH c AS (SELECT 1 AS x) SELECT x FROM c) AS s", 156,
            "WITH c AS (SELECT 1 AS x) SELECT * FROM (SELECT x FROM c) AS s");
    }

    [SkippableFact]
    public async Task WithOnASetOperationSideIsRefused()
    {
        db.SkipIfUnavailable();
        var withClause = () => Sql.Select("x").From("c").With("c", Sql.Select(Sql.Lit(1).As("x")));
        Assert.Throws<InvalidOperationException>(() => Sql.Select(Sql.Lit(1)).Union(withClause()));
        await AssertRejectedThenControlRuns(
            "SELECT 1 UNION WITH c AS (SELECT 1 AS x) SELECT x FROM c", 156,
            "WITH c AS (SELECT 1 AS x) SELECT 1 UNION SELECT x FROM c");
    }

    // ---- names that SQL Server accepts unquoted, which the builders refuse on purpose ----

    [SkippableFact]
    public async Task BindNamesSqlServerAcceptButTheLibraryRefuses()
    {
        db.SkipIfUnavailable();
        // Decision, not a bug (plan Review Focus 2): the library refuses 1x and #x. SQL Server 2019 and 2022 accept both as variables (value 5).
        Assert.ThrowsAny<ArgumentException>(() => Sql.Bind("1x"));
        Assert.ThrowsAny<ArgumentException>(() => Sql.Bind("#x"));
        Assert.Null(await db.ErrorNumberOf("DECLARE @1x int = 5; SELECT @1x AS v"));
        Assert.Null(await db.ErrorNumberOf("DECLARE @#x int = 5; SELECT @#x AS v"));
    }

    [SkippableFact]
    public async Task NiladicWordsAsColumnsMeanSomethingElseOnTheServer()
    {
        db.SkipIfUnavailable();
        await SqlServerTestSupport.EnsureSchemaAsync(db);
        // The library refuses these as column names. Unquoted, the server reads each as a literal or a function, not the column,
        // so the refusal is needed: the table dbo.Niladic holds 7 and 'col' in these columns.
        foreach (var word in new[] { "NULL", "USER", "CURRENT_USER", "SESSION_USER", "SYSTEM_USER" })
            Assert.ThrowsAny<ArgumentException>(() => Sql.Col(word));

        Assert.Equal(new[] { "7" }, await SqlServerTestSupport.RowsAsync(db, "SELECT [NULL] FROM dbo.Niladic"));
        Assert.Equal(new[] { "NULL" }, await SqlServerTestSupport.RowsAsync(db, "SELECT NULL FROM dbo.Niladic"));
        Assert.Equal(new[] { "dbo" }, await SqlServerTestSupport.RowsAsync(db, "SELECT USER FROM dbo.Niladic"));
        Assert.Equal(new[] { "dbo" }, await SqlServerTestSupport.RowsAsync(db, "SELECT CURRENT_USER FROM dbo.Niladic"));
        Assert.Equal(new[] { "dbo" }, await SqlServerTestSupport.RowsAsync(db, "SELECT SESSION_USER FROM dbo.Niladic"));
        Assert.Equal(new[] { "sa" }, await SqlServerTestSupport.RowsAsync(db, "SELECT SYSTEM_USER FROM dbo.Niladic"));
        Assert.Equal(new[] { "col" }, await SqlServerTestSupport.RowsAsync(db, "SELECT [USER] FROM dbo.Niladic"));
    }

    // ---- DISTINCT with OVER (Msg 10759) ----

    [SkippableFact]
    public async Task DistinctInsideAWindowedCallIsRefused()
    {
        db.SkipIfUnavailable();
        Assert.Throws<InvalidOperationException>(() => Sql.Func("COUNT", Sql.Col("id")).Distinct().Over());
        Assert.Throws<InvalidOperationException>(() => Sql.Func("COUNT", Sql.Col("id")).Over().Distinct());
        await AssertRejectedThenControlRuns(
            "SELECT COUNT(DISTINCT id) OVER () AS r FROM dbo.T", 10759,
            "SELECT DISTINCT COUNT(id) OVER () AS r FROM dbo.T");
    }
}

/// <summary>The (word, context) rows for the reserved-word refusals: each word as an alias, a column and a table.</summary>
public static class ReservedWordCases
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var word in SqlServerTestSupport.ReservedSample)
        {
            data.Add(word, "alias");
            data.Add(word, "column");
            data.Add(word, "table");
        }

        return data;
    }
}

[Collection(SqlServer2019Collection.Name)]
public sealed class RefusalsSqlServer2019Tests(SqlServer2019Fixture db) : RefusalsSqlServerTests(db);

[Collection(SqlServer2022Collection.Name)]
public sealed class RefusalsSqlServer2022Tests(SqlServer2022Fixture db) : RefusalsSqlServerTests(db);
