using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// A tree with a required part that is not set is refused with <see cref="InvalidOperationException"/> when it is checked or printed, not
/// with <see cref="NullReferenceException"/>. Each case parses real SQL and clears one part. The refusal is the same from
/// <c>ToSql</c>, <c>Validate</c>, <c>TryToSql</c> and <c>TryValidate</c>.
/// </summary>
public class NullChildTests
{
    private static T First<T>(SqlNode root) where T : SqlNode => root.Descendants().OfType<T>().First();

    private static SqlNode Statement(string sql, Action<SqlNode> mutate)
    {
        var root = SqlParser.ParseStatement(sql);
        mutate(root);
        return root;
    }

    private static SqlNode Expression(string sql, Action<SqlNode> mutate)
    {
        var root = SqlParser.ParseExpression(sql);
        mutate(root);
        return root;
    }

    private static void AssertRefused(Func<SqlNode> build, string message)
    {
        var printed = Assert.Throws<InvalidOperationException>(() => build().ToSql());
        Assert.Equal(message, printed.Message);

        var validated = Assert.Throws<InvalidOperationException>(() => build().Validate());
        Assert.Equal(message, validated.Message);

        Assert.False(build().TryToSql(out _, out string? error));
        Assert.Equal(message, error);

        Assert.False(build().TryValidate(out string? validateError));
        Assert.Equal(message, validateError);
    }

    private const string Entry = " has an empty entry in a list: a part was never set (null).";

    // ---- a required property that is not set ----

    [Fact]
    public void SelectWithoutBodyIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t", r => ((SelectStatement)r).Body = null!), "A SELECT has no query body.");

    [Fact]
    public void SelectItemWithoutExpressionIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t", r => First<ExpressionSelectItem>(r).Expression = null!), "A select item has no expression.");

    [Fact]
    public void WhereWithoutConditionIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t WHERE a = 1", r => First<WhereClause>(r).Condition = null!), "A WHERE clause has no condition.");

    [Fact]
    public void HavingWithoutConditionIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t GROUP BY a HAVING a > 1", r => First<HavingClause>(r).Condition = null!), "A HAVING clause has no condition.");

    [Fact]
    public void OrderByItemWithoutExpressionIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t ORDER BY a", r => First<OrderByItem>(r).Expression = null!), "An ORDER BY item has no expression.");

    [Fact]
    public void GroupByItemWithoutExpressionIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t GROUP BY a", r => First<ExpressionGrouping>(r).Expression = null!), "A GROUP BY item has no expression.");

    [Fact]
    public void JoinWithoutRightTableIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t JOIN u ON t.x = u.x", r => First<JoinTable>(r).Right = null!), "A join has no right table.");

    [Fact]
    public void JoinWithoutLeftTableIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t JOIN u ON t.x = u.x", r => First<JoinTable>(r).Left = null!), "A join has no left table.");

    [Fact]
    public void BinaryExpressionWithoutLeftOperandIsRefused() =>
        AssertRefused(() => Statement("SELECT a + 1 FROM t", r => First<BinaryExpression>(r).Left = null!), "A binary expression has no left operand.");

    [Fact]
    public void BinaryExpressionWithoutRightOperandIsRefused() =>
        AssertRefused(() => Statement("SELECT a + 1 FROM t", r => First<BinaryExpression>(r).Right = null!), "A binary expression has no right operand.");

    [Fact]
    public void UnaryExpressionWithoutOperandIsRefused() =>
        AssertRefused(() => Statement("SELECT -a FROM t", r => First<UnaryExpression>(r).Operand = null!), "A unary expression has no operand.");

    [Fact]
    public void SetOperationWithoutRightQueryIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t UNION SELECT b FROM u", r => First<SetOperation>(r).Right = null!), "A set operation has no right query.");

    [Fact]
    public void SetOperationWithoutLeftQueryIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t UNION SELECT b FROM u", r => First<SetOperation>(r).Left = null!), "A set operation has no left query.");

    [Fact]
    public void ParenthesizedQueryWithoutQueryIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t UNION (SELECT b FROM u)", r => First<ParenthesizedQuery>(r).Query = null!), "A parenthesized query has no query.");

    [Fact]
    public void SubqueryExpressionWithoutQueryIsRefused() =>
        AssertRefused(() => Statement("SELECT (SELECT 1 FROM d) FROM t", r => First<SubqueryExpression>(r).Query = null!), "A subquery has no query.");

    [Fact]
    public void FromSubqueryWithoutQueryIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM (SELECT b FROM u) s", r => First<SubqueryTable>(r).Query = null!), "A FROM subquery has no query.");

    [Fact]
    public void WithItemWithoutQueryIsRefused() =>
        AssertRefused(() => Statement("WITH c AS (SELECT a FROM t) SELECT a FROM c", r => First<CommonTableExpression>(r).Query = null!), "A WITH item has no query.");

    [Fact]
    public void FunctionArgumentWithoutValueIsRefused() =>
        AssertRefused(() => Statement("SELECT f(a) FROM t", r => First<Argument>(r).Value = null!), "A function argument has no value.");

