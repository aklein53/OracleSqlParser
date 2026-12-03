using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// A caller's fragment that contains the statement it is attached to is refused at the call, not when the statement is printed. Each builder that
/// attaches a condition, expression, query or table reference to a statement is covered here: the method throws the cycle message and leaves the
/// statement as it was, and the <c>Can*</c> predicate of the method reports the same message. Each refusal is made by a fragment that reaches the
/// receiver's query, such as <c>s.Where(Sql.Exists(s))</c>.
/// </summary>
public class AttachCycleTests
{
    private const string ContainsItself =
        "The tree contains itself: a query or expression is inside its own tree, so it has no finite printed form. Build the inner query separately.";

    /// <summary>Asserts the call throws the cycle refusal, and the receiver prints as it did before the call.</summary>
    private static void AssertRefusedAtTheCall(SelectStatement receiver, Action call)
    {
        var before = receiver.ToSql();
        var thrown = Assert.Throws<InvalidOperationException>(call);
        Assert.Equal(ContainsItself, thrown.Message);
        Assert.Equal(before, receiver.ToSql());
    }

    /// <summary>A Can* predicate with its arguments filled in.</summary>
    private delegate bool CanCall(out string? reason);

    /// <summary>Asserts the predicate reports the cycle refusal, and the receiver prints as it did before the call.</summary>
    private static void AssertPredicateRefuses(SelectStatement receiver, CanCall can)
    {
        var before = receiver.ToSql();
        Assert.False(can(out var reason));
        Assert.Equal(ContainsItself, reason);
        Assert.Equal(before, receiver.ToSql());
    }

    /// <summary>A plain query with a WHERE, for the methods that need one to be replaced or extended.</summary>
    private static SelectStatement WithWhere() => Sql.Select("a").From("t").Where(Sql.Col("a").Eq(Sql.Lit(1)));

    /// <summary>A subquery over the receiver's query body, which the builder accepts. The subquery has no check of its own for the receiver.</summary>
    private static ScalarExpression Over(SelectStatement receiver) => new ScalarSubquery { QueryExpression = receiver.QueryExpression };

    // ---- conditions: WHERE and HAVING ----

