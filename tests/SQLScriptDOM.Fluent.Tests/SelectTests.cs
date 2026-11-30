using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>Each SELECT builder and edit, round-tripped, plus Review focus 4 (edits on parsed templates) and 5 (row limits).</summary>
public class SelectTests
{
    private static readonly SqlScriptGeneratorOptions NoSemicolons = new() { IncludeSemicolons = false };

    private static SelectStatement ParsedSelect(string sql) =>
        Assert.IsType<SelectStatement>(RoundTrip.ParseStatement(sql));

    [Fact]
    public void SelectOfNamesAndStars()
    {
        RoundTrip.AssertStatement(Sql.Select("a", "t.b").From("t"), "SELECT a,\n       t.b\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("*").From("t"), "SELECT *\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("t.*", "x").From("t"), "SELECT t.*,\n       x\nFROM   t");
    }

    [Fact]
    public void SelectOfExpressionsAndSelectItems()
    {
        RoundTrip.AssertStatement(
            Sql.Select(Sql.Col("e.name"), Sql.Col("e.sal").Times(Sql.Lit(12)).As("annual")).From("emp", "e"),
            "SELECT e.name,\n       e.sal * 12 AS annual\nFROM   emp AS e");
    }

    [Fact]
    public void SelectWithAStarExpressionMakesAStarItem()
    {
        var select = Sql.Select(Sql.Star("t"), Sql.Col("x"));
        Assert.IsType<SelectStarExpression>(((QuerySpecification)select.QueryExpression).SelectElements[0]);
    }

