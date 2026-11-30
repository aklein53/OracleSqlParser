using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>A method that throws leaves the statement it was called on unchanged. Each case builds a statement, calls a method that must throw, and checks the tree is still structurally equal to a copy taken before.</summary>
public class ThrowLeavesUnchangedTests
{
    private static SelectStatement Template() =>
        Sql.Select("a.AssetID", "x").From("dbo.Assets", "a").Join("dbo.T", "t", Sql.Col("t.id").Eq(Sql.Col("a.id")));

    private static void AssertUnchangedAfter(SelectStatement statement, Action change)
    {
        var before = statement.DeepClone();
        Assert.ThrowsAny<Exception>(change);
        Assert.True(FragmentComparer.StructurallyEqual(statement, before), FragmentComparer.FirstDifference(statement, before));
    }

    [Fact]
    public void OffsetWithoutOrderByLeavesTheStatementAlone()
    {
        var statement = Template();
        AssertUnchangedAfter(statement, () => statement.Offset(10));
    }

    [Fact]
    public void FetchNextWithoutOffsetLeavesTheStatementAlone()
    {
        var statement = Template().OrderBy("x");
        AssertUnchangedAfter(statement, () => statement.FetchFirst(5));
    }

    [Fact]
    public void BadFromNameLeavesTheStatementAlone()
    {
        var statement = Template();
        AssertUnchangedAfter(statement, () => statement.From("bad name!"));
        AssertUnchangedAfter(statement, () => statement.From("dbo.select"));
    }

    [Fact]
    public void ReservedAliasInJoinLeavesTheStatementAlone()
    {
        var statement = Template();
        AssertUnchangedAfter(statement, () => statement.LeftJoin("dbo.U", "from", Sql.Lit(1).Eq(Sql.Lit(1))));
    }

    [Fact]
    public void JoinWithoutFromLeavesTheStatementAlone()
    {
        var statement = new SelectStatement { QueryExpression = new QuerySpecification() };
        ((QuerySpecification)statement.QueryExpression).SelectElements.Add(new SelectScalarExpression { Expression = Sql.Col("a") });
        AssertUnchangedAfter(statement, () => statement.Join("dbo.T", Sql.Lit(1).Eq(Sql.Lit(1))));
    }

    [Fact]
    public void BadGroupByNameLeavesTheStatementAlone()
    {
        var statement = Template();
        AssertUnchangedAfter(statement, () => statement.GroupBy("a", "b--c"));
    }

    [Fact]
    public void ReservedAddColumnAliasLeavesTheStatementAlone()
    {
        var statement = Template();
        AssertUnchangedAfter(statement, () => statement.AddColumn(Sql.Col("x"), "from"));
    }

    [Fact]
    public void RemoveOrderByWithOffsetLeavesTheStatementAlone()
    {
        var statement = Template().OrderBy("x").Offset(10);
        AssertUnchangedAfter(statement, () => statement.RemoveOrderBy());
    }

    [Fact]
    public void WithTiesWithoutOrderByLeavesTheStatementAlone()
    {
        var statement = Template().Top(5);
        AssertUnchangedAfter(statement, () => statement.WithTies());
    }

    [Fact]
    public void TopAfterOffsetLeavesTheStatementAlone()
    {
        var statement = Template().OrderBy("x").Offset(1);
        AssertUnchangedAfter(statement, () => statement.Top(3));
    }

    [Fact]
    public void WithAQueryThatHasItsOwnWithLeavesTheStatementAlone()
    {
        var statement = Template();
        var nested = Sql.Select("a").From("c").With("c", Sql.Select("a").From("t"));
        AssertUnchangedAfter(statement, () => statement.With("outer", nested));
    }

    [Fact]
    public void SetOperationWithOrderingLeavesTheStatementAlone()
    {
        var statement = Template().OrderBy("x");
        AssertUnchangedAfter(statement, () => statement.Union(Sql.Select("b").From("u")));
    }

    [Fact]
    public void WhereOnASetOperationLeavesTheStatementAlone()
    {
        var statement = Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));
        AssertUnchangedAfter(statement, () => statement.Where(Sql.Lit(1).Eq(Sql.Lit(1))));
    }

    [Fact]
    public void AsDerivedTableWithAWithLeavesTheStatementAlone()
    {
        var statement = Sql.Select("a").From("c").With("c", Sql.Select("a").From("t"));
        AssertUnchangedAfter(statement, () => statement.AsDerivedTable("s"));
    }

    [Fact]
    public void FunctionOnlyMethodsRefuseANonCallLeavingItAlone()
    {
        var expression = Sql.Col("a");
        var before = expression.DeepClone();
        Assert.Throws<InvalidOperationException>(() => expression.Distinct());
        Assert.Throws<InvalidOperationException>(() => expression.Over());
        Assert.True(FragmentComparer.StructurallyEqual(expression, before));
    }

    [Fact]
    public void BadWindowOrderLeavesTheWindowAlone()
    {
        var window = Sql.Window().PartitionBy("a");
        var before = window.DeepClone();
        Assert.Throws<ArgumentException>(() => window.OrderBy("b--c"));
        Assert.True(FragmentComparer.StructurallyEqual(window, before));
    }

    [Fact]
    public void NestedOrderByLeavesTheStatementAlone()
    {
        var statement = Template().OrderBy("x");
        AssertUnchangedAfter(statement, () => statement.AsDerivedTable("s"));
    }

    [Fact]
    public void DistinctOverALeavesTheCallAlone()
    {
        var call = Sql.Func("COUNT", Sql.Col("a")).Over();
        var before = call.DeepClone();
        Assert.Throws<InvalidOperationException>(() => call.Distinct());
        Assert.True(FragmentComparer.StructurallyEqual(call, before));
    }
}
