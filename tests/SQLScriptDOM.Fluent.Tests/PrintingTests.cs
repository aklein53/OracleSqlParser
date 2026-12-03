using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>ToSql and Validate: targets, the round-trip check, shared nodes and cycles (Review focus 3).</summary>
public class PrintingTests
{
    private static SelectStatement Sample() =>
        Sql.Select("a.AssetID").From("dbo.Assets", "a").Where(Sql.Col("a.id").Eq(Sql.Lit(1))).OrderBy("a.AssetID");

    [Fact]
    public void DefaultTargetIsSql2019()
    {
        var sql = Sample().ToSql();
        Assert.Equal(sql, Sample().ToSql(target: SqlVersion.Sql150));
    }

    [Theory]
    [InlineData(SqlVersion.Sql150)]
    [InlineData(SqlVersion.Sql160)]
    [InlineData(SqlVersion.Sql170)]
    public void SupportedTargetsPrint(SqlVersion target)
    {
        Assert.Equal("SELECT   a.AssetID\nFROM     dbo.Assets AS a\nWHERE    a.id = 1\nORDER BY a.AssetID", Sample().ToSql(target: target));
    }

    [Fact]
    public void NullTargetChecksTheRoundTripOnly()
    {
        Assert.Equal(Sample().ToSql(), Sample().ToSql(target: null));
    }

    [Theory]
    [InlineData(SqlVersion.Sql140)]
    [InlineData(SqlVersion.Sql120)]
    [InlineData(SqlVersion.Sql80)]
    public void TargetsBefore2019AreRefused(SqlVersion target)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sample().ToSql(target: target));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sample().Validate(target));
    }

    [Fact]
    public void ValidateReturnsTheSameTree()
    {
        var select = Sample();
        Assert.Same(select, select.Validate());
    }

    [Fact]
    public void PassThroughExpressionIsNotRefused()
    {
        // GREATEST is a plain function call to ScriptDom, so no parser rejects it. The README says so.
        var select = Sql.Select(Sql.Expr("GREATEST(a, b)")).From("t");
        Assert.Contains("GREATEST(a, b)", select.ToSql(target: SqlVersion.Sql150));
    }

    [Fact]
    public void SqlOptionsChangeLayoutNotTheTree()
    {
        var sql = Sample().ToSql(new SqlScriptGeneratorOptions { IncludeSemicolons = false, KeywordCasing = KeywordCasing.Lowercase });
        Assert.Contains("select", sql);
        Assert.Contains("from", sql);
    }

    [Fact]
    public void ExpressionAndConditionArePrintedAndChecked()
    {
        Assert.Equal("a = 1", Sql.Col("a").Eq(Sql.Lit(1)).ToSql());
        Assert.Equal("a IN (1, 2)", Sql.Col("a").In(Sql.Lit(1), Sql.Lit(2)).ToSql(target: null));
    }

    [Fact]
    public void TableReferenceIsCheckedInAHostStatement()
    {
        var table = Sql.Select("x").From("u").AsDerivedTable("s");
        Assert.Equal("(SELECT x\n FROM   u) AS s", table.ToSql());
        Assert.Equal("(SELECT x\n FROM   u) AS s", table.ToSql(target: null));
        Assert.Same(table, table.Validate());
    }

    [Fact]
    public void SelectWithoutBodyIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => new SelectStatement().ToSql());
        Assert.Throws<InvalidOperationException>(() => new SelectStatement { QueryExpression = new QuerySpecification() }.Validate());
    }

    [Fact]
    public void TableReferenceWithoutANameIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => new NamedTableReference().ToSql());
    }

    [Fact]
    public void NullFragmentIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => ((TSqlFragment)null!).ToSql());
        Assert.Throws<ArgumentNullException>(() => ((ScalarExpression)null!).Validate());
    }

    // ---- Review focus 3: a shared node ----

    [Fact]
    public void SharedNodeInSelectAndGroupByPrints()
    {
        var shared = Sql.Col("q.AssetID");
        var select = Sql.Select(shared, Sql.Col("x")).From("t").GroupBy(shared);
        var sql = select.ToSql();
        Assert.Equal("SELECT   q.AssetID,\n         x\nFROM     t\nGROUP BY q.AssetID", sql);
        Assert.True(FragmentComparer.StructurallyEqual(select, RoundTrip.ParseStatement(sql)));
    }

    [Fact]
    public void SharedNodeTreeIsNotACycle()
    {
        var shared = Sql.Func("MAX", Sql.Col("x"));
        var inner = Sql.Select(shared).From("t");
        var outer = Sql.Select(shared, Sql.Subquery(inner)).From("u");
        Assert.True(outer.ToSql().Length > 0);
    }

    [Fact]
    public void TreeContainingItselfIsRefused()
    {
        // The Where refuses the cycle at the call, so the statement is never built with it, and it still prints.
        var query = Sql.Select("a").From("t");
        var ex = Assert.Throws<InvalidOperationException>(() => query.Where(Sql.Col("x").In(query)));
        Assert.Contains("contains itself", ex.Message);
        Assert.DoesNotContain("WHERE", query.ToSql());
    }

    [Fact]
    public void SelfReferenceThroughAnExpressionIsRefused()
    {
        var query = Sql.Select("a").From("t");
        var condition = Sql.Col("x").Eq(Sql.Lit(1));
        query.Where(condition);
        // AndWhere refuses the cycle at the call, and the WHERE is left as it was.
        var ex = Assert.Throws<InvalidOperationException>(() => query.AndWhere(Sql.Exists(query)));
        Assert.Contains("contains itself", ex.Message);
        Assert.DoesNotContain("EXISTS", query.ToSql());
    }

    [Fact]
    public void PrintedTextReadsBackEqualForEveryOptionSet()
    {
        var select = Sample().GroupBy("a.AssetID");
        foreach (var options in new[]
                 {
                     new SqlScriptGeneratorOptions(),
                     new SqlScriptGeneratorOptions { IncludeSemicolons = false },
                     new SqlScriptGeneratorOptions { KeywordCasing = KeywordCasing.Lowercase },
                     new SqlScriptGeneratorOptions { AlignClauseBodies = false, NewLineBeforeFromClause = false },
                 })
        {
            var sql = select.ToSql(options);
            Assert.True(FragmentComparer.StructurallyEqual(select, RoundTrip.ParseStatement(sql)), sql);
        }
    }
}
