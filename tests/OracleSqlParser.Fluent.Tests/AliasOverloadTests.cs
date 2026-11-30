using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// An alias is either absent (the overload without it) or a non-null name (the overload with it). Passing null to an alias overload
/// throws <see cref="ArgumentNullException"/> naming <c>alias</c>.
/// </summary>
public class AliasOverloadTests
{
    private static Expression Cond() => Sql.Col("a.x").Eq(Sql.Col("b.x"));

    [Fact]
    public void NullAliasIsRefusedByEveryAliasOverload()
    {
        AssertNullAlias(() => Sql.Table("t", null!));
        AssertNullAlias(() => Sql.InsertInto("t", null!));
        AssertNullAlias(() => Sql.Update("t", null!));
        AssertNullAlias(() => Sql.DeleteFrom("t", null!));
        AssertNullAlias(() => Sql.MergeInto("t", null!));
        AssertNullAlias(() => Sql.Select("a").From("t", null!));
        AssertNullAlias(() => Sql.Select("a").From("t").Join("b", null!, Cond()));
        AssertNullAlias(() => Sql.Select("a").From("t").LeftJoin("b", null!, Cond()));
        AssertNullAlias(() => Sql.Select("a").From("t").RightJoin("b", null!, Cond()));
        AssertNullAlias(() => Sql.Select("a").From("t").FullJoin("b", null!, Cond()));
        AssertNullAlias(() => Sql.Select("a").From("t").CrossJoin("b", null!));
        AssertNullAlias(() => Sql.Select("a").AddColumn(Sql.Col("a"), (string)null!));
        AssertNullAlias(() => Sql.MergeInto("t").Using(Sql.Select("a").From("u"), null!));
        AssertNullAlias(() => Sql.MergeInto("t").Using("u", null!));
    }

    private static void AssertNullAlias(Action action)
    {
        var ex = Assert.Throws<ArgumentNullException>(action);
        Assert.Equal("alias", ex.ParamName);
    }

    [Fact]
    public void NoAliasOverloadsPrintWithoutAnAlias()
    {
        RoundTrip.AssertStatement(Sql.InsertInto("t").Columns("a").Values(Sql.Lit(1)), "INSERT INTO t (a) VALUES (1)");
        RoundTrip.AssertStatement(Sql.Update("t").Set("a", Sql.Lit(1)), "UPDATE t SET a = 1");
        RoundTrip.AssertStatement(Sql.DeleteFrom("t").Where(Cond()), "DELETE FROM t WHERE a.x = b.x");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").Join("b", Cond()), "SELECT a FROM t JOIN b ON a.x = b.x");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").LeftJoin("b", Cond()), "SELECT a FROM t LEFT OUTER JOIN b ON a.x = b.x");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").CrossJoin("b"), "SELECT a FROM t CROSS JOIN b");
    }

    [Fact]
    public void AliasedOverloadsPrintTheAlias()
    {
        RoundTrip.AssertStatement(Sql.Update("t", "u").Set("a", Sql.Lit(1)), "UPDATE t u SET a = 1");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").LeftJoin("b", "bb", Cond()), "SELECT a FROM t LEFT OUTER JOIN b bb ON a.x = b.x");
        RoundTrip.AssertStatement(Sql.Select("a").From("t").CrossJoin("b", "bb"), "SELECT a FROM t CROSS JOIN b bb");
        RoundTrip.AssertStatement(Sql.Select("a").AddColumn(Sql.Col("a.x"), "xx").From("t"), "SELECT a, a.x AS xx FROM t");
    }

    [Fact]
    public void MergeUsingSubqueryAcceptsWithOrWithoutAnAlias()
    {
        var sub = (SelectStatement)SqlParser.ParseStatement("SELECT id FROM u");
        var none = Sql.MergeInto("t").Using(sub).On(Cond());
        Assert.Null(((SubqueryTable)none.Source).Alias);
        var aliased = Sql.MergeInto("t").Using(sub, "s").On(Cond());
        Assert.Equal("S", ((SubqueryTable)aliased.Source).Alias!.Value);
    }
}
