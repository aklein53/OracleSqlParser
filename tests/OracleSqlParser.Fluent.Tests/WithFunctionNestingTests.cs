using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// A query with <c>WITH FUNCTION</c> or <c>WITH PROCEDURE</c> is valid only as the top-level statement. Oracle 23 rejects it anywhere
/// nested with ORA-32034, so every builder that nests a query refuses it at the call. A plain common table expression stays accepted.
/// </summary>
public class WithFunctionNestingTests
{
    private const string Fn = "WITH FUNCTION f RETURN NUMBER IS BEGIN RETURN 1; END; ";

    /// <summary>A query that declares a function in its own WITH clause.</summary>
    private static SelectStatement Declaring() => (SelectStatement)SqlParser.ParseStatement(Fn + "SELECT f() AS v FROM dual");

    private static void AssertRefused(Action action)
    {
        var ex = Assert.Throws<InvalidOperationException>(action);
        Assert.Contains("ORA-32034", ex.Message);
    }

    [Fact]
    public void TopLevelDeclarationIsAccepted()
    {
        Assert.Equal(Fn + "SELECT f() AS v FROM dual", Declaring().ToSql());
    }

    [Fact]
    public void PlainCommonTableExpressionIsStillAccepted()
    {
        var plain = (SelectStatement)SqlParser.ParseStatement("WITH x AS (SELECT 1 a FROM dual) SELECT a FROM x");
        Assert.Equal("SELECT * FROM (WITH x AS (SELECT 1 AS a FROM dual) SELECT a FROM x) d",
            Sql.Select("*").From(plain, "d").ToSql());
        Assert.Equal("(WITH x AS (SELECT 1 AS a FROM dual) SELECT a FROM x) d",
            plain.AsDerivedTable("d").ToSql());
    }

    [Fact]
    public void AsDerivedTableRefusesADeclaration()
    {
        var q = Declaring();
        AssertRefused(() => q.AsDerivedTable("d"));
        AssertRefused(() => q.AsDerivedTable(new Identifier { Value = "D", Text = "d" }));
        Assert.False(q.CanAsDerivedTable("d", out var reason));
        Assert.Contains("ORA-32034", reason);
        Assert.Equal(Fn + "SELECT f() AS v FROM dual", q.ToSql());
    }

    [Fact]
    public void FromSubqueryRefusesADeclaration()
    {
        var s = Sql.Select("*");
        AssertRefused(() => s.From(Declaring(), "d"));
        Assert.False(s.CanFrom(Declaring(), "d", out var reason));
        Assert.Contains("ORA-32034", reason);
    }

    [Fact]
    public void FromTableReferenceRefusesADeclarationInASubquery()
    {
        TableReference table = new SubqueryTable { Query = Declaring(), Alias = new Identifier { Value = "D", Text = "d" } };
        AssertRefused(() => Sql.Select("*").From(table));
        Assert.False(Sql.Select("*").CanFrom(table, out var reason));
        Assert.Contains("ORA-32034", reason);
    }

    [Fact]
    public void ExpressionSubqueriesRefuseADeclaration()
    {
        AssertRefused(() => Sql.Exists(Declaring()));
        AssertRefused(() => Sql.Subquery(Declaring()));
        AssertRefused(() => Sql.Col("a").In(Declaring()));
        AssertRefused(() => Sql.Col("a").NotIn(Declaring()));
    }

    [Fact]
    public void WithRefusesADeclarationInACommonTableExpression()
    {
        var s = Sql.Select("a").From("t");
        AssertRefused(() => s.With("c", Declaring()));
        Assert.False(s.CanWith("c", Declaring(), out var reason));
        Assert.Contains("ORA-32034", reason);
    }

    [Fact]
    public void SetOperationRefusesADeclarationInTheOtherQuery()
    {
        var s = Sql.Select("a").From("t");
        AssertRefused(() => s.Union(Declaring()));
        AssertRefused(() => s.UnionAll(Declaring()));
        AssertRefused(() => s.Intersect(Declaring()));
        AssertRefused(() => s.Minus(Declaring()));
    }

    [Fact]
    public void InsertAndMergeRefuseADeclarationBecauseTheyNeedTheHint()
    {
        AssertRefused(() => Sql.InsertInto("t").Query(Declaring()));
        AssertRefused(() => Sql.MergeInto("t").Using(Declaring(), "s"));
        AssertRefused(() => Sql.MergeInto("t").Using(Declaring()));
    }

    [Fact]
    public void ConditionOnAQueryWithADeclarationIsRefusedAtTheCall()
    {
        var s = Sql.Select("a").From("t");
        AssertRefused(() => s.Where(Sql.Exists(Declaring())));
    }
}
