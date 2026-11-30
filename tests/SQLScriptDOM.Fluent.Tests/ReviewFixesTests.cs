using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>The milestone 2 review: set-operation grouping, row limits, checks on query blocks, names, and the literal and CASE forms.</summary>
public class ReviewFixesTests
{
    private static SelectStatement One(int n) => Sql.Select(Sql.Lit(n));

    private static SelectStatement Apply(string op, SelectStatement left, SelectStatement right) => op switch
    {
        "Union" => left.Union(right),
        "UnionAll" => left.UnionAll(right),
        "Intersect" => left.Intersect(right),
        "Except" => left.Except(right),
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };

    public static IEnumerable<object[]> OperatorPairs()
    {
        string[] ops = ["Union", "UnionAll", "Intersect", "Except"];
        foreach (var outer in ops)
        {
            foreach (var inner in ops) yield return [outer, inner];
        }
    }

    // ---- 1. set-operation precedence: INTERSECT binds tighter on SQL Server ----

    [Theory]
    [MemberData(nameof(OperatorPairs))]
    public void EveryPairOfSetOperatorsKeepsItsGrouping(string outer, string inner)
    {
        // Left-nested: (1 outer 2) inner 3. The parentheses are needed only when INTERSECT is the outer operator over a UNION or EXCEPT.
        var leftNested = Apply(inner, Apply(outer, One(1), One(2)), One(3)).ToSql();
        var leftNeedsParentheses = inner == "Intersect" && outer is "Union" or "UnionAll" or "Except";
        Assert.Equal(leftNeedsParentheses, leftNested.StartsWith("(SELECT", StringComparison.Ordinal));

        // Right-nested: 1 outer (2 inner 3). A set operation on the right is always parenthesized.
        var rightNested = Apply(outer, One(1), Apply(inner, One(2), One(3))).ToSql();
        Assert.Contains("(SELECT 2", rightNested);
    }

    [Fact]
    public void IntersectOverUnionIsParenthesizedOnTheLeft()
    {
        var sql = Apply("Intersect", Apply("Union", One(1), One(2)), One(3)).ToSql();
        Assert.StartsWith("(SELECT 1", sql);
        Assert.True(sql.IndexOf(")", StringComparison.Ordinal) < sql.IndexOf("INTERSECT", StringComparison.Ordinal));
    }

    [Fact]
    public void UnionOverIntersectNeedsNoParentheses()
    {
        var sql = Apply("Union", Apply("Intersect", One(1), One(2)), One(3)).ToSql();
        Assert.StartsWith("SELECT 1", sql);
    }

    // ---- 2. RemoveOrderBy refuses every row limit and OFFSET ----

