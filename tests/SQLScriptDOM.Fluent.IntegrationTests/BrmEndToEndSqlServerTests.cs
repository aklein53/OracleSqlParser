using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit;
using static SQLScriptDOM.Fluent.IntegrationTests.SqlServerTestSupport;

namespace SQLScriptDOM.Fluent.IntegrationTests;

/// <summary>
/// The six BrM operations from the design's table, applied to a realistic asset-list template. Each result is printed with BrM's options
/// (<c>IncludeSemicolons = false</c>) and <c>target: null</c>, checked to read back, and run on the server. Operation 6 is wrapped as
/// <c>SELECT * FROM &lt;derived&gt;</c>, since a derived table cannot be run alone. The schema is in <see cref="SqlServerTestSupport"/>.
/// </summary>
public abstract class BrmEndToEndSqlServerTests(SqlServerFixture db)
{
    /// <summary>An asset list: each asset with its site, ordered by name. Bare <c>Name</c> is BrM's column, unqualified.</summary>
    private const string Template =
        "SELECT a.AssetID, Name, (a.Value) FROM dbo.Assets a JOIN dbo.AssetSites s ON s.AssetID = a.AssetID ORDER BY Name";

    /// <summary>The same list with a row limit, which keeps its ORDER BY.</summary>
    private const string TopTemplate =
        "SELECT TOP 2 a.AssetID, Name, (a.Value) FROM dbo.Assets a JOIN dbo.AssetSites s ON s.AssetID = a.AssetID ORDER BY Name";

    /// <summary>The same list with an OFFSET, which keeps its ORDER BY.</summary>
    private const string OffsetTemplate =
        "SELECT a.AssetID, Name, (a.Value) FROM dbo.Assets a JOIN dbo.AssetSites s ON s.AssetID = a.AssetID ORDER BY Name OFFSET 1 ROWS FETCH NEXT 2 ROWS ONLY";

    private static readonly SqlScriptGeneratorOptions BrmOptions = new() { IncludeSemicolons = false };

    /// <summary>The four rows of the template in name order: Gauge, Motor, Pump, Valve.</summary>
    private static readonly string[] AllRowsByName = ["4|Gauge|10", "3|Motor|200", "1|Pump|100", "2|Valve|50"];

