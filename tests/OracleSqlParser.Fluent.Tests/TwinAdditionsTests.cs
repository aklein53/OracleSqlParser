using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// <c>RemoveOrderBy</c> and <c>AsDerivedTable</c>, the two members shared with SQLScriptDOM.Fluent. <c>AsDerivedTable</c> is checked
/// against <c>From(subquery, alias)</c>, and a lone table reference is checked against the statement that reads it.
/// </summary>
public class TwinAdditionsTests
{
    // ---- RemoveOrderBy ----

    [Fact]
    public void RemoveOrderByDropsTheOrderingAndReturnsTheSameStatement()
    {
        var q = Sql.Select("a").From("t").OrderBy("a");
        Assert.Same(q, q.RemoveOrderBy());
        RoundTrip.AssertStatement(q, "SELECT a FROM t");
    }

    [Fact]
    public void RemoveOrderByWithNoOrderByDoesNothing() =>
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Where(Sql.Col("a").Gt(Sql.Lit(1))).RemoveOrderBy(), "SELECT a FROM t WHERE a > 1");

    [Fact]
    public void RemoveOrderByKeepsTheOrderingInsideAParenthesizedBody()
    {
        // The outer ORDER BY belongs to the statement and is removed. The one inside the parentheses belongs to the inner query.
        var parsed = (SelectStatement)SqlParser.ParseStatement("(SELECT a FROM t ORDER BY a) ORDER BY b");
        RoundTrip.AssertStatement(parsed.RemoveOrderBy(), "(SELECT a FROM t ORDER BY a)");
    }

    [Fact]
    public void RemoveOrderByRefusesOffsetAndLeavesTheStatementUnchanged()
    {
        var q = Sql.Select("a").From("t").OrderBy("a").Offset(1);
        var ex = Assert.Throws<InvalidOperationException>(() => q.RemoveOrderBy());
        Assert.Contains("OFFSET", ex.Message);
        Assert.NotNull(q.OrderBy);
        Assert.Equal("SELECT a FROM t ORDER BY a OFFSET 1 ROWS", q.ToSql());
    }

    [Fact]
    public void RemoveOrderByRefusesFetchAndLeavesTheStatementUnchanged()
    {
        var q = Sql.Select("a").From("t").OrderBy("a").FetchFirst(2);
        Assert.Throws<InvalidOperationException>(() => q.RemoveOrderBy());
        Assert.NotNull(q.OrderBy);
        Assert.Equal("SELECT a FROM t ORDER BY a FETCH FIRST 2 ROWS ONLY", q.ToSql());
    }

    [Fact]
    public void RemoveOrderByRefusesPercentAndWithTiesFetch()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").FetchFirstPercent(10m).RemoveOrderBy());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").OrderBy("a").FetchFirst(1).WithTies().RemoveOrderBy());
    }

    [Fact]
    public void RemoveOrderByRefusesARowLimitEvenWithoutOrderBy() =>
        Assert.Throws<InvalidOperationException>(() => Sql.Select("a").From("t").Offset(1).RemoveOrderBy());

    [Fact]
    public void RemoveOrderByRefusesAParsedRowLimit()
    {
        var parsed = (SelectStatement)SqlParser.ParseStatement("SELECT a FROM t ORDER BY a FETCH FIRST 1 ROWS ONLY");
        Assert.Throws<InvalidOperationException>(() => parsed.RemoveOrderBy());
        Assert.NotNull(parsed.OrderBy);
    }

    // ---- AsDerivedTable ----

    [Fact]
    public void AsDerivedTablePrintsTheSubqueryAndRoundTripsInAFromClause()
    {
        var table = Sql.Select("a").From("t").AsDerivedTable("s");
        Assert.Equal("(SELECT a FROM t) s", table.ToSql());
        RoundTrip.AssertStatement(Sql.Select("*").From(table), "SELECT * FROM (SELECT a FROM t) s");
    }

    [Fact]
    public void AsDerivedTableBuildsTheSameTreeAsFromSubquery()
    {
        var viaFrom = Sql.Select("*").From(Sql.Select("a").From("t"), "s");
        var viaDerived = Sql.Select("*").From(Sql.Select("a").From("t").AsDerivedTable("s"));
        Assert.True(SqlNodeComparer.StructurallyEqual(viaFrom, viaDerived));
    }

    [Fact]
    public void AsDerivedTableCopiesTheQuery()
    {
        var q = Sql.Select("a").From("t");
        var table = q.AsDerivedTable("s");
        Assert.NotSame(q, table.Query);

        // Later edits to the query do not show in the derived table.
        q.Where(Sql.Col("a").Eq(Sql.Lit(1)));
        Assert.Equal("(SELECT a FROM t) s", table.ToSql());
        Assert.Equal("(SELECT a FROM t WHERE a = 1) s", q.AsDerivedTable("s").ToSql());
    }

    [Fact]
    public void AsDerivedTableWithAnIdentifierAliasKeepsItsQuoting()
    {
        var q = Sql.Select("a").From("t");
        Assert.Equal("(SELECT a FROM t) \"Mixed\"", q.AsDerivedTable(new Identifier { Value = "Mixed", Quoted = true }).ToSql());
        Assert.Equal("(SELECT a FROM t) s", q.AsDerivedTable(new Identifier { Value = "S", Text = "s" }).ToSql());
        RoundTrip.AssertStatement(
            Sql.Select("*").From(q.AsDerivedTable(new Identifier { Value = "Mixed", Quoted = true })),
            "SELECT * FROM (SELECT a FROM t) \"Mixed\"");
    }

    [Fact]
    public void AsDerivedTableAcceptsAQueryWithWith()
    {
        // From(subquery, alias) accepts this query, so AsDerivedTable does too: the same tree, printed and read back.
        var q = (SelectStatement)SqlParser.ParseStatement("WITH x AS (SELECT 1 a FROM dual) SELECT a FROM x");
        var table = q.AsDerivedTable("d");
        RoundTrip.AssertStatement(
            Sql.Select("*").From(table),
            "SELECT * FROM (WITH x AS (SELECT 1 AS a FROM dual) SELECT a FROM x) d");
        Assert.True(SqlNodeComparer.StructurallyEqual(Sql.Select("*").From(q, "d"), Sql.Select("*").From(table)));
    }

    [Fact]
    public void AsDerivedTableCopiesAnIdentifierAlias()
    {
        var alias = new Identifier { Value = "S" };
        var table = Sql.Select("a").From("t").AsDerivedTable(alias);
        Assert.NotSame(alias, table.Alias);
    }

    [Theory]
    [InlineData("s")]
    [InlineData("LEVEL")]
    [InlineData("\"LEVEL\"")]
    [InlineData("EXCEPT")]
    [InlineData("ROWNUM")]
    [InlineData("a.b")]
    [InlineData("")]
    [InlineData("\"a\"\"b\"")]
    [InlineData("JOIN")]
    public void AliasIsCheckedLikeTheFromSubqueryAlias(string alias)
    {
        var q = Sql.Select("a").From("t");
        Assert.Equal(Outcome(() => Sql.Select("*").From(q, alias)), Outcome(() => q.AsDerivedTable(alias)));
    }

    [Theory]
    [InlineData("LEVEL")]
    [InlineData("EXCEPT")]
    public void UnquotedReservedIdentifierAliasIsRefused(string value) =>
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").AsDerivedTable(new Identifier { Value = value }));

    [Fact]
    public void EmptyIdentifierAliasIsRefused() =>
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").AsDerivedTable(new Identifier { Value = "", Quoted = true }));

    [Fact]
    public void NullAliasesThrowNamingAlias()
    {
        var q = Sql.Select("a").From("t");
        Assert.Equal("alias", Assert.Throws<ArgumentNullException>(() => q.AsDerivedTable((string)null!)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentNullException>(() => q.AsDerivedTable((Identifier)null!)).ParamName);
    }

    [Fact]
    public void NullQueryThrowsNamingStatement()
    {
        SelectStatement? none = null;
        Assert.Equal("statement", Assert.Throws<ArgumentNullException>(() => none!.AsDerivedTable("s")).ParamName);
        Assert.Equal("statement", Assert.Throws<ArgumentNullException>(() => none!.AsDerivedTable(new Identifier { Value = "S" })).ParamName);
    }

    [Fact]
    public void QueryWithWithIsCopiedAndUnchanged()
    {
        var q = Sql.Select("*").From("x").With("x", Sql.Select("a").From("t"));
        Assert.Equal("(WITH x AS (SELECT a FROM t) SELECT * FROM x) s", q.AsDerivedTable("s").ToSql());
        Assert.Equal("(WITH x AS (SELECT a FROM t) SELECT * FROM x) S", q.AsDerivedTable(new Identifier { Value = "S" }).ToSql());
        Assert.Equal("WITH x AS (SELECT a FROM t) SELECT * FROM x", q.ToSql());
    }

    [Fact]
    public void LoneTableReferenceIsCheckedInsideSelectStar()
    {
        // The reference prints as "t LEVEL", which SELECT * FROM t LEVEL does not read back as an alias. Nothing in the tree
        // is missing, so only the reparse inside SELECT * FROM catches it.
        var bad = new NamedTable { Name = [new Identifier { Value = "T" }], Alias = new Identifier { Value = "LEVEL" } };
        Assert.Throws<InvalidOperationException>(() => bad.ToSql());
        Assert.Throws<InvalidOperationException>(() => bad.Validate());
    }

    [Fact]
    public void LoneTableReferencePrintsItsOwnText()
    {
        Assert.Equal("t", Sql.Table("t").ToSql());
        Assert.Equal("t x", Sql.Table("t", "x").ToSql());
        Assert.Equal("(SELECT a FROM t) s", Sql.Select("a").From("t").AsDerivedTable("s").Validate().ToSql());
    }

    [Fact]
    public void DerivedTableRefusesForUpdateAndLeavesTheQueryUnchanged()
    {
        var q = Sql.Select("a").From("t").ForUpdate();
        Assert.Throws<InvalidOperationException>(() => q.AsDerivedTable("s"));
        Assert.Throws<InvalidOperationException>(() => q.AsDerivedTable(new Identifier { Value = "S" }));
        Assert.Equal("SELECT a FROM t FOR UPDATE", q.ToSql());
    }

    [Fact]
    public void FromSubqueryRefusesForUpdateAndLeavesTheStatementUnchanged()
    {
        var outer = Sql.Select("*").From("x");
        Assert.Throws<InvalidOperationException>(() => outer.From(Sql.Select("a").From("t").ForUpdate(), "s"));
        Assert.Equal("SELECT * FROM x", outer.ToSql());
    }

    [Fact]
    public void ForUpdateInASubqueryTableIsRefusedWhenPrinted()
    {
        // A FOR UPDATE query put into a subquery table by a route other than the builders is refused when the tree is printed.
        var locked = (SelectStatement)SqlParser.ParseStatement("SELECT a FROM t FOR UPDATE");
        var table = new SubqueryTable { Query = locked, Alias = new Identifier { Value = "S" } };
        Assert.Throws<InvalidOperationException>(() => table.ToSql());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("*").From(table).ToSql());
        Assert.Throws<InvalidOperationException>(() => Sql.Select("*").From(table).Validate());
    }

    [Fact]
    public void StringAliasIsTrimmedAsFromTrimsIt()
    {
        var q = Sql.Select("a").From("t");
        Assert.Equal("(SELECT a FROM t) s", q.AsDerivedTable(" s ").ToSql());
        Assert.Equal(Sql.Select("*").From(q, "s").ToSql(), Sql.Select("*").From(q.AsDerivedTable(" s ")).ToSql());
    }

    [Fact]
    public void IdentifierAliasIsNotTrimmed() =>
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").AsDerivedTable(new Identifier { Value = " s " }));

    [Fact]
    public void LoneNameWithMoreThanTwoPartsIsRefused()
    {
        var three = new NamedTable { Name = [new Identifier { Value = "A" }, new Identifier { Value = "B" }, new Identifier { Value = "C" }] };
        var ex = Assert.Throws<InvalidOperationException>(() => three.ToSql());
        Assert.Contains("3 name parts", ex.Message);
        Assert.Throws<InvalidOperationException>(() => three.Validate());
    }

    [Fact]
    public void LoneReferenceErrorNamesTheReferenceAndNotAPrintedSelect()
    {
        var bad = new NamedTable { Name = [new Identifier { Value = "T" }], Alias = new Identifier { Value = "LEVEL" } };
        var ex = Assert.Throws<InvalidOperationException>(() => bad.ToSql());
        Assert.Contains("'T LEVEL'", ex.Message);
        Assert.Contains("checked inside SELECT * FROM", ex.Message);
        Assert.DoesNotContain("The printed SQL", ex.Message);
    }

    private static string Outcome(Func<object> build)
    {
        try
        {
            build();
            return "ok";
        }
        catch (Exception e)
        {
            return e.GetType().Name;
        }
    }
}
