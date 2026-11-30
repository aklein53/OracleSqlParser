using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// Reserved words in expression position, as Oracle 23 reads them (checked by the integration tests in FluentNameOracleTests):
/// a bare name may be a pseudo-column; a qualified name, a star qualifier and a function name may not hold an unquoted reserved
/// word; ROWID may end a qualified column name; RETURNING reads ROWID, SYSDATE, UID and USER as values.
/// </summary>
public class ReservedExpressionNameTests
{
    [Theory]
    [InlineData("except")]
    [InlineData("mode")]
    [InlineData("date")]
    [InlineData("select")]
    [InlineData("null")]
    public void BareReservedWordIsRefusedAsColumn(string name) => Assert.Throws<ArgumentException>(() => Sql.Col(name));

    [Theory]
    [InlineData("ROWID")]
    [InlineData("ROWNUM")]
    [InlineData("SYSDATE")]
    [InlineData("UID")]
    [InlineData("USER")]
    [InlineData("LEVEL")]
    public void BarePseudoColumnIsAllowed(string name) => Assert.NotNull(Sql.Col(name));

    [Theory]
    [InlineData("t.sysdate")]
    [InlineData("t.user")]
    [InlineData("t.uid")]
    [InlineData("t.rownum")]
    [InlineData("t.level")]
    [InlineData("t.except")]
    [InlineData("t.mode")]
    [InlineData("sysdate.x")]
    [InlineData("user.t")]
    [InlineData("rowid.a")]
    [InlineData("hr.date.x")]
    public void QualifiedNameWithReservedPartIsRefused(string name) => Assert.Throws<ArgumentException>(() => Sql.Col(name));

    [Theory]
    [InlineData("t.rowid", "t.rowid")]
    [InlineData("t.ROWID", "t.ROWID")]
    [InlineData("\"t\".\"date\"", "\"t\".\"date\"")]
    [InlineData("t.\"except\"", "t.\"except\"")]
    public void QualifiedNameWithRowidLastOrQuotedPartIsAllowed(string name, string printed) =>
        RoundTrip.AssertExpression(Sql.Col(name), printed);

    [Fact]
    public void QualifiedNameErrorNamesThePart()
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Col("hr.level"));
        Assert.Contains("'level' in 'hr.level'", ex.Message);
    }

    [Theory]
    [InlineData("rowid")]
    [InlineData("sysdate")]
    [InlineData("except")]
    [InlineData("hr.rowid")]
    public void StarQualifierRefusesEveryReservedWord(string qualifier) =>
        Assert.Throws<ArgumentException>(() => Sql.Star(qualifier));

    [Fact]
    public void StarQualifierAcceptsPlainNames() => RoundTrip.AssertExpression(Sql.Star("e"), "e.*");

    [Theory]
    [InlineData("except")]
    [InlineData("mode")]
    [InlineData("hr.except")]
    [InlineData("pkg.date")]
    public void FunctionNameWithReservedWordIsRefused(string name) =>
        Assert.Throws<ArgumentException>(() => Sql.Func(name, Sql.Lit(1)));

    [Theory]
    [InlineData("SYSDATE")]
    [InlineData("LEVEL")]
    [InlineData("ROWNUM")]
    public void PseudoColumnAsFunctionNameIsRefused(string name) =>
        Assert.Throws<ArgumentException>(() => Sql.Func(name, Sql.Lit(1)));

    [Fact]
    public void PlainFunctionNameIsAllowed() => RoundTrip.AssertExpression(Sql.Func("nvl", Sql.Col("a"), Sql.Lit(0)), "nvl(a, 0)");

    [Fact]
    public void SelectOrderByGroupByAndAddColumnRefuseBareReservedWords()
    {
        Assert.Throws<ArgumentException>(() => Sql.Select("except"));
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").OrderBy("except"));
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").GroupBy("mode"));
        Assert.Throws<ArgumentException>(() => Sql.Select("a").From("t").AddColumn("mode"));
        Assert.Throws<ArgumentException>(() => Sql.Select("t.except").From("t"));
        Assert.Throws<ArgumentException>(() => Sql.Select("t.*", "except"));
    }

    [Fact]
    public void SelectAcceptsQualifiedRowidAndPseudoColumns() =>
        RoundTrip.AssertStatement(Sql.Select("t.rowid", "SYSDATE").From("t"), "SELECT t.rowid, SYSDATE FROM t");

    [Theory]
    [InlineData("rowid")]
    [InlineData("sysdate")]
    [InlineData("uid")]
    [InlineData("user")]
    [InlineData("t.rowid")]
    public void ReturningAllowsRowidSysdateUidUserAndQualifiedRowid(string column) =>
        Assert.NotNull(Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning([column], [":out"]));

    [Theory]
    [InlineData("t.sysdate")]
    [InlineData("t.user")]
    [InlineData("t.uid")]
    [InlineData("sysdate.x")]
    [InlineData("user.t")]
    [InlineData("rowid.a")]
    [InlineData("level")]
    public void ReturningRefusesReservedPartsThatOracleRejects(string column) =>
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning([column], [":out"]));
}
