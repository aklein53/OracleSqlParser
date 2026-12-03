using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// A builder that attaches a caller's node to a statement refuses, at the call, a node that contains the statement. Before, the
/// statement was built and the refusal came later, from <c>ToSql</c>. Each case builds the node around the statement, makes the call,
/// and checks that the call throws with "contains itself" and leaves the statement as it was. The <c>Can*</c> predicates report the same.
/// </summary>
public class CycleAttachTests
{
    private static SelectStatement Query() => Sql.Select("a").From("t");

    /// <summary>The call throws the refusal, and the statement prints as it did before the call.</summary>
    private static void AssertRefusedAtTheCall(SelectStatement q, Action call)
    {
        string before = q.ToSql();
        var ex = Assert.Throws<InvalidOperationException>(call);
        Assert.Contains("contains itself", ex.Message);
        Assert.Equal(before, q.ToSql());
    }

    private static void AssertCanRefuses(bool ok, string? reason)
    {
        Assert.False(ok);
        Assert.Contains("contains itself", reason);
    }

    // ---- conditions ----

    [Fact]
    public void WhereRefusesAConditionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.Where(Sql.Exists(q)));
    }

    [Fact]
    public void AndAndOrWhereRefuseAConditionThatContainsTheStatement()
    {
        var q = Query().Where(Sql.Col("a").Eq(Sql.Lit(1)));
        AssertRefusedAtTheCall(q, () => q.AndWhere(Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.OrWhere(Sql.Exists(q)));
    }

    [Fact]
    public void HavingRefusesAConditionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.Having(Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.AndHaving(Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.OrHaving(Sql.Exists(q)));
    }

    [Fact]
    public void JoinRefusesAnOnConditionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.Join("u", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.Join("u", "x", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.Join(Sql.Table("u"), Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.LeftJoin("u", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.LeftJoin("u", "x", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.LeftJoin(Sql.Table("u"), Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.RightJoin("u", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.RightJoin("u", "x", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.RightJoin(Sql.Table("u"), Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.FullJoin("u", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.FullJoin("u", "x", Sql.Exists(q)));
        AssertRefusedAtTheCall(q, () => q.FullJoin(Sql.Table("u"), Sql.Exists(q)));
    }

    [Fact]
    public void CanLeftJoinReportsAnOnConditionThatContainsTheStatement()
    {
        var q = Query();
        AssertCanRefuses(q.CanLeftJoin("u", Sql.Exists(q), out var reason), reason);
        AssertCanRefuses(q.CanLeftJoin(Sql.Table("u"), Sql.Exists(q), out var tableReason), tableReason);
        Assert.Equal("SELECT a FROM t", q.ToSql());
    }

    [Fact]
    public void CrossJoinRefusesATableThatContainsTheStatement()
    {
        var q = Query();
        var table = new SubqueryTable { Query = q, Alias = new Identifier { Value = "X", Text = "x" } };
        AssertRefusedAtTheCall(q, () => q.CrossJoin(table));
    }

    // ---- row limits and ORDER BY ----

    [Fact]
    public void OffsetAndFetchRefuseAnExpressionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.Offset(Sql.Subquery(q)));
        AssertRefusedAtTheCall(q, () => q.FetchFirst(Sql.Subquery(q)));
        AssertRefusedAtTheCall(q, () => q.FetchFirstPercent(Sql.Subquery(q)));
    }

    [Fact]
    public void OrderByRefusesAnExpressionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.OrderBy(Sql.Subquery(q)));
        AssertRefusedAtTheCall(q, () => q.OrderBy(Sql.Subquery(q), NullsOrdering.First));
        AssertRefusedAtTheCall(q, () => q.OrderByDesc(Sql.Subquery(q)));
        AssertRefusedAtTheCall(q, () => q.OrderByDesc(Sql.Subquery(q), NullsOrdering.Last));
    }

    // ---- select list and GROUP BY ----

    [Fact]
    public void AddColumnRefusesAnExpressionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.AddColumn(Sql.Subquery(q)));
        AssertRefusedAtTheCall(q, () => q.AddColumn(Sql.Subquery(q), "x"));
        AssertRefusedAtTheCall(q, () => q.AddColumn(Sql.Subquery(q), new Identifier { Value = "X", Text = "x" }));
    }

    [Fact]
    public void CanAddColumnReportsAnExpressionThatContainsTheStatement()
    {
        var q = Query();
        AssertCanRefuses(q.CanAddColumn(Sql.Subquery(q), out var plain), plain);
        AssertCanRefuses(q.CanAddColumn(Sql.Subquery(q), "x", out var aliased), aliased);
        AssertCanRefuses(q.CanAddColumn(Sql.Subquery(q), new Identifier { Value = "X", Text = "x" }, out var identifier), identifier);
        Assert.Equal("SELECT a FROM t", q.ToSql());
    }

    [Fact]
    public void GroupByRefusesAnExpressionThatContainsTheStatement()
    {
        var q = Query();
        AssertRefusedAtTheCall(q, () => q.GroupBy(Sql.Subquery(q)));
        AssertCanRefuses(q.CanGroupBy([Sql.Subquery(q)], out var reason), reason);
    }

    // ---- set operations: the other query contains the statement ----

    [Fact]
    public void SetOperationsRefuseAnotherQueryThatContainsTheStatement()
    {
        var q = Query();
        var other = Sql.Select("b").From("u");
        other.Where(Sql.Exists(q));
        AssertRefusedAtTheCall(q, () => q.Union(other));
        AssertRefusedAtTheCall(q, () => q.UnionAll(other));
        AssertRefusedAtTheCall(q, () => q.Intersect(other));
        AssertRefusedAtTheCall(q, () => q.Minus(other));
    }

    [Fact]
    public void SetOperationStillRefusesCombiningAStatementWithItself()
    {
        // The identity refusal comes first, as it always did: it is an ArgumentException, not the cycle refusal.
        var q = Query();
        Assert.Throws<ArgumentException>(() => q.Union(q));
    }
}
