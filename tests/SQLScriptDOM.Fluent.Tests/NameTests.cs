using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>Review focus 1 and 2: how names are quoted, read and refused.</summary>
public class NameTests
{
    [Theory]
    [InlineData("Name", QuoteType.NotQuoted, "Name")]
    [InlineData("[Name]", QuoteType.SquareBracket, "[Name]")]
    [InlineData("\"Name\"", QuoteType.DoubleQuote, "\"Name\"")]
    public void QuotedNamesKeepTheirQuoteType(string text, QuoteType quoteType, string printed)
    {
        var column = Sql.Col(text);
        var part = Assert.Single(column.MultiPartIdentifier.Identifiers);
        Assert.Equal(quoteType, part.QuoteType);
        Assert.Equal("Name", part.Value);
        RoundTrip.AssertExpression(column, printed);
    }

    [Fact]
    public void ClosingBracketInsideBracketsIsDoubled()
    {
        var column = Sql.Col("[a]]b]");
        Assert.Equal("a]b", Assert.Single(column.MultiPartIdentifier.Identifiers).Value);
        RoundTrip.AssertExpression(column, "[a]]b]");
    }

    [Fact]
    public void DottedNameKeepsEachPartQuoting()
    {
        var column = Sql.Col("dbo.[Order Lines].\"Id\"");
        Assert.Equal(3, column.MultiPartIdentifier.Identifiers.Count);
        RoundTrip.AssertExpression(column, "dbo.[Order Lines].\"Id\"");
    }

    [Theory]
    [InlineData("select")]
    [InlineData("from")]
    [InlineData("User")]
    [InlineData("TABLE")]
    public void UnquotedReservedWordIsRefused(string word)
    {
        Assert.Throws<ArgumentException>(() => Sql.Col(word));
    }

    [Theory]
    [InlineData("1x")]
    [InlineData("a--b")]
    [InlineData("a;")]
    [InlineData("a b")]
    [InlineData("a.*")]
    [InlineData("@x")]
    [InlineData("a.b.c.d.e")]
    [InlineData("")]
    public void InvalidNamesAreRefused(string name)
    {
        Assert.Throws<ArgumentException>(() => Sql.Col(name));
    }

    [Fact]
    public void BracketedReservedWordIsAllowed()
    {
        RoundTrip.AssertExpression(Sql.Col("[select]"), "[select]");
        RoundTrip.AssertExpression(Sql.Col("\"from\""), "\"from\"");
    }

    [Theory]
    [InlineData("from")]
    [InlineData("select")]
    public void ReservedAliasIsRefused(string alias)
    {
        Assert.Throws<ArgumentException>(() => Sql.Col("a").As(alias));
        Assert.Throws<ArgumentException>(() => Sql.Id(alias));
    }

    [Fact]
    public void BracketedAliasIsAllowed()
    {
        var item = Sql.Col("a").As("[from]");
        var alias = Assert.IsType<IdentifierOrValueExpression>(item.ColumnName).Identifier;
        Assert.Equal("from", alias.Value);
        Assert.Equal(QuoteType.SquareBracket, alias.QuoteType);
        Assert.Equal("a AS [from]", Print(item));
    }

    private static string Print(TSqlFragment fragment) => RoundTrip.Print(fragment).Trim();

    [Fact]
    public void AliasCanBeGivenAsIdentifier()
    {
        var item = Sql.Col("a").As(Sql.Id("Total"));
        Assert.Equal("a AS Total", Print(item));
    }

    [Fact]
    public void BindNameIsPrintedWithAtSign()
    {
        RoundTrip.AssertExpression(Sql.Bind("id"), "@id");
        RoundTrip.AssertExpression(Sql.Bind("@id"), "@id");
    }

    [Theory]
    [InlineData("1x")]
    [InlineData("@@ROWCOUNT")]
    [InlineData("a b")]
    [InlineData("")]
    public void InvalidBindNameIsRefused(string name)
    {
        Assert.Throws<ArgumentException>(() => Sql.Bind(name));
    }

