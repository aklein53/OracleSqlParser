using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// A PL/SQL label on the query a set operation takes is refused, since a set operation prints only the query body and would drop it. The
/// builders that keep the whole query (the subqueries, EXISTS, IN and the CTE and derived-table sources) are checked to keep it as given.
/// </summary>
public class DroppedLabelTests
{
    private static SelectStatement Labelled()
    {
        var query = Sql.Select("b").From("u");
        query.Labels.Add(new Identifier { Value = "lbl", Quoted = false });
        return query;
    }

    [Fact]
    public void Union_refuses_a_labelled_other_and_leaves_the_statement_unchanged()
    {
        var statement = Sql.Select("a").From("t");
        var before = statement.ToSql();
        var error = Assert.Throws<InvalidOperationException>(() => statement.Union(Labelled()));
        Assert.Contains("Union cannot take a query with a PL/SQL label (<<lbl>>)", error.Message);
        Assert.Equal(before, statement.ToSql());
    }

    [Fact]
    public void UnionAll_Intersect_and_Minus_refuse_a_labelled_other()
    {
        Assert.Contains("UnionAll cannot take a query with a PL/SQL label", Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").UnionAll(Labelled())).Message);
        Assert.Contains("Intersect cannot take a query with a PL/SQL label", Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Intersect(Labelled())).Message);
        Assert.Contains("Minus cannot take a query with a PL/SQL label", Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Minus(Labelled())).Message);
    }

    [Fact]
    public void A_labelled_other_with_order_by_is_kept_in_parentheses_and_the_print_refuses_it()
    {
        // The parenthesized operand is not a silent drop: the label is not printed, so the print's read-back check refuses the statement.
        var other = Labelled().OrderBy("b");
        var union = Sql.Select("a").From("t").Union(other);
        Assert.Throws<InvalidOperationException>(() => union.ToSql());
    }

    [Fact]
    public void Set_operations_accept_a_plain_other()
    {
        var union = Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));
        Assert.Contains("UNION", union.ToSql());
    }

    [Fact]
    public void The_builders_that_keep_the_whole_query_keep_its_label()
    {
        var query = Labelled();
        Assert.Same(query, ((SubqueryExpression)Sql.Subquery(query)).Query);
        Assert.Same(query, ((ExistsExpression)Sql.Exists(query)).Query);
        Assert.Same(query, ((InExpression)Sql.Col("a").In(query)).Query);
        Assert.Same(query, Sql.Select("a").From("t").With("c", query).With!.Ctes[0].Query);
        var from = Sql.Select("a").From("t").From(query, "d");
        Assert.Same(query, ((SubqueryTable)((QuerySpecification)from.Body).From!.Tables[^1]).Query);
    }
}