    [Fact]
    public void EmptySelectListIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Sql.Select(Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => Sql.Select(Array.Empty<ScalarExpression>()));
        Assert.Throws<ArgumentNullException>(() => Sql.Select((string[])null!));
    }

    [Fact]
    public void FromTableWithOptionalAlias()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("dbo.Assets"), "SELECT a\nFROM   dbo.Assets");
        RoundTrip.AssertStatement(Sql.Select("a").From("dbo.Assets", "x"), "SELECT a\nFROM   dbo.Assets AS x");
    }

    [Fact]
    public void FromDerivedTable()
    {
        var query = Sql.Select("a").From("t");
        RoundTrip.AssertStatement(Sql.Select("s.a").From(query, "s"), "SELECT s.a\nFROM   (SELECT a\n        FROM   t) AS s");
    }

    [Fact]
    public void JoinsAttachToTheLastFromItem()
    {
        var on = Sql.Col("t.id").Eq(Sql.Col("a.id"));
        var built = Sql.Select("a.AssetID").From("dbo.Assets", "a").Join("dbo.T", "t", on).LeftJoin("dbo.U", Sql.Col("u.id").Eq(Sql.Col("t.id")));
        RoundTrip.AssertStatement(
            built,
            "SELECT a.AssetID\nFROM   dbo.Assets AS a\n       INNER JOIN\n       dbo.T AS t\n       ON t.id = a.id\n       LEFT OUTER JOIN\n       dbo.U\n       ON u.id = t.id");
    }

    [Fact]
    public void JoinTakesATableReference()
    {
        var derived = Sql.Select("x").From("u").AsDerivedTable("v");
        var built = Sql.Select("a.id").From("dbo.Assets", "a").RightJoin(derived, Sql.Col("v.x").Eq(Sql.Col("a.id")));
        Assert.Contains("RIGHT OUTER JOIN", built.ToSql());
    }

    [Fact]
    public void FullJoinAndCrossJoin()
    {
        Assert.Contains("FULL OUTER JOIN", Sql.Select("a").From("t").FullJoin("u", Sql.Col("u.x").Eq(Sql.Col("t.x"))).ToSql());
        Assert.Contains("CROSS JOIN dbo.T", Sql.Select("a").From("t").CrossJoin("dbo.T").ToSql());
        Assert.Contains("CROSS JOIN dbo.T AS t", Sql.Select("a").From("t").CrossJoin("dbo.T", "t").ToSql());
    }

    [Fact]
    public void JoinNeedsAFromItem()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").Join("t", Sql.Lit(1).Eq(Sql.Lit(1))));
    }

    [Fact]
    public void WhereReplacesAndAndWhereGroupsTheOldCondition()
    {
        var built = Sql.Select("a").From("t")
            .Where(Sql.Col("a").Eq(Sql.Lit(1)).Or(Sql.Col("b").Eq(Sql.Lit(2))))
            .AndWhere(Sql.Col("c").Eq(Sql.Lit(3)));
        RoundTrip.AssertStatement(built, "SELECT a\nFROM   t\nWHERE  (a = 1\n        OR b = 2)\n       AND c = 3");
    }

    [Fact]
    public void OrWhereAndRemoveWhere()
    {
        var built = Sql.Select("a").From("t").Where(Sql.Col("a").Eq(Sql.Lit(1))).OrWhere(Sql.Col("b").Eq(Sql.Lit(2)));
        Assert.Contains("WHERE  a = 1\n       OR b = 2", built.ToSql());
        Assert.Null(((QuerySpecification)built.RemoveWhere().QueryExpression).WhereClause);
    }

    [Fact]
    public void GroupByAppendsAndSharesNodes()
    {
        var shared = Sql.Col("q.AssetID");
        var built = Sql.Select(shared, Sql.Col("x")).From("t").GroupBy(shared).GroupBy("y");
        RoundTrip.AssertStatement(built, "SELECT   q.AssetID,\n         x\nFROM     t\nGROUP BY q.AssetID, y");
    }

    [Fact]
    public void HavingAndItsCombinators()
    {
        var built = Sql.Select("a").From("t").GroupBy("a")
            .Having(Sql.Func("COUNT", Sql.Star()).Gt(Sql.Lit(1)))
            .AndHaving(Sql.Func("MAX", Sql.Col("b")).Gt(Sql.Lit(2)))
            .OrHaving(Sql.Col("a").IsNull());
        Assert.Contains("HAVING", built.ToSql());
        Assert.Null(((QuerySpecification)built.RemoveHaving().QueryExpression).HavingClause);
    }

    [Fact]
    public void OrderByAppendsAndDescendingKeepsItsSortOrder()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").OrderByDesc("a").OrderBy("b"), "SELECT   a\nFROM     t\nORDER BY a DESC, b");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").OrderByDesc(Sql.Col("a")), "SELECT   a\nFROM     t\nORDER BY a DESC");
    }

    [Fact]
    public void AddColumnVariants()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").AddColumn(Sql.Col("x"), Sql.Id("total")), "SELECT a,\n       x AS total\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").AddColumn(Sql.Col("x"), "total"), "SELECT a,\n       x AS total\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").AddColumn("b.c"), "SELECT a,\n       b.c\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").AddColumns("b", "c"), "SELECT a,\n       b,\n       c\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").AddColumn(Sql.Star()), "SELECT a,\n       *\nFROM   t");
    }

    [Fact]
    public void DistinctPrintsTheKeyword()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Distinct(), "SELECT DISTINCT a\nFROM   t");
    }

    [Fact]
    public void RemoveOrderByDropsTheClause()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").OrderBy("a").RemoveOrderBy(), "SELECT a\nFROM   t");
    }

    [Fact]
    public void CteRoundTrips()
    {
        var built = Sql.Select("a").From("c").With("c", Sql.Select("a").From("t"));
        RoundTrip.AssertStatement(built, "WITH   c\nAS     (SELECT a\n        FROM   t)\nSELECT a\nFROM   c");
    }

    [Fact]
    public void SetOperationsRoundTrip()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Union(Sql.Select("b").From("u")), "SELECT a\nFROM   t\nUNION\nSELECT b\nFROM   u");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").UnionAll(Sql.Select("b").From("u")), "SELECT a\nFROM   t\nUNION ALL\nSELECT b\nFROM   u");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Intersect(Sql.Select("b").From("u")), "SELECT a\nFROM   t\nINTERSECT\nSELECT b\nFROM   u");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Except(Sql.Select("b").From("u")), "SELECT a\nFROM   t\nEXCEPT\nSELECT b\nFROM   u");
    }

    [Fact]
    public void EditsOnASetOperationAreRefused()
    {
        var union = Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));
        Assert.Throws<InvalidOperationException>(() => union.Where(Sql.Lit(1).Eq(Sql.Lit(1))));
        Assert.Throws<InvalidOperationException>(() => union.OrderBy("a"));
        Assert.Throws<InvalidOperationException>(() => union.AddColumn("c"));
    }

    [Fact]
    public void SetOperationRefusesOrderingOnEitherSide()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Union(Sql.Select("b").From("u")));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Union(Sql.Select("b").From("u").OrderBy("b")));
    }

    [Fact]
    public void DerivedTableIsACopy()
    {
        var query = Sql.Select("a").From("t");
        var table = query.AsDerivedTable(Sql.Id("s"));
        Assert.False(ReferenceEquals(table.QueryExpression, query.QueryExpression));
        query.Where(Sql.Col("a").Eq(Sql.Lit(1)));
        RoundTrip.AssertStatement(Sql.Select("s.a").From(table), "SELECT s.a\nFROM   (SELECT a\n        FROM   t) AS s");
    }

    [Fact]
    public void DerivedTableAliasCanBeQuoted()
    {
        var table = Sql.Select("a").From("t").AsDerivedTable("\"s\"");
        Assert.Equal(QuoteType.DoubleQuote, table.Alias.QuoteType);
        Assert.Contains("AS \"s\"", RoundTrip.Print(Sql.Select("s.a").From(table)));
    }

    [Fact]
    public void DerivedTableRefusesAWithClause()
    {
        var query = Sql.Select("a").From("c").With("c", Sql.Select("a").From("t"));
        Assert.Throws<InvalidOperationException>(() => query.AsDerivedTable("s"));
    }

    [Fact]
    public void EditsOnParsedTemplates()
    {
        var template = ParsedSelect("SELECT a FROM t WHERE a = 1 OR b = 2 GROUP BY a");
        template.AndWhere(Sql.Col("c").Eq(Sql.Lit(3))).GroupBy("b");
        Assert.Equal("SELECT   a\nFROM     t\nWHERE    (a = 1\n          OR b = 2)\n         AND c = 3\nGROUP BY a, b", template.ToSql());
    }

    [Fact]
    public void LeftJoinOnAParsedJoinAttachesToTheWholeJoin()
    {
        var template = ParsedSelect("SELECT a.x FROM dbo.Assets a JOIN dbo.T t ON t.id = a.id");
        template.LeftJoin("dbo.U", Sql.Col("u.id").Eq(Sql.Col("t.id")));
        var query = (QuerySpecification)template.QueryExpression;
        var outer = Assert.IsType<QualifiedJoin>(Assert.Single(query.FromClause.TableReferences));
        Assert.Equal(QualifiedJoinType.LeftOuter, outer.QualifiedJoinType);
        Assert.IsType<QualifiedJoin>(outer.FirstTableReference);
    }

    // ---- Review focus 5: row limits ----

    [Fact]
    public void OffsetWithoutOrderByIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Offset(10));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Offset(Sql.Lit(10)));
    }

    [Fact]
    public void FetchWithoutOffsetIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").FetchNext(5));
    }

    [Fact]
    public void OffsetAndFetchRoundTrip()
    {
        RoundTrip.AssertStatement(
            Sql.Select("a").From("t").OrderBy("a").Offset(10).FetchNext(5),
            "SELECT   a\nFROM     t\nORDER BY a\nOFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY");
        RoundTrip.AssertStatement(
            Sql.Select("a").From("t").OrderBy("a").Offset(0).FetchNext(Sql.Lit(5)),
            "SELECT   a\nFROM     t\nORDER BY a\nOFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY");
    }

    [Fact]
    public void FetchRejectsZeroAndNegativeRows()
    {
        var query = Sql.Select("a").From("t").OrderBy("a").Offset(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => query.FetchNext(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => query.FetchNext(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => query.Offset(-1));
    }

    [Fact]
    public void RemoveOrderByWithOffsetIsRefused()
    {
        var query = Sql.Select("a").From("t").OrderBy("a").Offset(10);
        Assert.Throws<InvalidOperationException>(() => query.RemoveOrderBy());
    }

    [Fact]
    public void TopAndOffsetRefuseEachOther()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Top(1).Offset(2));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Offset(2).Top(1));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Offset(2).TopPercent(10m));
    }

    [Fact]
    public void WithTiesNeedsTopAndOrderBy()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").WithTies());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Top(5).WithTies());
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Top(5).OrderBy("a").WithTies(), "SELECT   TOP 5 WITH TIES a\nFROM     t\nORDER BY a");
    }

    [Fact]
    public void RemoveOrderByWithWithTiesIsRefused()
    {
        var query = Sql.Select("a").From("t").Top(5).OrderBy("a").WithTies();
        Assert.Throws<InvalidOperationException>(() => query.RemoveOrderBy());
    }

    [Fact]
    public void TopWithoutOrderByIsAllowedAndOrderByCanBeRemoved()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Top(5).OrderBy("a").RemoveOrderBy(), "SELECT TOP 5 a\nFROM   t");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").TopPercent(5.5m), "SELECT TOP 5.5 PERCENT a\nFROM   t");
    }

    [Fact]
    public void TopRejectsNegativeCounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Select("a").From("t").Top(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Select("a").From("t").TopPercent(-1m));
    }

    [Fact]
    public void ReceiverRefusesAStatementWithoutAQueryBlock()
    {
        var statement = new SelectStatement();
        Assert.Throws<InvalidOperationException>(() => statement.From("t"));
    }

    [Fact]
    public void RowLimitRules()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Offset(10));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").FetchNext(5));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Offset(10).RemoveOrderBy());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Top(1).Offset(2));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Offset(2).Top(1));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Top(5).WithTies());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Top(5).OrderBy("a").WithTies().Offset(0));
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Top(5).RemoveOrderBy(), "SELECT TOP 5 a\nFROM   t");
    }

    [Fact]
    public void OrderByInANestedQueryNeedsTopOrOffset()
    {
        var ordered = Sql.Select("a").From("t").OrderBy("a");
        Assert.Throws<InvalidOperationException>(() => ordered.AsDerivedTable("s"));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("s.a").From(ordered, "s"));
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("c").With("c", ordered));
        Assert.Throws<ArgumentException>(() => Sql.Subquery(ordered));
        Assert.Throws<ArgumentException>(() => Sql.Col("x").In(ordered));
        Assert.Throws<ArgumentException>(() => Sql.Exists(ordered));

        // TOP or OFFSET makes the ORDER BY valid in a nested query, as SQL Server allows it.
        var topped = Sql.Select("a").From("t").Top(5).OrderBy("a");
        Assert.Contains("TOP 5", topped.AsDerivedTable("s").ToSql());
        var offset = Sql.Select("a").From("t").OrderBy("a").Offset(0);
        Assert.Contains("OFFSET 0 ROWS", offset.AsDerivedTable("s").ToSql());
        Assert.NotNull(Sql.Subquery(offset));
    }

    [Fact]
    public void NamedTableFactoryIsUsedByFrom()
    {
        RoundTrip.AssertStatement(Sql.Select("a").From(Sql.Table("dbo.Assets", "a")), "SELECT a\nFROM   dbo.Assets AS a");
        RoundTrip.AssertStatement(Sql.Select("a").From(Sql.Table("dbo.Assets")), "SELECT a\nFROM   dbo.Assets");
        Assert.Throws<ArgumentException>(() => Sql.Table("dbo.Assets", "from"));
    }
}