    [Fact]
    public void SetItemWithoutValueIsRefused() =>
        AssertRefused(() => Statement("UPDATE t SET a = 1", r => First<SetItem>(r).Value = null!), "A SET item has no value.");

    [Fact]
    public void UpdateWithoutTargetIsRefused() =>
        AssertRefused(() => Statement("UPDATE t SET a = 1", r => First<UpdateStatement>(r).Target = null!), "UPDATE has no target table.");

    [Fact]
    public void DeleteWithoutTargetIsRefused() =>
        AssertRefused(() => Statement("DELETE FROM t WHERE a = 1", r => First<DeleteStatement>(r).Target = null!), "DELETE has no target table.");

    [Fact]
    public void InsertWithoutTargetIsRefused() =>
        AssertRefused(() => Statement("INSERT INTO t (a) VALUES (1)", r => First<InsertStatement>(r).Target = null!), "INSERT has no target table.");

    [Fact]
    public void WhenClauseWithoutConditionIsRefused() =>
        AssertRefused(() => Statement("SELECT CASE WHEN a = 1 THEN 2 END FROM t", r => First<WhenClause>(r).When = null!), "A WHEN clause has no condition.");

    [Fact]
    public void WhenClauseWithoutResultIsRefused() =>
        AssertRefused(() => Statement("SELECT CASE WHEN a = 1 THEN 2 END FROM t", r => First<WhenClause>(r).Then = null!), "A WHEN clause has no result.");

    [Fact]
    public void BetweenWithoutLowerBoundIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t WHERE a BETWEEN 1 AND 2", r => First<BetweenExpression>(r).Low = null!), "BETWEEN has no lower bound.");

    [Fact]
    public void InWithoutValueIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t WHERE a IN (1, 2)", r => First<InExpression>(r).Value = null!), "IN has no value to test.");

    [Fact]
    public void CastWithoutValueIsRefused() =>
        AssertRefused(() => Statement("SELECT CAST(a AS NUMBER) FROM t", r => First<CastExpression>(r).Value = null!), "CAST has no value.");

    [Fact]
    public void ParenthesizedExpressionWithoutInnerIsRefused() =>
        AssertRefused(() => Statement("SELECT (a) FROM t", r => First<ParenthesizedExpression>(r).Inner = null!), "A parenthesized expression has no inner expression.");

    [Fact]
    public void ParenthesizedTableWithoutInnerIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM (t)", r => First<ParenthesizedTable>(r).Inner = null!), "A parenthesized table has no inner table.");

    [Fact]
    public void ReturningItemWithoutExpressionIsRefused() =>
        AssertRefused(() => Statement("INSERT INTO t (a) VALUES (1) RETURNING a INTO :x", r => First<ReturningItem>(r).Expression = null!), "A RETURNING item has no expression.");

    [Fact]
    public void ExpressionRootWithoutOperandIsRefused() =>
        AssertRefused(() => Expression("a + 1", r => ((BinaryExpression)r).Left = null!), "A binary expression has no left operand.");

    // ---- a null entry in a list ----

    [Fact]
    public void NullTableNameEntryIsRefused() =>
        AssertRefused(() => Statement("SELECT * FROM t", r => First<NamedTable>(r).Name[0] = null!), "A NamedTable" + Entry);

    [Fact]
    public void NullColumnNamePartIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t", r => First<ColumnReference>(r).Parts[0] = null!), "A ColumnReference" + Entry);

    [Fact]
    public void NullSelectItemIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t", r => ((QuerySpecification)((SelectStatement)r).Body).SelectList.Add(null!)), "A QuerySpecification" + Entry);

    [Fact]
    public void NullFromItemIsRefused() =>
        AssertRefused(() => Statement("SELECT a FROM t", r => First<FromClause>(r).Tables[0] = null!), "A FromClause" + Entry);

    [Fact]
    public void NullInsertValueIsRefused() =>
        AssertRefused(() => Statement("INSERT INTO t (a) VALUES (1)", r => First<RowValue>(r).Values[0] = null!), "A RowValue" + Entry);

    // ---- existing refusals keep their messages, and a missing part is reported only when nothing else is ----

    [Fact]
    public void ExistingForUpdateRefusalIsReportedBeforeAMissingPart()
    {
        // The FOR UPDATE rule is checked before the missing expression is looked at, so its message is unchanged.
        AssertRefused(
            () =>
            {
                var select = Sql.Select("a").From("t").ForUpdate();
                var query = (QuerySpecification)select.Body;
                query.GroupBy = new GroupByClause();
                query.GroupBy.Items.Add(new ExpressionGrouping { Expression = null! });
                return select;
            },
            "FOR UPDATE cannot be used with GROUP BY (ORA-01786).");
    }

    [Fact]
    public void CrashInsideAnExistingCheckIsReportedAsTheMissingPart()
    {
        // FOR UPDATE's check reads the parenthesized query's query, which is not set, and would crash. The missing part is reported.
        AssertRefused(
            () =>
            {
                var select = Sql.Select("a").From("t").ForUpdate();
                select.Body = new ParenthesizedQuery { Query = null! };
                return select;
            },
            "A parenthesized query has no query.");
    }
}
