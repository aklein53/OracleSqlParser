using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The six BrM operations from the design's table, applied to a parsed template and printed with BrM's options (IncludeSemicolons = false).
/// Each result is also checked for the 2019 target and read back. Qualifying bare columns is BrM's own logic and is not in this library.
/// </summary>
public class BrmOperationsTests
{
    private const string Template = "SELECT a.AssetID, x, (y) FROM dbo.Assets a JOIN dbo.T t ON t.id = a.id ORDER BY x";

    private static readonly SqlScriptGeneratorOptions BrmOptions = new() { IncludeSemicolons = false };

    private static SelectStatement Parsed() => Assert.IsType<SelectStatement>(RoundTrip.ParseStatement(Template));

    private static void AssertPrints(SelectStatement statement, string expected)
    {
        Assert.Equal(expected, statement.ToSql(BrmOptions, SqlVersion.Sql150));
        Assert.Equal(expected, statement.ToSql(BrmOptions, target: null));
        Assert.True(FragmentComparer.StructurallyEqual(statement, RoundTrip.ParseStatement(expected)), expected);
    }

    [Fact]
    public void Op1RemovesOrderByUnlessThereIsARowLimit()
    {
        var statement = Parsed().RemoveOrderBy();
        AssertPrints(statement, "SELECT a.AssetID,\n       x,\n       (y)\nFROM   dbo.Assets AS a\n       INNER JOIN\n       dbo.T AS t\n       ON t.id = a.id");
    }

    [Fact]
    public void Op2AppendsAMaxCaseColumnWithAnAlias()
    {
        var statement = Parsed().AddColumn(
            Sql.Func("MAX", Sql.Case().When(Sql.Col("t.name").Eq(Sql.Lit("v")), Sql.Col("t.value"))),
            Sql.Id("Value"));
        AssertPrints(
            statement,
            "SELECT   a.AssetID,\n         x,\n         (y),\n         MAX(CASE WHEN t.name = 'v' THEN t.value END) AS Value\nFROM     dbo.Assets AS a\n         INNER JOIN\n         dbo.T AS t\n         ON t.id = a.id\nORDER BY x");
    }

    [Fact]
    public void Op3AppendsAColumnWithAnAlias()
    {
        var statement = Parsed().AddColumn(Sql.Col("t.name"), Sql.Id("TName"));
        AssertPrints(
            statement,
            "SELECT   a.AssetID,\n         x,\n         (y),\n         t.name AS TName\nFROM     dbo.Assets AS a\n         INNER JOIN\n         dbo.T AS t\n         ON t.id = a.id\nORDER BY x");
    }

    [Fact]
    public void Op4LeftJoinsATableToTheLastFromItem()
    {
        var statement = Parsed().LeftJoin("dbo.U", Sql.Col("u.id").Eq(Sql.Col("t.id")));
        AssertPrints(
            statement,
            "SELECT   a.AssetID,\n         x,\n         (y)\nFROM     dbo.Assets AS a\n         INNER JOIN\n         dbo.T AS t\n         ON t.id = a.id\n         LEFT OUTER JOIN\n         dbo.U\n         ON u.id = t.id\nORDER BY x");
    }

    [Fact]
    public void Op5AppendsToGroupByReusingTheSelectNodes()
    {
        var statement = Parsed();
        var select = (QuerySpecification)statement.QueryExpression;
        var selected = ((SelectScalarExpression)select.SelectElements[1]).Expression;
        statement.GroupBy(Sql.Col("a.AssetID"), selected);
        AssertPrints(
            statement,
            "SELECT   a.AssetID,\n         x,\n         (y)\nFROM     dbo.Assets AS a\n         INNER JOIN\n         dbo.T AS t\n         ON t.id = a.id\nGROUP BY a.AssetID, x\nORDER BY x");
    }

    [Fact]
    public void Op6PrintsTheQueryAsADerivedTableWithAQuotedAlias()
    {
        var derived = Parsed().RemoveOrderBy().AsDerivedTable("\"Q\"");
        const string expected = "(SELECT a.AssetID,\n        x,\n        (y)\n FROM   dbo.Assets AS a\n        INNER JOIN\n        dbo.T AS t\n        ON t.id = a.id) AS \"Q\"";
        Assert.Equal(expected, derived.ToSql(BrmOptions, SqlVersion.Sql150));
        Assert.Equal(expected, derived.ToSql(BrmOptions, target: null));
        Assert.Equal(
            "SELECT *\nFROM   (SELECT a.AssetID,\n               x,\n               (y)\n        FROM   dbo.Assets AS a\n               INNER JOIN\n               dbo.T AS t\n               ON t.id = a.id) AS \"Q\"",
            Sql.Select(Sql.Star()).From(derived).ToSql(BrmOptions, SqlVersion.Sql150));
    }

    [Fact]
    public void QualifyingBareColumnsIsBrMsOwnEditAndStillChecks()
    {
        // BrM qualifies x as q.x by editing the column's name parts. The library does not provide the edit; the round trip still checks it.
        var statement = Parsed();
        var select = (QuerySpecification)statement.QueryExpression;
        var x = (ColumnReferenceExpression)((SelectScalarExpression)select.SelectElements[1]).Expression;
        x.MultiPartIdentifier.Identifiers.Insert(0, new Identifier { Value = "q", QuoteType = QuoteType.NotQuoted });
        var sql = statement.ToSql(BrmOptions, SqlVersion.Sql150);
        Assert.Contains("q.x", sql);
        Assert.True(FragmentComparer.StructurallyEqual(statement, RoundTrip.ParseStatement(sql)));
    }

    [Fact]
    public void Op1WithTopIsRefusedByRemoveOrderByAndSkippedByTheCallerCheck()
    {
        // BrM's rule: remove ORDER BY unless the template has TOP or OFFSET. RemoveOrderBy refuses a TOP outright, so the caller checks first.
        var template = (SelectStatement)RoundTrip.ParseStatement(
            "SELECT TOP 5 a.AssetID, x, (y) FROM dbo.Assets a JOIN dbo.T t ON t.id = a.id ORDER BY x");
        Assert.Throws<InvalidOperationException>(() => template.RemoveOrderBy());

        if (template.QueryExpression is QuerySpecification { TopRowFilter: null, OffsetClause: null })
            template.RemoveOrderBy();

        var sql = template.ToSql(BrmOptions, SqlVersion.Sql150);
        Assert.Contains("TOP 5", sql);
        Assert.Contains("ORDER BY x", sql);
    }
}
