using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// FOR BROWSE in a nested query. SQL Server rejects it in a subquery, a derived table, a CTE and on a set-operation side, so every builder that makes
/// a query nested refuses it at the call. FOR XML and FOR JSON are legal in a subquery and are not refused. The builders have no FOR clause of their
/// own, so a FOR BROWSE is put on a query by hand here, or read from SQL with ScriptDom.
/// </summary>
public class ForBrowseTests
{
    /// <summary>A query with a FOR BROWSE on its body. The builders never set one, so it is set directly.</summary>
    private static SelectStatement Browse()
    {
        var query = Sql.Select("a").From("t");
        ((QuerySpecification)query.QueryExpression!).ForClause = new BrowseForClause();
        return query;
    }

    /// <summary>A statement parsed from SQL, so a FOR clause is read as SQL Server writes it.</summary>
    private static SelectStatement Parse(string sql)
    {
        var script = new TSql170Parser(true).Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);
        return (SelectStatement)((TSqlScript)script).Batches[0].Statements[0];
    }

    /// <summary>Asserts a nested use is refused with the derived-table message, which names FOR BROWSE and the server's Msg 176.</summary>
    private static void AssertRefusedAsNested(Action call)
    {
        var thrown = Assert.Throws<InvalidOperationException>(call);
        Assert.Contains("FOR BROWSE", thrown.Message);
        Assert.Contains("Msg 176", thrown.Message);
    }

    // ---- subqueries: the parameter is the query, so the argument error names it ----

    [Fact]
    public void SubqueryWithForBrowseIsRefusedWithTheParameterName()
    {
        var thrown = Assert.Throws<ArgumentException>(() => Sql.Subquery(Browse()));
        Assert.Equal("query", thrown.ParamName);
        Assert.Contains("FOR BROWSE", thrown.Message);
        Assert.Contains("Msg 176", thrown.Message);
    }

    [Fact]
    public void ExistsInAndNotInRefuseForBrowse()
    {
        var value = Sql.Col("x");
        Assert.Equal("query", Assert.Throws<ArgumentException>(() => Sql.Exists(Browse())).ParamName);
        Assert.Equal("query", Assert.Throws<ArgumentException>(() => value.In(Browse())).ParamName);
        Assert.Equal("query", Assert.Throws<ArgumentException>(() => value.NotIn(Browse())).ParamName);
    }

    [Fact]
    public void ForBrowseOnTheStatementItselfStillPrints()
    {
        // A FOR BROWSE statement is legal on its own. Only a nested use is refused.
        Assert.Matches(@"FOR\s+BROWSE", Browse().ToSql());
    }

    // ---- derived tables and CTEs: AsDerivedTable, From(subquery, alias) and With, with their Can* predicates ----

    [Fact]
    public void AsDerivedTableRefusesForBrowseInBothOverloads()
    {
        var query = Browse();
        AssertRefusedAsNested(() => query.AsDerivedTable("d"));
        AssertRefusedAsNested(() => query.AsDerivedTable(Sql.Id("d")));
        Assert.False(query.CanAsDerivedTable("d", out var reason));
        Assert.Contains("Msg 176", reason);
        Assert.False(query.CanAsDerivedTable(Sql.Id("d"), out _));
    }

    [Fact]
    public void FromSubqueryRefusesForBrowseAndCanFromReportsIt()
    {
        var outer = Sql.Select("d.a").From("v");
        AssertRefusedAsNested(() => outer.From(Browse(), "d"));
        Assert.False(outer.CanFrom(Browse(), "d", out var reason));
        Assert.Contains("FOR BROWSE", reason);
        Assert.DoesNotContain("BROWSE", outer.ToSql());
    }

    [Fact]
    public void WithRefusesForBrowseAndCanWithReportsIt()
    {
        var outer = Sql.Select("c.a").From("c");
        AssertRefusedAsNested(() => outer.With("c", Browse()));
        Assert.False(outer.CanWith("c", Browse(), out var reason));
        Assert.Contains("FOR BROWSE", reason);
        Assert.DoesNotContain("WITH", outer.ToSql());
    }

    // ---- set operations: neither side may carry FOR BROWSE ----

    [Fact]
    public void UnionRightSideWithForBrowseIsRefusedForEveryOperator()
    {
        var left = Sql.Select("a").From("t");
        var thrown = Assert.Throws<InvalidOperationException>(() => left.Union(Browse()));
        Assert.Contains("right side with FOR BROWSE", thrown.Message);
        Assert.Contains("Msg 198", thrown.Message);
        Assert.Throws<InvalidOperationException>(() => left.UnionAll(Browse()));
        Assert.Throws<InvalidOperationException>(() => left.Intersect(Browse()));
        Assert.Throws<InvalidOperationException>(() => left.Except(Browse()));
        // The refused statement is left as it was.
        Assert.DoesNotContain("UNION", left.ToSql());
    }

    [Fact]
    public void UnionLeftSideWithForBrowseIsRefused()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Browse().Union(Sql.Select("b").From("u")));
        Assert.Contains("left side with FOR BROWSE", thrown.Message);
        Assert.Contains("Msg 156", thrown.Message);
    }

    [Fact]
    public void SetOperationWhoseBodyHasForBrowseIsRefusedAsARightSide()
    {
        var other = Sql.Select("b").From("u").Union(Sql.Select("c").From("v"));
        ((BinaryQueryExpression)other.QueryExpression!).ForClause = new BrowseForClause();
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Union(other));
    }

    // ---- FOR XML and FOR JSON are legal in a subquery, and still print ----

    [Fact]
    public void ForXmlInASubqueryStillPrints()
    {
        var inSql = Sql.Select("id").From("dbo.T").Where(Sql.Col("id").In(Parse("SELECT id FROM dbo.U FOR XML PATH('')"))).ToSql();
        Assert.Matches(@"FOR\s+XML\s+PATH", inSql);
        var scalarSql = Sql.Select(Sql.Subquery(Parse("SELECT id FROM dbo.U FOR XML PATH('')")).As("s")).ToSql();
        Assert.Matches(@"FOR\s+XML\s+PATH", scalarSql);
        var existsSql = Sql.Select("id").From("dbo.T").Where(Sql.Exists(Parse("SELECT id FROM dbo.U FOR XML PATH('')"))).ToSql();
        Assert.Matches(@"FOR\s+XML\s+PATH", existsSql);
    }

    [Fact]
    public void ForJsonInASubqueryStillPrints()
    {
        var sql = Sql.Select(Sql.Subquery(Parse("SELECT id FROM dbo.U FOR JSON PATH")).As("s")).ToSql();
        Assert.Matches(@"FOR\s+JSON\s+PATH", sql);
    }
}
