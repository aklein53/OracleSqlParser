using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>A lone subquery passed to the value-list overload of IN builds the same tree as the query overload.</summary>
public class InSubqueryTests
{
    [Fact]
    public void InWithOneSubqueryBuildsTheSameTreeAsInWithSelect()
    {
        var viaSubquery = Sql.Col("a").In(Sql.Subquery(Sql.Select("x").From("t")));
        var viaQuery = Sql.Col("a").In(Sql.Select("x").From("t"));
        RoundTrip.AssertExpression(viaSubquery, "a IN (SELECT x FROM t)");
        Assert.True(SqlNodeComparer.StructurallyEqual(viaSubquery, viaQuery));
    }

    [Fact]
    public void NotInWithOneSubqueryBuildsTheSameTreeAsNotInWithSelect()
    {
        var viaSubquery = Sql.Col("a").NotIn(Sql.Subquery(Sql.Select("x").From("t")));
        var viaQuery = Sql.Col("a").NotIn(Sql.Select("x").From("t"));
        RoundTrip.AssertExpression(viaSubquery, "a NOT IN (SELECT x FROM t)");
        Assert.True(SqlNodeComparer.StructurallyEqual(viaSubquery, viaQuery));
    }

    [Fact]
    public void InWithSubqueryAndOtherValuesThrowsAndPointsToTheQueryOverload()
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Col("a").In(Sql.Subquery(Sql.Select("x").From("t")), Sql.Lit(2)));
        Assert.Contains("In(SelectStatement)", ex.Message);
        Assert.Throws<ArgumentException>(() => Sql.Col("a").NotIn(Sql.Lit(2), Sql.Subquery(Sql.Select("x").From("t"))));
    }

    [Fact]
    public void InWithPlainValuesIsUnchanged() =>
        RoundTrip.AssertExpression(Sql.Col("a").In(Sql.Lit(1), Sql.Lit(2)), "a IN (1, 2)");
}