    [Fact]
    public void WhereRefusesAConditionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.Where(Sql.Exists(s)));
    }

    [Fact]
    public void AndWhereAndOrWhereRefuseAConditionThatContainsTheStatement()
    {
        var s = WithWhere();
        AssertRefusedAtTheCall(s, () => s.AndWhere(Sql.Exists(s)));
        AssertRefusedAtTheCall(s, () => s.OrWhere(Sql.Exists(s)));
    }

    [Fact]
    public void HavingAndAndHavingAndOrHavingRefuseAConditionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.Having(Sql.Exists(s)));
        AssertRefusedAtTheCall(s, () => s.AndHaving(Sql.Exists(s)));
        AssertRefusedAtTheCall(s, () => s.OrHaving(Sql.Exists(s)));
    }

    // ---- select list ----

    [Fact]
    public void AddColumnRefusesAnExpressionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        var expression = Over(s);
        AssertRefusedAtTheCall(s, () => s.AddColumn(expression));
        AssertRefusedAtTheCall(s, () => s.AddColumn(expression, "x"));
        AssertRefusedAtTheCall(s, () => s.AddColumn(expression, Sql.Id("x")));

        AssertPredicateRefuses(s, (out string? r) => s.CanAddColumn(expression, out r));
        AssertPredicateRefuses(s, (out string? r) => s.CanAddColumn(expression, "x", out r));
        AssertPredicateRefuses(s, (out string? r) => s.CanAddColumn(expression, Sql.Id("x"), out r));
    }

    // ---- GROUP BY, ORDER BY and the row limits ----

    [Fact]
    public void GroupByRefusesAnExpressionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        var expression = Over(s);
        AssertRefusedAtTheCall(s, () => s.GroupBy(expression));
        AssertPredicateRefuses(s, (out string? r) => s.CanGroupBy(new[] { expression }, out r));
    }

    [Fact]
    public void OrderByAndOrderByDescRefuseAnExpressionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.OrderBy(Over(s)));
        AssertRefusedAtTheCall(s, () => s.OrderByDesc(Over(s)));
    }

    [Fact]
    public void TopAndTopPercentRefuseAnExpressionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.Top(Over(s)));
        AssertRefusedAtTheCall(s, () => s.TopPercent(Over(s)));
    }

    [Fact]
    public void OffsetAndFetchFirstRefuseAnExpressionThatContainsTheStatement()
    {
        // The statement has ORDER BY, which a subquery over it would refuse, so the expression is built by hand.
        var s = Sql.Select("a").From("t").OrderBy("a");
        AssertRefusedAtTheCall(s, () => s.Offset(Over(s)));
        var paged = Sql.Select("a").From("t").OrderBy("a").Offset(0);
        AssertRefusedAtTheCall(paged, () => paged.FetchFirst(Over(paged)));
    }

    // ---- joins: the table reference and the condition ----

    private static BooleanExpression ConditionOver(SelectStatement receiver) => Sql.Exists(receiver);

    [Fact]
    public void JoinsWithATableReferenceRefuseAConditionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.Join(Sql.Table("dbo.U"), ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.LeftJoin(Sql.Table("dbo.U"), ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.RightJoin(Sql.Table("dbo.U"), ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.FullJoin(Sql.Table("dbo.U"), ConditionOver(s)));
        AssertPredicateRefuses(s, (out string? r) => s.CanLeftJoin(Sql.Table("dbo.U"), ConditionOver(s), out r));
    }

    [Fact]
    public void JoinsWithANameRefuseAConditionThatContainsTheStatement()
    {
        var s = Sql.Select("a").From("t");
        AssertRefusedAtTheCall(s, () => s.Join("dbo.U", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.Join("dbo.U", "u", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.LeftJoin("dbo.U", "u", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.RightJoin("dbo.U", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.RightJoin("dbo.U", "u", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.FullJoin("dbo.U", ConditionOver(s)));
        AssertRefusedAtTheCall(s, () => s.FullJoin("dbo.U", "u", ConditionOver(s)));
        AssertPredicateRefuses(s, (out string? r) => s.CanLeftJoin("dbo.U", ConditionOver(s), out r));
        AssertPredicateRefuses(s, (out string? r) => s.CanLeftJoin("dbo.U", "u", ConditionOver(s), out r));
    }

    [Fact]
    public void JoinWithATableReferenceHoldingTheStatementIsRefusedWithAValidCondition()
    {
        // The table holds the statement's query block, and the condition is fine. The table alone is refused.
        var s = Sql.Select("a").From("t");
        var table = new QueryDerivedTable { QueryExpression = s.QueryExpression, Alias = Sql.Id("d") };
        AssertRefusedAtTheCall(s, () => s.Join(table, Sql.Col("a").Eq(Sql.Lit(1))));
    }

    // ---- set operations: a shared body is not a cycle, a cycle inside the other query is ----

    [Fact]
    public void SetOperationsAcceptTheStatementItself()
    {
        // The set operation is a new node over both sides, so the shared body makes no cycle. SQL Server accepts the SQL.
        var s = Sql.Select("a").From("t");
        Assert.Equal("SELECT a FROM t UNION SELECT a FROM t", OneLine(s.Union(s).ToSql()));
    }

    [Fact]
    public void SetOperationsAcceptAnOtherQueryOverTheStatement()
    {
        var s = Sql.Select("a").From("t");
        var other = Sql.Select("b").From("u").Where(Sql.Exists(s));
        Assert.Equal("SELECT a FROM t UNION SELECT b FROM u WHERE EXISTS (SELECT a FROM t)", OneLine(s.Union(other).ToSql()));
    }

    private static string OneLine(string sql) => System.Text.RegularExpressions.Regex.Replace(sql, @"\s+", " ");

    [Fact]
    public void SetOperationsRefuseAnOtherQueryThatContainsItself()
    {
        var other = Sql.Select("b").From("u");
        ((QuerySpecification)other.QueryExpression).WhereClause = new WhereClause { SearchCondition = Sql.Exists(other) };
        foreach (var call in new Func<SelectStatement, SelectStatement>[] { s => s.Union(other), s => s.UnionAll(other), s => s.Intersect(other), s => s.Except(other) })
        {
            var s = Sql.Select("a").From("t");
            AssertRefusedAtTheCall(s, () => call(s));
        }
    }

    [Fact]
    public void AnUnrelatedFragmentIsStillAccepted()
    {
        // The refusal is for a fragment that reaches the receiver, so the same builders still take ones that do not.
        var s = Sql.Select("a").From("t");
        var unrelated = Sql.Select("b").From("u");
        s.Where(Sql.Exists(unrelated));
        s.AddColumn(Sql.Subquery(unrelated), "x");
        s.Join(Sql.Table("dbo.V"), Sql.Exists(unrelated));
        s.Union(Sql.Select("c").From("v"));
        Assert.Contains("UNION", s.ToSql());
    }
}
