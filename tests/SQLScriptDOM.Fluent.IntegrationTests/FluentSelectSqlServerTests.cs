using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit;
using static SQLScriptDOM.Fluent.IntegrationTests.SqlServerTestSupport;

namespace SQLScriptDOM.Fluent.IntegrationTests;

/// <summary>
/// The SELECT builders, printed with <c>ToSql()</c> (SQL Server 2019 target) and run on the server. Each result is checked against the rows the tree
/// means. The schema is in <see cref="SqlServerTestSupport"/>: Assets (4 rows), AssetSites, T (ids 1 to 4), U (ids 1, 2, 3, 9), and dbo.fn, which doubles.
/// Subclasses bind it to one container, so every test runs on SQL Server 2019 and on 2022.
/// </summary>
public abstract class FluentSelectSqlServerTests(SqlServerFixture db)
{
    /// <summary>The checked SQL, run on the server with its rows returned as text.</summary>
    protected async Task<List<string>> RunAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await SqlServerTestSupport.EnsureSchemaAsync(db);
        return await SqlServerTestSupport.RowsAsync(db, sql, parameters);
    }

    [SkippableFact]
    public async Task InnerJoinWithAliasesAndOrderBy()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID", "a.Name", "t.name")
            .From("dbo.Assets", "a")
            .Join("dbo.T", "t", Sql.Col("t.id").Eq(Sql.Col("a.AssetID")))
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|Pump|v", "2|Valve|w", "3|Motor|v", "4|Gauge|x" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task LeftJoinKeepsTheUnmatchedRowWithNull()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID", "u.label")
            .From("dbo.Assets", "a")
            .LeftJoin("dbo.U", "u", Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|one", "2|two", "3|three", "4|NULL" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task RightJoinKeepsTheUnmatchedRightRow()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.Name", "u.id")
            .From("dbo.Assets", "a")
            .RightJoin("dbo.U", "u", Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
            .OrderBy("u.id")
            .ToSql();
        Assert.Equal(new[] { "Pump|1", "Valve|2", "Motor|3", "NULL|9" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task FullJoinKeepsBothUnmatchedSides()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID", "u.id")
            .From("dbo.Assets", "a")
            .FullJoin("dbo.U", "u", Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
            .OrderBy("a.AssetID")
            .OrderBy("u.id")
            .ToSql();
        Assert.Equal(Sorted(["1|1", "2|2", "3|3", "4|NULL", "NULL|9"]), Sorted(await RunAsync(sql)));
    }

    [SkippableFact]
    public async Task CrossJoinAndJoinOnATableReference()
    {
        db.SkipIfUnavailable();
        var cross = Sql.Select("a.AssetID", "u.id").From("dbo.Assets", "a").CrossJoin("dbo.U", "u").ToSql();
        Assert.Equal(16, (await RunAsync(cross)).Count);

        // Join takes a TableReference, here Sql.Table with an alias.
        var viaTable = Sql.Select("a.AssetID", "u.label")
            .From("dbo.Assets", "a")
            .Join(Sql.Table("dbo.U", "u"), Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|one", "2|two", "3|three" }, await RunAsync(viaTable));
    }

    [SkippableFact]
    public async Task WhereAndOrChainsKeepTheGroupingTheTreeMeans()
    {
        db.SkipIfUnavailable();
        // (Category = 'A' AND Value > 50) OR Name = 'Gauge'
        var sql = Sql.Select("a.AssetID")
            .From("dbo.Assets", "a")
            .Where(Sql.Col("a.Category").Eq(Sql.Lit("A")))
            .AndWhere(Sql.Col("a.Value").Gt(Sql.Lit(50)))
            .OrWhere(Sql.Col("a.Name").Eq(Sql.Lit("Gauge")))
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1", "3", "4" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task RemoveWhereDropsTheCondition()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Category").Eq(Sql.Lit("A"))).RemoveWhere().OrderBy("a.AssetID").ToSql();
        Assert.Equal(new[] { "1", "2", "3", "4" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task PredicateBuildersRunWithTheRowsTheyMean()
    {
        db.SkipIfUnavailable();
        var cases = new List<(string Label, string Sql, string[] Expected)>
        {
            ("Like", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Name").Like(Sql.Lit("P%"))).ToSql(), ["1"]),
            ("NotLike", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Name").NotLike(Sql.Lit("P%"))).ToSql(), ["2", "3", "4"]),
            ("Between", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Value").Between(Sql.Lit(50), Sql.Lit(100))).ToSql(), ["1", "2"]),
            ("In", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Category").In(Sql.Lit("A"), Sql.Lit("C"))).ToSql(), ["1", "3", "4"]),
            ("NotIn", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Category").NotIn(Sql.Lit("A"))).ToSql(), ["2", "4"]),
            ("InSubquery", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.AssetID").In(Sql.Select("id").From("dbo.U"))).ToSql(), ["1", "2", "3"]),
            ("Exists", Sql.Select("a.AssetID").From("dbo.Assets", "a")
                .Where(Sql.Exists(Sql.Select(Sql.Lit(1)).From("dbo.U", "u").Where(Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))))
                .ToSql(), ["1", "2", "3"]),
            ("IsNull", Sql.Select("a.AssetID").From("dbo.Assets", "a").LeftJoin("dbo.U", "u", Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
                .Where(Sql.Col("u.label").IsNull()).ToSql(), ["4"]),
            ("IsNotNull", Sql.Select("a.AssetID").From("dbo.Assets", "a").LeftJoin("dbo.U", "u", Sql.Col("u.id").Eq(Sql.Col("a.AssetID")))
                .Where(Sql.Col("u.label").IsNotNull()).ToSql(), ["1", "2", "3"]),
            ("Not", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Category").Eq(Sql.Lit("A")).Not()).ToSql(), ["2", "4"]),
            ("Ne", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Category").Ne(Sql.Lit("A"))).ToSql(), ["2", "4"]),
            ("Lt", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Value").Lt(Sql.Lit(50))).ToSql(), ["4"]),
            ("Le", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Value").Le(Sql.Lit(50))).ToSql(), ["2", "4"]),
            ("Ge", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Value").Ge(Sql.Lit(100))).ToSql(), ["1", "3"]),
            ("Gt", Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.Value").Gt(Sql.Lit(100))).ToSql(), ["3"]),
        };
        var failures = new List<string>();
        foreach (var (label, sql, expected) in cases)
        {
            var rows = Sorted(await RunAsync(sql));
            if (!rows.SequenceEqual(Sorted(expected))) failures.Add($"{label}: expected {string.Join(",", expected)}, got {string.Join(",", rows)}");
        }

        Assert.Empty(failures);
    }

    [SkippableFact]
    public async Task GroupByHavingAndTheHavingEdits()
    {
        db.SkipIfUnavailable();
        var grouped = () => Sql.Select("a.Category").AddColumn(Sql.Func("COUNT", Sql.Star()), "N").From("dbo.Assets", "a").GroupBy(Sql.Col("a.Category"));

        var having = grouped().Having(Sql.Func("COUNT", Sql.Star()).Gt(Sql.Lit(1))).OrderBy("a.Category").ToSql();
        Assert.Equal(new[] { "A|2" }, await RunAsync(having));

        // OR HAVING keeps the group that matches either condition.
        var orHaving = grouped().Having(Sql.Func("COUNT", Sql.Star()).Gt(Sql.Lit(1))).OrHaving(Sql.Col("a.Category").Eq(Sql.Lit("C"))).OrderBy("a.Category").ToSql();
        Assert.Equal(new[] { "A|2", "C|1" }, await RunAsync(orHaving));

        // AND HAVING keeps only the groups that match both.
        var andHaving = grouped().Having(Sql.Func("COUNT", Sql.Star()).Gt(Sql.Lit(1))).AndHaving(Sql.Func("MAX", Sql.Col("a.Value")).Gt(Sql.Lit(150))).ToSql();
        Assert.Equal(new[] { "A|2" }, await RunAsync(andHaving));

        var removed = grouped().Having(Sql.Func("COUNT", Sql.Star()).Gt(Sql.Lit(1))).RemoveHaving().OrderBy("a.Category").ToSql();
        Assert.Equal(new[] { "A|2", "B|1", "C|1" }, await RunAsync(removed));
    }

    [SkippableFact]
    public async Task GroupByAppendsToAnExistingGroupBy()
    {
        db.SkipIfUnavailable();
        // Two GroupBy calls build one GROUP BY with both columns, so the two selected columns are grouped.
        var sql = Sql.Select("a.Category", "s.Zone").From("dbo.Assets", "a")
            .Join("dbo.AssetSites", "s", Sql.Col("s.AssetID").Eq(Sql.Col("a.AssetID")))
            .GroupBy(Sql.Col("a.Category"))
            .GroupBy(Sql.Col("s.Zone"))
            .OrderBy("a.Category")
            .ToSql();
        Assert.Equal(new[] { "A|Z1", "B|Z2", "C|Z3" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task OrderByAndRemoveOrderBy()
    {
        db.SkipIfUnavailable();
        var ordered = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderByDesc("a.Value").ToSql();
        Assert.Equal(new[] { "3", "1", "2", "4" }, await RunAsync(ordered));

        var byExpression = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderByDesc(Sql.Col("a.Name")).ToSql();
        // Names descending: Valve, Pump, Motor, Gauge.
        Assert.Equal(new[] { "2", "1", "3", "4" }, await RunAsync(byExpression));

        // Without a row limit, RemoveOrderBy leaves the same rows, in no order the test relies on.
        var removed = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderBy("a.Name").RemoveOrderBy().ToSql();
        Assert.Equal(Sorted(["1", "2", "3", "4"]), Sorted(await RunAsync(removed)));
    }

    [SkippableFact]
    public async Task TopRowsAndPercentages()
    {
        db.SkipIfUnavailable();
        var byId = () => Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderBy("a.AssetID");

        Assert.Equal(new[] { "1", "2" }, await RunAsync(byId().Top(2).ToSql()));

        // Top with a bind variable: TOP (@n).
        var parameterised = byId().Top(Sql.Bind("n")).ToSql();
        Assert.Equal(new[] { "1", "2" }, await RunAsync(parameterised, ("@n", 2)));

        // 5.5 percent of four rows is 0.22 of a row, which SQL Server rounds up to one.
        Assert.Equal(new[] { "1" }, await RunAsync(byId().TopPercent(5.5m).ToSql()));
        Assert.Equal(new[] { "1", "2" }, await RunAsync(byId().TopPercent(50m).ToSql()));

        // A percentage bound as a parameter: TOP (@p) PERCENT.
        var percentParameter = byId().TopPercent(Sql.Bind("p")).ToSql();
        Assert.Equal(new[] { "1", "2" }, await RunAsync(percentParameter, ("@p", 50d)));
    }

    [SkippableFact]
    public async Task WithTiesKeepsEveryRowThatTies()
    {
        db.SkipIfUnavailable();
        // Category A is shared by assets 1 and 3, so TOP 1 WITH TIES returns both.
        // WithTies needs ORDER BY first: the builder refuses it otherwise.
        var sql = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderBy("a.Category").Top(1).WithTies().ToSql();
        Assert.Equal(new[] { "1", "3" }, Sorted(await RunAsync(sql)));
    }

    [SkippableFact]
    public async Task OffsetAndFetchFirstPageTheRows()
    {
        db.SkipIfUnavailable();
        var page = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderBy("a.AssetID").Offset(1).FetchFirst(2).ToSql();
        Assert.Equal(new[] { "2", "3" }, await RunAsync(page));

        var parameterised = Sql.Select("a.AssetID").From("dbo.Assets", "a").OrderBy("a.AssetID")
            .Offset(Sql.Bind("skip")).FetchFirst(Sql.Bind("take")).ToSql();
        Assert.Equal(new[] { "2", "3" }, await RunAsync(parameterised, ("@skip", 1), ("@take", 2)));
    }

    [SkippableFact]
    public async Task DistinctRemovesDuplicateRows()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.Category").From("dbo.Assets", "a").Distinct().OrderBy("a.Category").ToSql();
        Assert.Equal(new[] { "A", "B", "C" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task AddColumnsAndStarItems()
    {
        db.SkipIfUnavailable();
        var added = Sql.Select("a.AssetID").AddColumns("a.Name", "a.Value").From("dbo.Assets", "a").Where(Sql.Col("a.AssetID").Eq(Sql.Lit(1))).ToSql();
        Assert.Equal(new[] { "1|Pump|100" }, await RunAsync(added));

        var star = Sql.Select(Sql.Star("a")).From("dbo.Assets", "a").Where(Sql.Col("a.AssetID").Eq(Sql.Lit(1))).ToSql();
        Assert.Equal(new[] { "1|Pump|A|100" }, await RunAsync(star));

        // Mixed select list: a plain expression and an aliased one, with an Identifier alias.
        var mixed = Sql.Select(Sql.Col("a.Name"), Sql.Col("a.Value").Times(Sql.Lit(12)).As("Annual"))
            .From("dbo.Assets", "a").Where(Sql.Col("a.AssetID").Eq(Sql.Lit(1))).ToSql();
        Assert.Equal(new[] { "Pump|1200" }, await RunAsync(mixed));

        var identifierAlias = Sql.Select("a.AssetID").From("dbo.Assets", "a")
            .AddColumn(Sql.Col("a.Name"), Sql.Id("Label")).Where(Sql.Col("a.AssetID").Eq(Sql.Lit(2))).ToSql();
        Assert.Equal(new[] { "2|Valve" }, await RunAsync(identifierAlias));
    }

    [SkippableFact]
    public async Task ArithmeticKeepsTheGroupingOfTheTree()
    {
        db.SkipIfUnavailable();
        // A fresh column for each use: one node in several places would share it.
        static ScalarExpression Value() => Sql.Col("a.Value");
        var sql = Sql.Select(
                Value().Plus(Sql.Lit(1)).As("Plus"),
                Value().Minus(Sql.Lit(1)).As("Minus"),
                Value().Times(Sql.Lit(2)).As("Times"),
                Value().DividedBy(Sql.Lit(3)).As("Div"),
                Value().Plus(Sql.Lit(1)).Times(Sql.Lit(2)).As("Grouped"),
                Value().Plus(Sql.Lit(1).Times(Sql.Lit(2))).As("Precedence"),
                Value().Negate().As("Neg"))
            .From("dbo.Assets", "a")
            .Where(Sql.Col("a.AssetID").Eq(Sql.Lit(1)))
            .ToSql();
        Assert.Equal(new[] { "101|99|200|33|202|102|-100" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task SearchedAndSimpleCaseRun()
    {
        db.SkipIfUnavailable();
        var searched = Sql.Select("a.AssetID")
            .AddColumn(Sql.Case().When(Sql.Col("a.Value").Gt(Sql.Lit(100)), Sql.Lit("big")).Else(Sql.Lit("small")), "Size")
            .From("dbo.Assets", "a")
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|small", "2|small", "3|big", "4|small" }, await RunAsync(searched));

        var simple = Sql.Select("a.AssetID")
            .AddColumn(Sql.Case(Sql.Col("a.Category")).When(Sql.Lit("A"), Sql.Lit(1)).Else(Sql.Lit(0)), "IsA")
            .From("dbo.Assets", "a")
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|1", "2|0", "3|1", "4|0" }, await RunAsync(simple));
    }

    [SkippableFact]
    public async Task SchemaQualifiedFunctionCallsRun()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID")
            .AddColumn(Sql.Func("dbo.fn", Sql.Col("a.Value")), "Doubled")
            .From("dbo.Assets", "a")
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|200", "2|100", "3|400", "4|20" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task WindowFunctionsRunOverTheirPartitions()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select("a.AssetID")
            .AddColumn(Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("a.Category").OrderBy("a.Value")), "Rn")
            .AddColumn(Sql.Func("SUM", Sql.Col("a.Value")).Over(Sql.Window().PartitionBy("a.Category")), "CategoryTotal")
            .From("dbo.Assets", "a")
            .OrderBy("a.AssetID")
            .ToSql();
        Assert.Equal(new[] { "1|1|300", "2|1|50", "3|2|300", "4|1|10" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task DerivedTableFromAsDerivedTableAndFromSubquery()
    {
        db.SkipIfUnavailable();
        var inner = () => Sql.Select("a.AssetID", "a.Value").From("dbo.Assets", "a");

        var viaDerived = Sql.Select("d.AssetID").From(inner().AsDerivedTable("d"))
            .Where(Sql.Col("d.Value").Gt(Sql.Lit(50))).OrderBy("d.AssetID").ToSql();
        Assert.Equal(new[] { "1", "3" }, await RunAsync(viaDerived));

        var viaSubquery = Sql.Select("d.AssetID").From(inner(), "d")
            .Where(Sql.Col("d.Value").Gt(Sql.Lit(50))).OrderBy("d.AssetID").ToSql();
        Assert.Equal(new[] { "1", "3" }, await RunAsync(viaSubquery));
    }

    [SkippableFact]
    public async Task CommonTableExpressionRuns()
    {
        db.SkipIfUnavailable();
        var cheap = Sql.Select("AssetID", "Name").From("dbo.Assets").Where(Sql.Col("Value").Lt(Sql.Lit(150)));
        var sql = Sql.Select("c.AssetID", "c.Name").From("Cheap", "c").With("Cheap", cheap).OrderBy("c.AssetID").ToSql();
        Assert.Equal(new[] { "1|Pump", "2|Valve", "4|Gauge" }, await RunAsync(sql));
    }

    [SkippableFact]
    public async Task ScalarSubqueryInTheSelectList()
    {
        db.SkipIfUnavailable();
        var maximum = Sql.Subquery(Sql.Select(Sql.Func("MAX", Sql.Col("Value"))).From("dbo.Assets"));
        var sql = Sql.Select("a.AssetID").AddColumn(maximum, "MaxValue").From("dbo.Assets", "a").Where(Sql.Col("a.AssetID").Eq(Sql.Lit(1))).ToSql();
        Assert.Equal(new[] { "1|200" }, await RunAsync(sql));
    }

    /// <summary>The set operations, each side a fresh builder. T ids are 1 to 4 and U ids are 1, 2, 3, 9.</summary>
    private static SelectStatement IdsFrom(string table, int? atMost = null, int? atLeast = null, int? equal = null)
    {
        var query = Sql.Select("id").From(table);
        if (atMost is int most) query = query.Where(Sql.Col("id").Le(Sql.Lit(most)));
        if (atLeast is int least) query = query.Where(Sql.Col("id").Ge(Sql.Lit(least)));
        if (equal is int same) query = query.Where(Sql.Col("id").Eq(Sql.Lit(same)));
        return query;
    }

    [SkippableFact]
    public async Task UnionAndUnionAllRun()
    {
        db.SkipIfUnavailable();
        var union = IdsFrom("dbo.T", atMost: 2).Union(IdsFrom("dbo.U", atMost: 2)).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1", "2" }, await RunAsync(union));

        var all = IdsFrom("dbo.T", atMost: 2).UnionAll(IdsFrom("dbo.U", atMost: 2)).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1", "1", "2", "2" }, await RunAsync(all));
    }

    [SkippableFact]
    public async Task IntersectAndExceptRun()
    {
        db.SkipIfUnavailable();
        var intersect = IdsFrom("dbo.T", atMost: 3).Intersect(IdsFrom("dbo.U")).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1", "2", "3" }, await RunAsync(intersect));

        var except = IdsFrom("dbo.T").Except(IdsFrom("dbo.U")).OrderBy("id").ToSql();
        Assert.Equal(new[] { "4" }, await RunAsync(except));
    }

    [SkippableFact]
    public async Task NestedSetOperationsKeepTheGroupingOfTheTree()
    {
        db.SkipIfUnavailable();
        // A = {1, 2}, B = {1, 2}, C = {3}, D = {2, 3, 9}. Read left to right, the wrong grouping gives other rows.
        var a = () => IdsFrom("dbo.T", atMost: 2);
        var b = () => IdsFrom("dbo.U", atMost: 2);
        var c = () => IdsFrom("dbo.U", equal: 3);
        var d = () => IdsFrom("dbo.U", atLeast: 2);

        // A INTERSECT (B UNION C) = {1, 2}. Left to right would give (A INTERSECT B) UNION C = {1, 2, 3}.
        var intersectOfUnion = a().Intersect(b().Union(c())).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1", "2" }, await RunAsync(intersectOfUnion));

        // A UNION (B INTERSECT D) = {1, 2}. Left to right would give (A UNION B) INTERSECT D = {2}.
        var unionOfIntersect = a().Union(b().Intersect(d())).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1", "2" }, await RunAsync(unionOfIntersect));

        // A EXCEPT (B INTERSECT D) = {1}. Left to right would give (A EXCEPT B) INTERSECT D = {}.
        var exceptOfIntersect = a().Except(b().Intersect(d())).OrderBy("id").ToSql();
        Assert.Equal(new[] { "1" }, await RunAsync(exceptOfIntersect));

        // (A EXCEPT B1) INTERSECT C2, with B1 = {1} and C2 = {2}: the left EXCEPT is parenthesized, so the result is {2}.
        // Without the parentheses the server reads A EXCEPT (B1 INTERSECT C2) = {1, 2}.
        var intersectOfExcept = a().Except(IdsFrom("dbo.U", atMost: 1)).Intersect(IdsFrom("dbo.U", equal: 2)).OrderBy("id").ToSql();
        Assert.Equal(new[] { "2" }, await RunAsync(intersectOfExcept));

        // A EXCEPT (B1 UNION C3), with B1 = {1} and C3 = {3}: the right UNION is parenthesized, so the result is {2}.
        // Left to right would give (A EXCEPT B1) UNION C3 = {2, 3}.
        var exceptOfUnion = a().Except(IdsFrom("dbo.U", atMost: 1).Union(IdsFrom("dbo.U", equal: 3))).OrderBy("id").ToSql();
        Assert.Equal(new[] { "2" }, await RunAsync(exceptOfUnion));
    }

    [SkippableFact]
    public async Task IntersectBindsTighterThanUnionOnTheServer()
    {
        db.SkipIfUnavailable();
        // (1 UNION 2) INTERSECT 3 is empty. The library builds it with the parentheses the server reads it with.
        var empty = Sql.Select(Sql.Lit(1)).Union(Sql.Select(Sql.Lit(2))).Intersect(Sql.Select(Sql.Lit(3))).ToSql();
        Assert.Empty(await RunAsync(empty));

        // (1 UNION 2) INTERSECT 2 is {2}. Without the parentheses the server reads 1 UNION (2 INTERSECT 2) = {1, 2}.
        var grouped = Sql.Select(Sql.Lit(1)).Union(Sql.Select(Sql.Lit(2))).Intersect(Sql.Select(Sql.Lit(2))).ToSql();
        Assert.Equal(new[] { "2" }, await RunAsync(grouped));
        Assert.Equal(new[] { "1", "2" }, Sorted(await RunAsync("SELECT 1 UNION SELECT 2 INTERSECT SELECT 2")));
    }

    [SkippableFact]
    public async Task LiteralsOfEveryTypeRunAsTheirValues()
    {
        db.SkipIfUnavailable();
        var cases = new List<(string Label, string Sql, string Expected)>
        {
            ("int", Sql.Select(Sql.Lit(42)).ToSql(), "42"),
            ("int negative", Sql.Select(Sql.Lit(-42)).ToSql(), "-42"),
            ("long beyond int", Sql.Select(Sql.Lit(9_000_000_000L)).ToSql(), "9000000000"),
            ("negated", Sql.Select(Sql.Lit(7).Negate()).ToSql(), "-7"),
            ("decimal", Sql.Select(Sql.Lit(12.50m)).ToSql(), "12.50"),
            ("double", Sql.Select(Sql.Lit(0.1)).ToSql(), "0.1"),
            ("double large", Sql.Select(Sql.Lit(1e20)).ToSql(), "1E+20"),
            ("float", Sql.Select(Sql.Lit(2.5f)).ToSql(), "2.5"),
            ("string with quote", Sql.Select(Sql.Lit("it's")).ToSql(), "it's"),
            ("char", Sql.Select(Sql.Lit('c')).ToSql(), "c"),
            ("unicode", Sql.Select(Sql.LitN("Zürich")).ToSql(), "Zürich"),
            ("null", Sql.Select(Sql.Null).ToSql(), "NULL"),
            ("date", Sql.Select(Sql.Lit(new DateOnly(2024, 2, 29))).ToSql(), "2024-02-29T00:00:00.0000000"),
            ("datetime", Sql.Select(Sql.Lit(new DateTime(2024, 3, 15, 14, 30, 5, 123))).ToSql(), "2024-03-15T14:30:05.1230000"),
            ("datetimeoffset", Sql.Select(Sql.Lit(new DateTimeOffset(2024, 3, 15, 14, 30, 0, TimeSpan.FromHours(1)))).ToSql(), "2024-03-15T14:30:00.0000000+01:00"),
        };
        var failures = new List<string>();
        foreach (var (label, sql, expected) in cases)
        {
            var rows = await RunAsync(sql);
            if (rows.Count != 1 || rows[0] != expected) failures.Add($"{label}: expected {expected}, got {string.Join(";", rows)}");
        }

        Assert.Empty(failures);
    }

    [SkippableFact]
    public async Task BindVariableRunsWithItsParameter()
    {
        db.SkipIfUnavailable();
        var sql = Sql.Select(Sql.Bind("p").Plus(Sql.Lit(1))).ToSql();
        Assert.Equal(new[] { "6" }, await RunAsync(sql, ("@p", 5)));
    }
}

[Collection(SqlServer2019Collection.Name)]
public sealed class FluentSelectSqlServer2019Tests(SqlServer2019Fixture db) : FluentSelectSqlServerTests(db);

[Collection(SqlServer2022Collection.Name)]
public sealed class FluentSelectSqlServer2022Tests(SqlServer2022Fixture db) : FluentSelectSqlServerTests(db);