    [Fact]
    public void IdentifierFromNameReadsQuoting()
    {
        var id = Sql.Id("[Total Sales]");
        Assert.Equal("Total Sales", id.Value);
        Assert.Equal(QuoteType.SquareBracket, id.QuoteType);
    }

    [Fact]
    public void StarPrintsAsWildcardAndQualifiedWildcard()
    {
        // A wildcard is not an expression on its own: it prints inside COUNT(*) or as a select item.
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()), "COUNT(*)");
        Assert.Equal("SELECT t.*\nFROM   t", Sql.Select(Sql.Star("t")).From("t").ToSql());
        Assert.Equal("SELECT dbo.Assets.*\nFROM   t", Sql.Select(Sql.Star("dbo.Assets")).From("t").ToSql());
    }

    [Fact]
    public void ColumnFromIdentifierPartsIsCheckedLikeAName()
    {
        RoundTrip.AssertExpression(Sql.Col(Sql.Id("a"), Sql.Id("b")), "a.b");
        Assert.Throws<ArgumentException>(() => Sql.Col(new Identifier { Value = "select", QuoteType = QuoteType.NotQuoted }));
        Assert.Throws<ArgumentException>(() => Sql.Col(new Identifier { Value = "a b", QuoteType = QuoteType.NotQuoted }));
        Assert.Throws<ArgumentException>(() => Sql.Col(new Identifier { Value = "", QuoteType = QuoteType.SquareBracket }));
        Assert.Throws<ArgumentNullException>(() => Sql.Col((Identifier)null!));
    }

    [Fact]
    public void ReservedAndInvalidNamesAreRefused()
    {
        // Reserved words from the Transact-SQL reference: each is refused unquoted and accepted in brackets.
        foreach (var word in new[] { "SELECT", "FROM", "ORDER", "GROUP", "TABLE", "USER", "NULL", "OPTION", "WITH", "TOP" })
        {
            Assert.Throws<ArgumentException>(() => Sql.Col(word));
            Assert.Throws<ArgumentException>(() => Sql.Id(word));
            RoundTrip.AssertExpression(Sql.Col("[" + word + "]"), "[" + word + "]");
        }

        foreach (var name in new[] { "1x", "a--b", "a;", "a b", "a.*", "@x", "a.b.c.d.e", "" })
        {
            Assert.Throws<ArgumentException>(() => Sql.Col(name));
        }
    }

    [Theory]
    [InlineData("GroupBy", "columns")]
    [InlineData("AddColumns", "columns")]
    [InlineData("OrderBy", "column")]
    [InlineData("OrderByDesc", "column")]
    [InlineData("AddColumn", "column")]
    public void ParameterNamesReportTheCallersArgument(string member, string expectedParam)
    {
        var bad = new[] { "b--c" };
        var query = Sql.Select("a").From("t");
        var ex = member switch
        {
            "GroupBy" => Assert.Throws<ArgumentException>(() => query.GroupBy(bad)),
            "AddColumns" => Assert.Throws<ArgumentException>(() => query.AddColumns(bad)),
            "OrderBy" => Assert.Throws<ArgumentException>(() => query.OrderBy(bad[0])),
            "OrderByDesc" => Assert.Throws<ArgumentException>(() => query.OrderByDesc(bad[0])),
            _ => Assert.Throws<ArgumentException>(() => query.AddColumn(bad[0])),
        };
        Assert.Equal(expectedParam, ex.ParamName);
    }

    [Theory]
    [InlineData("PartitionBy", "columns")]
    [InlineData("OrderBy", "column")]
    [InlineData("OrderByDesc", "column")]
    public void WindowNamesReportTheCallersArgument(string member, string expectedParam)
    {
        var window = Sql.Window();
        var ex = member switch
        {
            "PartitionBy" => Assert.Throws<ArgumentException>(() => window.PartitionBy(new[] { "b--c" })),
            "OrderBy" => Assert.Throws<ArgumentException>(() => window.OrderBy("b--c")),
            _ => Assert.Throws<ArgumentException>(() => window.OrderByDesc("b--c")),
        };
        Assert.Equal(expectedParam, ex.ParamName);
    }
}
