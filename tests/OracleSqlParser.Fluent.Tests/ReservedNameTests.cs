using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Unquoted reserved words are refused as aliases and bind names; quoted ones and pseudo-columns in expressions are not.</summary>
public class ReservedNameTests
{
    [Theory]
    [InlineData("level")]
    [InlineData("LEVEL")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    [InlineData("user")]
    [InlineData("uid")]
    [InlineData("rowid")]
    [InlineData("mode")]
    [InlineData("size")]
    [InlineData("date")]
    [InlineData("select")]
    [InlineData("with")]
    [InlineData("file")]
    public void UnquotedReservedWordIsRefusedAsColumnAlias(string alias)
    {
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(alias));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x").As(alias)));
    }

    [Fact]
    public void QuotedReservedWordIsAllowedAsColumnAlias()
    {
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x").As("\"level\"")), "SELECT x AS \"level\"");
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x").As("\"ROWNUM\"")), "SELECT x AS \"ROWNUM\"");
    }

    [Theory]
    [InlineData("offset")]
    [InlineData("join")]
    [InlineData("current_date")]
    [InlineData("comment_text")]
    public void NonReservedWordIsAllowedAsColumnAlias(string alias)
    {
        Assert.NotNull(Sql.Col("x").As(alias));
    }

    [Theory]
    [InlineData("SYSDATE")]
    [InlineData("ROWNUM")]
    [InlineData("LEVEL")]
    [InlineData("USER")]
    [InlineData("UID")]
    [InlineData("ROWID")]
    public void PseudoColumnsStayValidInExpressionPosition(string name)
    {
        RoundTrip.AssertExpression(Sql.Col(name), name);
        RoundTrip.AssertStatement(Sql.Select(Sql.Col(name)), $"SELECT {name}");
    }

    [Theory]
    [InlineData("date")]
    [InlineData("UID")]
    [InlineData("level")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    public void UnquotedReservedWordIsRefusedAsBindName(string name)
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Bind(name));
        Assert.Contains("ORA-01745", ex.Message);
    }

    [Theory]
    [InlineData("min")]
    [InlineData("caller_uid")]
    [InlineData("\"date\"")]
    [InlineData(":\"level\"")]
    public void BindNameThatOracleAcceptsIsAllowed(string name) => Assert.IsType<BindVariable>(Sql.Bind(name));

    [Theory]
    [InlineData("level")]
    [InlineData("rowid")]
    [InlineData("date")]
    public void UnquotedReservedWordIsRefusedAsTableAlias(string alias)
    {
        Assert.Throws<ArgumentException>(() => Sql.Table("t", alias));
    }
}
