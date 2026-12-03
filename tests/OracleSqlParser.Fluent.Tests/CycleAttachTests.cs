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

    // ---- a plain set operation shares the other query's body ----

    [Fact]
    public void ConditionThatReachesASharedBodyIsRefused()
    {
        // t.Union(s) puts s's query block inside t without s itself, so a condition on t that reaches the block is a cycle on s.
        var s = Query();
        var t = Sql.Select("a").From("u");
        t.Union(s);
        AssertRefusedAtTheCall(s, () => s.Where(Sql.Exists(t)));
        AssertRefusedAtTheCall(s, () => s.AndWhere(Sql.Exists(t)));
        AssertRefusedAtTheCall(s, () => s.Join("v", Sql.Exists(t)));
    }

    [Fact]
    public void SharedConditionBetweenUnrelatedStatementsIsAccepted()
    {
        var condition = Sql.Col("a").Eq(Sql.Lit(1));
        var one = Query().Where(condition);
        var two = Sql.Select("b").From("u").Where(condition);
        Assert.Equal("SELECT a FROM t WHERE a = 1", one.ToSql());
        Assert.Equal("SELECT b FROM u WHERE a = 1", two.ToSql());
    }

    [Fact]
    public void SharedQueryBetweenUnrelatedStatementsIsAccepted()
    {
        var inner = Query();
        var one = Sql.Select("b").From("u").Where(Sql.Exists(inner));
        var two = Sql.Select("c").From("v").Where(Sql.Exists(inner));
        Assert.Equal("SELECT b FROM u WHERE EXISTS (SELECT a FROM t)", one.ToSql());
        Assert.Equal("SELECT c FROM v WHERE EXISTS (SELECT a FROM t)", two.ToSql());
    }

    // ---- DML: a node that contains a cycle is refused by the DML builders too ----

    /// <summary>A statement whose WHERE clause contains the statement, built by setting the clause directly (the builders refuse it).</summary>
    private static SelectStatement CyclicQuery()
    {
        var q = Query();
        ((QuerySpecification)q.Body).Where = new WhereClause { Condition = Sql.Exists(q) };
        return q;
    }

    [Fact]
    public void UpdateWhereRefusesACyclicCondition()
    {
        var cyclic = CyclicQuery();
        var ex = Assert.Throws<InvalidOperationException>(() => Sql.Update("t").Where(Sql.Exists(cyclic)));
        Assert.Contains("contains itself", ex.Message);
    }

    [Fact]
    public void InsertValuesRefuseACyclicSubquery()
    {
        var cyclic = CyclicQuery();
        var ex = Assert.Throws<InvalidOperationException>(() => Sql.InsertInto("t").Values(Sql.Subquery(cyclic)));
        Assert.Contains("contains itself", ex.Message);
    }

    [Fact]
    public void MergeUsingRefusesACyclicQuery()
    {
        var cyclic = CyclicQuery();
        var ex = Assert.Throws<InvalidOperationException>(() => Sql.MergeInto("t").Using(cyclic, "s"));
        Assert.Contains("contains itself", ex.Message);
    }

    // ---- a shared body is a cycle only where the node goes inside that body ----

    /// <summary>The query <c>t</c> after <c>t.Union(s)</c>: its set operation shares the body of <c>s</c> without <c>s</c> itself.</summary>
    private static SelectStatement SharingBodyOf(SelectStatement s)
    {
        var t = Sql.Select("b").From("u");
        t.Union(s);
        return t;
    }

    [Fact]
    public void SetOperationOverASharedBodyIsAccepted()
    {
        // The set operation is a new node over the old body and the other query's body, so the sharing makes no cycle.
        var s = Sql.Select("a").From("t");
        var other = Sql.Select("c").From("v").Where(Sql.Exists(SharingBodyOf(s)));
        s.Union(other);
        Assert.Equal("SELECT a FROM t UNION SELECT c FROM v WHERE EXISTS (SELECT b FROM u UNION SELECT a FROM t)", s.ToSql());
    }

    [Fact]
    public void OrderByOverASharedBodyIsAccepted()
    {
        // ORDER BY belongs to the statement, not to its query block, so a subquery that reaches the block makes no cycle.
        var s = Sql.Select("a").From("t");
        s.OrderBy(Sql.Subquery(Sql.Select("b").From(SharingBodyOf(s), "x")));
        Assert.Equal("SELECT a FROM t ORDER BY (SELECT b FROM (SELECT b FROM u UNION SELECT a FROM t) x)", s.ToSql());
    }
}