    private static SelectStatement Parse(string sql)
    {
        var script = new TSql170Parser(true).Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);
        return (SelectStatement)((TSqlScript)script).Batches[0].Statements[0];
    }

    /// <summary>The select element at <paramref name="index"/>, as the expression it holds.</summary>
    private static ScalarExpression SelectedExpression(SelectStatement statement, int index) =>
        ((SelectScalarExpression)((QuerySpecification)statement.QueryExpression!).SelectElements[index]).Expression;

    /// <summary>
    /// Prints with BrM's options and <c>target: null</c>, checks that the 2019 print is the same SQL, then runs it and returns the rows.
    /// </summary>
    private Task<List<string>> PrintAndRunAsync(TSqlFragment fragment, out string sql)
    {
        sql = fragment.ToSql(BrmOptions, target: null);
        Assert.Equal(sql, fragment.ToSql(BrmOptions));
        return RunAsync(sql);
    }

    private async Task<List<string>> RunAsync(string sql)
    {
        await SqlServerTestSupport.EnsureSchemaAsync(db);
        return await SqlServerTestSupport.RowsAsync(db, sql);
    }

    [SkippableFact]
    public async Task Op1RemovesOrderByAndTheRowsAreTheSame()
    {
        db.SkipIfUnavailable();
        var statement = Parse(Template);
        Assert.Null(((QuerySpecification)statement.QueryExpression!).TopRowFilter);
        statement.RemoveOrderBy();

        var rows = await PrintAndRunAsync(statement, out var sql);
        Assert.DoesNotContain("ORDER BY", sql);
        Assert.Equal(Sorted(AllRowsByName), Sorted(rows));
    }

    [SkippableFact]
    public async Task Op1CallerCheckKeepsTheOrderWhenThereIsARowLimit()
    {
        db.SkipIfUnavailable();
        // BrM's rule: remove ORDER BY only when there is no TOP and no OFFSET. RemoveOrderBy refuses both, so the caller checks first.
        var top = Parse(TopTemplate);
        Assert.Throws<InvalidOperationException>(() => top.RemoveOrderBy());
        if (top.QueryExpression is QuerySpecification { TopRowFilter: null, OffsetClause: null }) top.RemoveOrderBy();
        Assert.Equal(new[] { "4|Gauge|10", "3|Motor|200" }, await PrintAndRunAsync(top, out var topSql));
        Assert.Contains("ORDER BY", topSql);

        var offset = Parse(OffsetTemplate);
        Assert.Throws<InvalidOperationException>(() => offset.RemoveOrderBy());
        if (offset.QueryExpression is QuerySpecification { TopRowFilter: null, OffsetClause: null }) offset.RemoveOrderBy();
        Assert.Equal(new[] { "3|Motor|200", "1|Pump|100" }, await PrintAndRunAsync(offset, out var offsetSql));
        Assert.Contains("ORDER BY", offsetSql);
    }

    [SkippableFact]
    public async Task Op2AddsAMaxCaseColumnWhenTheGroupByIsAppended()
    {
        db.SkipIfUnavailable();
        // MAX is an aggregate, so the other select items must be grouped: operation 5 runs with it, reusing the same nodes.
        var statement = Parse(Template);
        var name = SelectedExpression(statement, 1);
        var value = SelectedExpression(statement, 2);
        statement.AddColumn(
            Sql.Func("MAX", Sql.Case().When(Sql.Col("s.Site").Eq(Sql.Lit("North")), Sql.Col("a.Value"))),
            Sql.Id("NorthValue"));
        statement.GroupBy(Sql.Col("a.AssetID"), name, value);

        var rows = await PrintAndRunAsync(statement, out var sql);
        Assert.Contains("MAX(CASE WHEN", sql);
        Assert.Equal(
            new[] { "4|Gauge|10|NULL", "3|Motor|200|NULL", "1|Pump|100|100", "2|Valve|50|50" },
            rows);
    }

    [SkippableFact]
    public async Task Op2WithoutTheGroupByIsRefusedByTheServer()
    {
        db.SkipIfUnavailable();
        // The library does not check the aggregate rule, so BrM must append GROUP BY with MAX. SQL Server gives Msg 8120 without it.
        var statement = Parse(Template);
        statement.AddColumn(
            Sql.Func("MAX", Sql.Case().When(Sql.Col("s.Site").Eq(Sql.Lit("North")), Sql.Col("a.Value"))),
            Sql.Id("NorthValue"));
        var sql = statement.ToSql(BrmOptions, target: null);
        await SqlServerTestSupport.EnsureSchemaAsync(db);
        Assert.Equal(8120, await db.ErrorNumberOf(sql));
    }

    [SkippableFact]
    public async Task Op3AppendsAColumnWithAnAlias()
    {
        db.SkipIfUnavailable();
        var statement = Parse(Template).AddColumn(Sql.Col("s.Zone"), Sql.Id("ZoneLabel"));
        var rows = await PrintAndRunAsync(statement, out var sql);
        Assert.Contains("AS ZoneLabel", sql);
        Assert.Equal(new[] { "4|Gauge|10|Z3", "3|Motor|200|Z1", "1|Pump|100|Z1", "2|Valve|50|Z2" }, rows);
    }

    [SkippableFact]
    public async Task Op4LeftJoinsATableWithNoAlias()
    {
        db.SkipIfUnavailable();
        // The join attaches to the last FROM item, which is already a join. Asset 4 has no row in U, so it stays with NULL.
        var joined = Parse(Template).LeftJoin("dbo.U", Sql.Col("dbo.U.id").Eq(Sql.Col("a.AssetID")));
        Assert.Equal(4, (await PrintAndRunAsync(joined, out var joinedSql)).Count);
        Assert.Contains("LEFT OUTER JOIN", joinedSql);

        var withLabel = Parse(Template)
            .LeftJoin("dbo.U", Sql.Col("dbo.U.id").Eq(Sql.Col("a.AssetID")))
            .AddColumn(Sql.Col("dbo.U.label"), Sql.Id("ULabel"));
        Assert.Equal(
            new[] { "4|Gauge|10|NULL", "3|Motor|200|three", "1|Pump|100|one", "2|Valve|50|two" },
            await PrintAndRunAsync(withLabel, out _));
    }

    [SkippableFact]
    public async Task Op5AppendsToGroupByReusingTheSelectNodes()
    {
        db.SkipIfUnavailable();
        // The select list holds Name and (a.Value), and the GROUP BY holds the same nodes. Without an aggregate the rows are unchanged.
        var statement = Parse(Template);
        statement.GroupBy(Sql.Col("a.AssetID"), SelectedExpression(statement, 1), SelectedExpression(statement, 2));
        var rows = await PrintAndRunAsync(statement, out var sql);
        Assert.Contains("GROUP BY", sql);
        Assert.Equal(AllRowsByName, rows);
    }

    [SkippableFact]
    public async Task Op6WrapsTheQueryAsADerivedTableWithAQuotedAlias()
    {
        db.SkipIfUnavailable();
        // An ORDER BY is refused in a derived table, so RemoveOrderBy comes first.
        var derived = Parse(Template).RemoveOrderBy().AsDerivedTable("\"Q\"");
        Assert.Contains("AS \"Q\"", derived.ToSql(BrmOptions, target: null));

        var wrapped = Sql.Select(Sql.Star()).From(derived);
        var rows = await PrintAndRunAsync(wrapped, out var sql);
        Assert.Contains("FROM   (SELECT", sql);
        Assert.Equal(Sorted(AllRowsByName), Sorted(rows));
    }

    [SkippableFact]
    public async Task Op6KeepsTheOrderInsideARowLimit()
    {
        db.SkipIfUnavailable();
        // With TOP, the ORDER BY is allowed in the derived table, so it is not removed.
        var derived = Parse(TopTemplate).AsDerivedTable("\"Q\"");
        var rows = await PrintAndRunAsync(Sql.Select(Sql.Star()).From(derived), out var sql);
        Assert.Contains("ORDER BY", sql);
        Assert.Equal(new[] { "3|Motor|200", "4|Gauge|10" }, Sorted(rows));
    }

    [SkippableFact]
    public async Task TheRowLimitCaseRefusesRemoveOrderByAndTheOrderStillRuns()
    {
        db.SkipIfUnavailable();
        var statement = Parse(TopTemplate);
        Assert.Throws<InvalidOperationException>(() => statement.RemoveOrderBy());

        // The caller keeps the ORDER BY, so the two rows TOP returns are the first two by name.
        var rows = await PrintAndRunAsync(statement, out var sql);
        Assert.Contains("TOP 2", sql);
        Assert.Equal(new[] { "4|Gauge|10", "3|Motor|200" }, rows);
    }
}

[Collection(SqlServer2019Collection.Name)]
public sealed class BrmEndToEndSqlServer2019Tests(SqlServer2019Fixture db) : BrmEndToEndSqlServerTests(db);

[Collection(SqlServer2022Collection.Name)]
public sealed class BrmEndToEndSqlServer2022Tests(SqlServer2022Fixture db) : BrmEndToEndSqlServerTests(db);