    [Fact]
    public void RemoveOrderByRefusesEveryTop()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Top(5).OrderBy("a").RemoveOrderBy());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").TopPercent(5m).OrderBy("a").RemoveOrderBy());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Top(5).OrderBy("a").WithTies().RemoveOrderBy());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").Offset(0).RemoveOrderBy());
    }

    [Fact]
    public void RemoveOrderByWorksOnASetOperation()
    {
        var union = Sql.Select("a").From("t").Union(Sql.Select("b").From("u")).OrderBy("a");
        Assert.Contains("ORDER BY a", union.ToSql());
        Assert.DoesNotContain("ORDER BY", union.RemoveOrderBy().ToSql());
    }

    [Fact]
    public void OrderByWorksOnASetOperation()
    {
        var union = Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));
        Assert.Contains("ORDER BY b DESC", union.OrderByDesc("b").ToSql());
    }

    // ---- 4. ToSql and Validate check query blocks; other fragments are refused ----

    [Fact]
    public void QueryBlockWithoutParenthesesIsRefusedInsteadOfPrintedWrong()
    {
        var sum = new BinaryExpression { FirstExpression = Sql.Col("a"), BinaryExpressionType = BinaryExpressionType.Add, SecondExpression = Sql.Col("b") };
        var product = new BinaryExpression { FirstExpression = sum, BinaryExpressionType = BinaryExpressionType.Multiply, SecondExpression = Sql.Col("c") };
        var query = new QuerySpecification();
        query.SelectElements.Add(new SelectScalarExpression { Expression = product });
        Assert.Throws<InvalidOperationException>(() => query.ToSql());
        Assert.Throws<InvalidOperationException>(() => query.Validate());
    }

    [Fact]
    public void QueryBlocksAndSetOperationsCanBeChecked()
    {
        var block = (QueryExpression)Sql.Select("a").From("t").QueryExpression;
        Assert.Contains("FROM", block.ToSql());
        var set = (QueryExpression)Sql.Select("a").From("t").Union(Sql.Select("b").From("u")).QueryExpression;
        Assert.Contains("UNION", set.ToSql());
        Assert.Same(set, set.Validate());
    }

    [Fact]
    public void FragmentsThatCannotBeCheckedAloneAreRefusedNamingTheirType()
    {
        var element = new SelectScalarExpression { Expression = Sql.Col("a") };
        Assert.Contains("SelectScalarExpression", Assert.Throws<InvalidOperationException>(() => element.ToSql()).Message);
        Assert.Throws<InvalidOperationException>(() => element.Validate());

        var where = new WhereClause { SearchCondition = Sql.Col("a").IsNull() };
        Assert.Contains("WhereClause", Assert.Throws<InvalidOperationException>(() => where.ToSql()).Message);
    }

    // ---- 5. derived tables and CTEs: names (Msg 8155, 8156) and CTE names (Msg 239) ----

    [Fact]
    public void DerivedTableColumnsMustBeNamed()
    {
        var unnamed = Sql.Select(Sql.Lit(1)).From("t");
        Assert.Contains("8155", Assert.Throws<InvalidOperationException>(() => unnamed.AsDerivedTable("s")).Message);

        var function = Sql.Select(Sql.Func("MAX", Sql.Col("a"))).From("t");
        Assert.Throws<InvalidOperationException>(() => function.AsDerivedTable("s"));

        // A column through parentheses has the column's name, and an alias names anything. BrM's (y) item is valid.
        Assert.Contains("(y)", Sql.Select(Sql.Col("a.AssetID"), Sql.Expr("(y)")).From("t").AsDerivedTable("s").ToSql());
        Assert.NotNull(Sql.Select(Sql.Lit(1).As("one")).From("t").AsDerivedTable("s"));
    }

    [Fact]
    public void DerivedTableColumnNamesAreUniqueIgnoringCase()
    {
        Assert.Contains("8156", Assert.Throws<InvalidOperationException>(() => Sql.Select("a.x", "b.X").From("t").AsDerivedTable("s")).Message);
        Assert.Throws<InvalidOperationException>(() => Sql.Select("x", "[X]").From("t").AsDerivedTable("s"));
        Assert.NotNull(Sql.Select(Sql.Star(), Sql.Col("x")).From("t").AsDerivedTable("s"));
    }

    [Fact]
    public void SetOperationDerivedTableUsesTheFirstQueryNames()
    {
        var table = Sql.Select("a").From("t").Union(Sql.Select(Sql.Lit(1)).From("u")).AsDerivedTable("s");
        Assert.StartsWith("(SELECT a", table.ToSql());
    }

    [Fact]
    public void CteColumnsMustBeNamedAndCteNamesUnique()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("c").With("c", Sql.Select(Sql.Lit(1)).From("t")));

        var query = Sql.Select("a").From("c1").With("c1", Sql.Select("a").From("t"));
        Assert.Contains("239", Assert.Throws<InvalidOperationException>(() => query.With("C1", Sql.Select("a").From("t"))).Message);
    }

    // ---- 6. TOP PERCENT range ----

    [Theory]
    [InlineData(-0.5)]
    [InlineData(100.5)]
    public void TopPercentOutsideZeroToHundredIsRefused(double value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Select("a").From("t").TopPercent((decimal)value));

    [Fact]
    public void TopPercentAcceptsTheEnds()
    {
        Assert.Contains("TOP 0 PERCENT", Sql.Select("a").From("t").TopPercent(0m).ToSql());
        Assert.Contains("TOP 100 PERCENT", Sql.Select("a").From("t").TopPercent(100m).ToSql());
    }

    // ---- 7. row-count literals in OFFSET and FETCH FIRST ----

    [Fact]
    public void OffsetLiteralMustBeAnIntegerOfZeroOrMore()
    {
        var ordered = Sql.Select("a").From("t").OrderBy("a");
        Assert.Throws<ArgumentException>(() => ordered.Offset(Sql.Lit(1.5m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ordered.Offset(Sql.Lit(-1)));
        Assert.Contains("OFFSET 0 ROWS", ordered.Offset(Sql.Lit(0)).ToSql());
    }

    [Fact]
    public void FetchFirstLiteralMustBeAnIntegerOfOneOrMore()
    {
        var offset = Sql.Select("a").From("t").OrderBy("a").Offset(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => offset.FetchFirst(Sql.Lit(0)));
        Assert.Throws<ArgumentException>(() => offset.FetchFirst(Sql.Lit(2.5m)));
        Assert.Contains("FETCH NEXT 3 ROWS ONLY", offset.FetchFirst(Sql.Lit(3)).ToSql());
    }

    [Fact]
    public void ColumnAsRowCountIsRefusedAndVariablesAreLeftAlone()
    {
        var ordered = Sql.Select("a").From("t").OrderBy("a");
        var ex = Assert.Throws<ArgumentException>(() => ordered.Offset(Sql.Col("n")));
        Assert.Contains("4115", ex.Message);
        Assert.Throws<ArgumentException>(() => ordered.Offset(Sql.Col("n")).FetchFirst(Sql.Col("m")));

        Assert.Contains("OFFSET @n ROWS", ordered.Offset(Sql.Bind("n")).ToSql());
    }

    [Fact]
    public void FetchFirstPrintsFetchNextAndReadsBack()
    {
        var statement = Sql.Select("a").From("t").OrderBy("a").Offset(1).FetchFirst(2);
        Assert.Contains("OFFSET 1 ROWS FETCH NEXT 2 ROWS ONLY", statement.ToSql());
    }

    [Fact]
    public void TopAcceptsAnExpression()
    {
        Assert.Contains("TOP (@n)", Sql.Select("a").From("t").Top(Sql.Bind("n")).ToSql());
    }

    // ---- 8. naming parity: simple CASE, Script, schema-qualified functions ----

    [Fact]
    public void SimpleCaseComparesTheOperand()
    {
        RoundTrip.AssertExpression(
            Sql.Case(Sql.Col("a")).When(Sql.Lit(1), Sql.Lit("one")).Else(Sql.Lit("other")).End(),
            "CASE a WHEN 1 THEN 'one' ELSE 'other' END");
    }

    [Fact]
    public void SearchedAndSimpleCaseDoNotMix()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Case(Sql.Col("a")).When(Sql.Col("b").IsNull(), Sql.Lit(1)));
        Assert.Throws<InvalidOperationException>(() => Sql.Case().When(Sql.Lit(1), Sql.Lit(2)));
    }

    [Fact]
    public void ScriptPrintsItsStatements()
    {
        var script = Sql.Script(Sql.Select("a").From("t"), Sql.Select("b").From("u"));
        var sql = script.ToSql();
        Assert.Contains("SELECT a", sql);
        Assert.Contains("SELECT b", sql);
        Assert.Throws<ArgumentException>(() => Sql.Script());
    }

    [Fact]
    public void SchemaQualifiedFunctionRoundTrips()
    {
        RoundTrip.AssertExpression(Sql.Func("dbo.fn", Sql.Col("x")), "dbo.fn(x)");
        RoundTrip.AssertExpression(Sql.Func("[dbo].[My Fn]", Sql.Col("x")), "[dbo].[My Fn](x)");
    }

    [Theory]
    [InlineData("[MAX]")]
    [InlineData("\"MAX\"")]
    public void UnqualifiedQuotedFunctionNameIsRefused(string name) =>
        Assert.Throws<ArgumentException>(() => Sql.Func(name, Sql.Col("x")));

    [Fact]
    public void TwoArgumentTrimPrintsTheFromForm()
    {
        // Oracle Fluent refuses TRIM here. The 2-argument form prints as TRIM(a FROM b) and reads back as the same tree.
        Assert.Equal("TRIM(a FROM b)", Sql.Func("TRIM", Sql.Col("a"), Sql.Col("b")).ToSql());
    }

    [Fact]
    public void AtTimeZoneOperandKeepsItsParentheses()
    {
        RoundTrip.AssertExpression(Sql.Expr("(a + b) AT TIME ZONE 'UTC'"), "(a + b) AT TIME ZONE 'UTC'");
        RoundTrip.AssertExpression(Sql.Expr("a AT TIME ZONE 'UTC'").Plus(Sql.Lit(1)), "a AT TIME ZONE 'UTC' + 1");
    }

    // ---- later items: bind names and subnormal literals ----

    [Fact]
    public void BindNameOverOneHundredTwentyEightCharactersIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Sql.Bind(new string('a', 128)));
        Assert.Contains("@" + new string('a', 127), Sql.Bind(new string('a', 127)).ToSql());
    }

    [Fact]
    public void NonZeroDoubleBelowTheSmallestNormalIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(1e-310));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(-5e-324));
        RoundTrip.AssertExpression(Sql.Lit(0.0), "0E0");
        RoundTrip.AssertExpression(Sql.Lit(2.3e-308), "2.3E-308");
    }
}
