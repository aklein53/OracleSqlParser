using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>A quoted identifier value is read back by the parser when it is built, so text the parser cannot hold fails at the call.</summary>
public class QuotedIdentifierValueTests
{
    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\n")]
    [InlineData("a\0b")]
    public void AliasWithNewlineOrNulIsRefusedAtTheCall(string value)
    {
        var alias = new Identifier { Value = value, Quoted = true };
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(alias));
        Assert.Throws<ArgumentException>(() => Sql.Select("a").AddColumn(Sql.Col("x"), alias));
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\0b")]
    public void ColumnPartWithNewlineOrNulIsRefusedAtTheCall(string value)
    {
        var part = new Identifier { Value = value, Quoted = true };
        Assert.Throws<ArgumentException>(() => Sql.Col(part));
        Assert.Throws<ArgumentException>(() => Sql.Col(Sql.Id("e"), part));
    }

    /// <summary>
    /// CR and tab are held by the parser inside a quoted name, so they read back as the same value and print, and Oracle accepts
    /// them (FluentNameOracleTests.OracleReadsQuotedControlCharacterAliases). NUL is refused above.
    /// </summary>
    [Theory]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    public void HeldControlCharacterPrintsAndReadsBack(string value)
    {
        var alias = new Identifier { Value = value, Quoted = true };
        var printed = Sql.Select(Sql.Col("x").As(alias)).ToSql(target: null);
        var back = (SelectStatement)SqlParser.ParseStatement(printed);
        var item = (ExpressionSelectItem)((QuerySpecification)back.Body).SelectList[0];
        Assert.Equal(value, item.Alias!.Value);
        Assert.Equal(value, Sql.Col(new Identifier { Value = value, Quoted = true }).Parts[0].Value);
    }

    [Fact]
    public void QuotedValueWithSpaceAndSymbolsIsAccepted() =>
        Assert.Equal("SELECT x AS \"a b-c\"", Sql.Select(Sql.Col("x").As(new Identifier { Value = "a b-c", Quoted = true })).ToSql(target: null));

    [Fact]
    public void RefusalNamesTheControlCharacterAsEscape()
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Col("x").As(new Identifier { Value = "a\nb", Quoted = true }));
        Assert.Contains("\\u000A", ex.Message);
    }
}

/// <summary>Col copies the identifier nodes it is given, as As does, so the result never shares a caller's node.</summary>
public class IdentifierCopyTests
{
    [Fact]
    public void ColPartsAreNotTheCallersInstances()
    {
        var part = new Identifier { Value = "E", Text = "e" };
        var col = Sql.Col(part);
        Assert.NotSame(part, col.Parts[0]);
        part.Value = "CHANGED";
        Assert.Equal("E", col.Parts[0].Value);
    }

    [Fact]
    public void ColPartsOfTwoPartNameAreCopied()
    {
        var qualifier = new Identifier { Value = "E" };
        var name = new Identifier { Value = "SAL" };
        var col = Sql.Col(qualifier, name);
        Assert.NotSame(qualifier, col.Parts[0]);
        Assert.NotSame(name, col.Parts[1]);
    }
}

/// <summary>Each name-taking builder reports its own parameter name for a reserved word, not the name of Sql.Col's parameter.</summary>
public class ReservedNameParamNameTests
{
    [Fact]
    public void OrderByReportsColumn() =>
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").OrderBy("date")).ParamName);

    [Fact]
    public void OrderByDescReportsColumn() =>
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").OrderByDesc("date")).ParamName);

    [Fact]
    public void OrderByWithNullsReportsColumn() =>
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").OrderBy("date", NullsOrdering.First)).ParamName);

    [Fact]
    public void GroupByReportsColumns() =>
        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").GroupBy("mode")).ParamName);

    [Fact]
    public void PartitionByReportsColumns() =>
        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => Sql.Window().PartitionBy("mode")).ParamName);

    [Fact]
    public void WindowOrderByReportsColumn() =>
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Sql.Window().OrderBy("date")).ParamName);

    [Fact]
    public void AddColumnReportsColumn() =>
        Assert.Equal("column", Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").AddColumn("except")).ParamName);
}

/// <summary>Each conversion or End() gives a tree that shares no node with another result.</summary>
public class CaseResultIndependenceTests
{
    private static CaseBuilder Builder() =>
        Sql.Case().When(Sql.Col("x").Gt(Sql.Lit(1)), Sql.Lit(1)).Else(Sql.Lit(2));

    [Fact]
    public void ConvertingTwiceGivesResultsThatShareNothing()
    {
        var builder = Builder();
        Expression first = builder;
        Expression second = builder;
        var a = (CaseExpression)first;
        var b = (CaseExpression)second;
        Assert.NotSame(a.Whens[0], b.Whens[0]);
        Assert.NotSame(a.Else, b.Else);

        a.Whens[0].Then = Sql.Lit(9);
        a.Else = Sql.Lit(8);
        Assert.Equal("CASE WHEN x > 1 THEN 1 ELSE 2 END", b.ToSql(target: null));
        Assert.Equal("CASE WHEN x > 1 THEN 9 ELSE 8 END", a.ToSql(target: null));
    }

    [Fact]
    public void EndTwiceGivesIndependentResults()
    {
        var builder = Builder();
        var a = builder.End();
        var b = builder.End();
        a.Whens[0].When = Sql.Lit(false);
        Assert.Equal("CASE WHEN x > 1 THEN 1 ELSE 2 END", b.ToSql(target: null));
    }

    [Fact]
    public void ResultIsIndependentOfLaterBuilderChanges()
    {
        var builder = Builder();
        var first = builder.End();
        builder.Else(Sql.Lit(3));
        Assert.Equal("CASE WHEN x > 1 THEN 1 ELSE 2 END", first.ToSql(target: null));
    }
}
