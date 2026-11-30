using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Aggregate DISTINCT, OVER windows and the window builders.</summary>
public class WindowTests
{
    private static SelectStatement Parse(string sql) => (SelectStatement)SqlParser.ParseStatement(sql);

    // DISTINCT

    [Fact]
    public void DistinctAddsKeywordToAggregate()
    {
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Col("e.dept_id")).Distinct(), "COUNT(DISTINCT e.dept_id)");
    }

    [Fact]
    public void DistinctOnQuotedColumn()
    {
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Col("\"Dept Id\"")).Distinct(), "COUNT(DISTINCT \"Dept Id\")");
    }

    [Fact]
    public void DistinctReplacesAllQuantifier()
    {
        var call = Sql.Func("COUNT", Sql.Col("a"));
        call.Quantifier = QuantifierKind.All;
        RoundTrip.AssertExpression(call.Distinct(), "COUNT(DISTINCT a)");
    }

    [Fact]
    public void DistinctInsideArithmetic()
    {
        var expr = Sql.Func("COUNT", Sql.Col("a")).Distinct().Times(Sql.Lit(2));
        RoundTrip.AssertExpression(expr, "COUNT(DISTINCT a) * 2");
    }

    [Fact]
    public void DistinctWithNoArgumentThrowsAndLeavesCallUnchanged()
    {
        var call = Sql.Func("COUNT");
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
    }

    [Fact]
    public void DistinctWithTwoArgumentsThrowsAndLeavesCallUnchanged()
    {
        var call = Sql.Func("COUNT", Sql.Col("a"), Sql.Col("b"));
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
    }

    [Fact]
    public void DistinctWithStarThrowsAndLeavesCallUnchanged()
    {
        var call = Sql.Func("COUNT", Sql.Star());
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
    }

    [Fact]
    public void DistinctWithNullCallThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ((FunctionCall)null!).Distinct());
    }

    [Fact]
    public void DistinctWithOrderByWindowThrowsAndLeavesCallUnchanged()
    {
        var window = Sql.Window().PartitionBy("grp").OrderBy("sal");
        var call = Sql.Func("COUNT", Sql.Col("a")).Over(window);
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
        Assert.Same(window, call.Over);
    }

    [Fact]
    public void DistinctWithPartitionOnlyWindowIsAllowed()
    {
        var call = Sql.Func("COUNT", Sql.Col("dept")).Over(Sql.Window().PartitionBy("grp")).Distinct();
        RoundTrip.AssertExpression(call, "COUNT(DISTINCT dept) OVER (PARTITION BY grp)");
    }

    [Fact]
    public void DistinctOnParsedCallPrintsAndRoundTrips()
    {
        var parsed = (FunctionCall)SqlParser.ParseExpression("COUNT(a)");
        RoundTrip.AssertExpression(parsed.Distinct(), "COUNT(DISTINCT a)");
    }

    // OVER

    [Fact]
    public void OverWithPartitionAndOrder()
    {
        var call = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderByDesc("sal"));
        RoundTrip.AssertExpression(call, "ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC)");
    }

    [Fact]
    public void OverEmptyWindowPrintsEmptyParentheses()
    {
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(), "COUNT(*) OVER ()");
    }

    [Fact]
    public void OverEmptyMethodReplacesExistingWindow()
    {
        var call = Sql.Func("SUM", Sql.Col("a")).Over(Sql.Window().PartitionBy("g"));
        RoundTrip.AssertExpression(call.Over(), "SUM(a) OVER ()");
    }

    [Fact]
    public void OverReplacesExistingWindow()
    {
        var call = Sql.Func("SUM", Sql.Col("a")).Over(Sql.Window().PartitionBy("g"));
        call.Over(Sql.Window().PartitionBy("h"));
        RoundTrip.AssertExpression(call, "SUM(a) OVER (PARTITION BY h)");
    }

    [Fact]
    public void OverWithNullCallThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ((FunctionCall)null!).Over(Sql.Window()));
        Assert.Throws<ArgumentNullException>(() => ((FunctionCall)null!).Over());
    }

    [Fact]
    public void OverWithNullWindowThrowsAndLeavesCallUnchanged()
    {
        var call = Sql.Func("SUM", Sql.Col("a")).Over(Sql.Window().PartitionBy("g"));
        Assert.Throws<ArgumentNullException>(() => call.Over((WindowSpec)null!));
        RoundTrip.AssertExpression(call, "SUM(a) OVER (PARTITION BY g)");
    }

    [Fact]
    public void OverDistinctCallWithOrderByWindowThrowsAndLeavesCallUnchanged()
    {
        var call = Sql.Func("COUNT", Sql.Col("a")).Distinct();
        var window = Sql.Window().PartitionBy("g").OrderBy("s");
        Assert.Throws<InvalidOperationException>(() => call.Over(window));
        Assert.Null(call.Over);
        RoundTrip.AssertExpression(call, "COUNT(DISTINCT a)");
    }

    [Fact]
    public void OverDistinctCallWithPartitionOnlyWindowIsAllowed()
    {
        var call = Sql.Func("COUNT", Sql.Col("a")).Distinct().Over(Sql.Window().PartitionBy("g"));
        RoundTrip.AssertExpression(call, "COUNT(DISTINCT a) OVER (PARTITION BY g)");
    }

    [Fact]
    public void OverDistinctCallWithEmptyWindowIsAllowed()
    {
        var call = Sql.Func("COUNT", Sql.Col("a")).Distinct().Over();
        RoundTrip.AssertExpression(call, "COUNT(DISTINCT a) OVER ()");
    }

    [Fact]
    public void WindowedCallAsSelectItemWithAlias()
    {
        var item = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderByDesc("sal")).As("rn");
        RoundTrip.AssertStatement(
            Sql.Select(item).From("emp"),
            "SELECT ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC) AS rn FROM emp");
    }

    [Fact]
    public void WindowedCallInOrderBy()
    {
        var sort = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderByDesc("sal"));
        RoundTrip.AssertStatement(
            Sql.Select("id").From("emp").OrderBy(sort),
            "SELECT id FROM emp ORDER BY ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC)");
    }

    [Fact]
    public void WindowedCallInArithmetic()
    {
        var expr = Sql.Func("ROW_NUMBER").Over(Sql.Window().OrderBy("sal")).Plus(Sql.Lit(1));
        RoundTrip.AssertExpression(expr, "ROW_NUMBER() OVER (ORDER BY sal) + 1");
    }

    [Fact]
    public void WindowedCallInComparisonInsideCase()
    {
        var rank = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderBy("sal"));
        var position = Sql.Case().When(rank.Eq(Sql.Lit(1)), Sql.Lit("first")).Else(Sql.Lit("other")).End();
        RoundTrip.AssertStatement(
            Sql.Select(position.As("pos")).From("emp"),
            "SELECT CASE WHEN ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal) = 1 THEN 'first' ELSE 'other' END AS pos FROM emp");
    }

    [Fact]
    public void WindowedCallAddedToParsedQuery()
    {
        var statement = Parse("SELECT id FROM emp");
        statement.AddColumn(
            Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderByDesc("sal")),
            "rn");
        RoundTrip.AssertStatement(statement, "SELECT id, ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC) AS rn FROM emp");
    }

    [Fact]
    public void DistinctWindowedCallAddedToParsedQuery()
    {
        var statement = Parse("SELECT grp FROM emp");
        statement.AddColumn(
            Sql.Func("COUNT", Sql.Col("dept")).Distinct().Over(Sql.Window().PartitionBy("grp")),
            "n");
        RoundTrip.AssertStatement(statement, "SELECT grp, COUNT(DISTINCT dept) OVER (PARTITION BY grp) AS n FROM emp");
    }

    [Fact]
    public void ParsedWindowedCallRoundTrips()
    {
        var parsed = (FunctionCall)SqlParser.ParseExpression("COUNT(DISTINCT dept) OVER (PARTITION BY grp)");
        RoundTrip.AssertExpression(parsed, "COUNT(DISTINCT dept) OVER (PARTITION BY grp)");
    }

    // Window builders

    [Fact]
    public void SqlWindowIsEmpty()
    {
        var window = Sql.Window();
        Assert.Null(window.Name);
        Assert.Null(window.PartitionBy);
        Assert.Null(window.OrderBy);
        Assert.Null(window.Frame);
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER ()");
    }

    [Fact]
    public void PartitionByExpressionsAppend()
    {
        var window = Sql.Window().PartitionBy(Sql.Col("a")).PartitionBy(Sql.Col("b"), Sql.Col("c"));
        RoundTrip.AssertExpression(Sql.Func("RANK").Over(window.OrderBy("x")), "RANK() OVER (PARTITION BY a, b, c ORDER BY x)");
    }

    [Fact]
    public void PartitionByColumnNamesAppend()
    {
        var window = Sql.Window().PartitionBy("a", "e.b").PartitionBy("c");
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (PARTITION BY a, e.b, c)");
    }

    [Fact]
    public void PartitionByQuotedColumnName()
    {
        var window = Sql.Window().PartitionBy("\"Dept Id\"");
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (PARTITION BY \"Dept Id\")");
    }

    [Fact]
    public void PartitionByExpressionEmptyThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window().PartitionBy("a");
        Assert.Throws<ArgumentException>(() => window.PartitionBy(Array.Empty<Expression>()));
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (PARTITION BY a)");
    }

    [Fact]
    public void PartitionByColumnEmptyThrows()
    {
        var window = Sql.Window();
        Assert.Throws<ArgumentException>(() => window.PartitionBy(Array.Empty<string>()));
        Assert.Null(window.PartitionBy);
    }

    [Fact]
    public void PartitionByNullExpressionThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window().PartitionBy("a");
        Assert.Throws<ArgumentNullException>(() => window.PartitionBy(Sql.Col("b"), null!));
        Assert.Single(window.PartitionBy!.Items);
    }

    [Fact]
    public void PartitionByNullColumnThrows()
    {
        var window = Sql.Window();
        Assert.Throws<ArgumentNullException>(() => window.PartitionBy("a", null!));
        Assert.Null(window.PartitionBy);
    }

    [Fact]
    public void PartitionByInvalidColumnNameThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window();
        Assert.Throws<ArgumentException>(() => window.PartitionBy("a b c"));
        Assert.Null(window.PartitionBy);
    }

    [Fact]
    public void PartitionByNullWindowThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ((WindowSpec)null!).PartitionBy("a"));
        Assert.Throws<ArgumentNullException>(() => ((WindowSpec)null!).PartitionBy(Sql.Col("a")));
    }

    [Fact]
    public void OrderByAscendingPrintsNoDirection()
    {
        var window = Sql.Window().OrderBy("a");
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (ORDER BY a)");
    }

    [Fact]
    public void OrderByDescendingPrintsDesc()
    {
        var window = Sql.Window().OrderByDesc("a");
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (ORDER BY a DESC)");
    }

    [Fact]
    public void OrderByWithNullsFirst()
    {
        var window = Sql.Window().OrderBy("a", NullsOrdering.First);
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (ORDER BY a NULLS FIRST)");
    }

    [Fact]
    public void OrderByDescWithNullsLast()
    {
        var window = Sql.Window().OrderByDesc("a", NullsOrdering.Last);
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (ORDER BY a DESC NULLS LAST)");
    }

    [Fact]
    public void OrderByExpressionOverloadsPrint()
    {
        var window = Sql.Window()
            .OrderBy(Sql.Col("a"))
            .OrderByDesc(Sql.Col("b"))
            .OrderBy(Sql.Col("c"), NullsOrdering.First)
            .OrderByDesc(Sql.Col("d"), NullsOrdering.Last);
        RoundTrip.AssertExpression(
            Sql.Func("COUNT", Sql.Star()).Over(window),
            "COUNT(*) OVER (ORDER BY a, b DESC, c NULLS FIRST, d DESC NULLS LAST)");
    }

    [Fact]
    public void OrderByColumnNameOverloadsPrint()
    {
        var window = Sql.Window()
            .OrderBy("a", NullsOrdering.First)
            .OrderByDesc("e.b");
        RoundTrip.AssertExpression(
            Sql.Func("COUNT", Sql.Star()).Over(window),
            "COUNT(*) OVER (ORDER BY a NULLS FIRST, e.b DESC)");
    }

    [Fact]
    public void OrderByQuotedColumnName()
    {
        var window = Sql.Window().OrderByDesc("\"Sal Amt\"", NullsOrdering.Last);
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(window), "COUNT(*) OVER (ORDER BY \"Sal Amt\" DESC NULLS LAST)");
    }

    [Fact]
    public void OrderByNullExpressionThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window().OrderBy("a");
        Assert.Throws<ArgumentNullException>(() => window.OrderBy((Expression)null!));
        Assert.Throws<ArgumentNullException>(() => window.OrderByDesc((Expression)null!, NullsOrdering.First));
        Assert.Single(window.OrderBy!.Items);
    }

    [Fact]
    public void OrderByNullColumnThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window();
        Assert.Throws<ArgumentNullException>(() => window.OrderBy((string)null!));
        Assert.Throws<ArgumentNullException>(() => window.OrderByDesc((string)null!));
        Assert.Null(window.OrderBy);
    }

    [Fact]
    public void OrderByInvalidColumnNameThrowsAndLeavesWindowUnchanged()
    {
        var window = Sql.Window().OrderBy("a");
        Assert.Throws<ArgumentException>(() => window.OrderByDesc("a b c"));
        Assert.Single(window.OrderBy!.Items);
    }

    [Fact]
    public void OrderByNullWindowThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ((WindowSpec)null!).OrderBy("a"));
        Assert.Throws<ArgumentNullException>(() => ((WindowSpec)null!).OrderByDesc(Sql.Col("a")));
    }

    [Fact]
    public void NamedWindowRefusesPartitionByAndOrderByAndIsUnchanged()
    {
        var named = (FunctionCall)SqlParser.ParseExpression("COUNT(*) OVER w");
        var window = named.Over!;
        Assert.NotNull(window.Name);
        Assert.Throws<InvalidOperationException>(() => window.PartitionBy("a"));
        Assert.Throws<InvalidOperationException>(() => window.OrderBy("a"));
        Assert.Null(window.PartitionBy);
        Assert.Null(window.OrderBy);
    }

    // DISTINCT with KEEP

    [Fact]
    public void DistinctWithKeepClauseThrowsAndLeavesCallUnchanged()
    {
        var call = (FunctionCall)SqlParser.ParseExpression("MAX(a) KEEP (DENSE_RANK FIRST ORDER BY b)");
        Assert.NotNull(call.Keep);
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
    }

    [Fact]
    public void DistinctWithKeepClauseOnBuiltCallThrowsAndLeavesCallUnchanged()
    {
        var keep = (FunctionCall)SqlParser.ParseExpression("MAX(a) KEEP (DENSE_RANK FIRST ORDER BY b)");
        var call = Sql.Func("MAX", Sql.Col("a"));
        call.Keep = keep.Keep;
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.Null(call.Quantifier);
    }

    [Fact]
    public void KeepWithDistinctSetDirectlyFailsToPrint()
    {
        var call = (FunctionCall)SqlParser.ParseExpression("MAX(a) KEEP (DENSE_RANK FIRST ORDER BY b)");
        call.Quantifier = QuantifierKind.Distinct;
        Assert.Throws<InvalidOperationException>(() => call.ToSql());
        Assert.Throws<InvalidOperationException>(() => call.Validate());
    }

    [Fact]
    public void KeepWithoutDistinctPrints()
    {
        var call = (FunctionCall)SqlParser.ParseExpression("MAX(a) KEEP (DENSE_RANK FIRST ORDER BY b)");
        Assert.Equal("MAX(a) KEEP (DENSE_RANK FIRST ORDER BY b)", call.ToSql());
    }

    // Late ORDER BY on a window attached to a DISTINCT call

    [Fact]
    public void LateOrderByOnSharedWindowFailsToPrintDistinctCall()
    {
        var window = Sql.Window().PartitionBy("a");
        var call = Sql.Func("COUNT", Sql.Col("x")).Distinct().Over(window);
        window.OrderBy("b");
        Assert.Throws<InvalidOperationException>(() => call.ToSql());
        Assert.Throws<InvalidOperationException>(() => call.Validate());
        Assert.Equal(QuantifierKind.Distinct, call.Quantifier);
    }

    [Fact]
    public void LateOrderByThroughCallOverFailsToPrintDistinctCall()
    {
        var call = Sql.Func("COUNT", Sql.Col("x")).Distinct().Over(Sql.Window().PartitionBy("a"));
        call.Over!.OrderBy("b");
        Assert.Throws<InvalidOperationException>(() => call.ToSql());
        Assert.Throws<InvalidOperationException>(() => call.Validate());
    }

    [Fact]
    public void LateOrderByInParsedStatementFailsToPrint()
    {
        var statement = Parse("SELECT id FROM t");
        var window = Sql.Window().PartitionBy("a");
        statement.AddColumn(Sql.Func("COUNT", Sql.Col("x")).Distinct().Over(window), "c");
        window.OrderBy("y");
        Assert.Throws<InvalidOperationException>(() => statement.ToSql());
    }

    [Fact]
    public void ParsedDistinctWindowWithOrderByFailsToPrint()
    {
        var statement = SqlParser.ParseStatement("SELECT COUNT(DISTINCT x) OVER (ORDER BY y) FROM t");
        Assert.Throws<InvalidOperationException>(() => statement.ToSql());
    }

    [Fact]
    public void ParsedNonDistinctWindowWithOrderByPrints()
    {
        var statement = SqlParser.ParseStatement("SELECT COUNT(x) OVER (ORDER BY y) FROM t");
        Assert.Equal("SELECT COUNT(x) OVER (ORDER BY y) FROM t", statement.ToSql());
    }

    [Fact]
    public void LateOrderByOnPartitionOnlyDistinctCallPrints()
    {
        var window = Sql.Window().PartitionBy("a");
        var call = Sql.Func("COUNT", Sql.Col("x")).Distinct().Over(window);
        window.PartitionBy("b");
        Assert.Equal("COUNT(DISTINCT x) OVER (PARTITION BY a, b)", call.ToSql());
    }

    // Shared windows

    [Fact]
    public void SharedWindowChangeShowsInBothCalls()
    {
        var window = Sql.Window();
        var first = Sql.Func("COUNT", Sql.Col("a")).Over(window);
        var second = Sql.Func("SUM", Sql.Col("b")).Over(window);
        window.PartitionBy("g");
        Assert.Equal("COUNT(a) OVER (PARTITION BY g)", first.ToSql());
        Assert.Equal("SUM(b) OVER (PARTITION BY g)", second.ToSql());
        Assert.Same(first.Over, second.Over);
    }
}
