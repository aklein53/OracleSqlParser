using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Identifier aliases (<c>As</c> and <c>AddColumn</c> with an <see cref="Identifier"/>), and a CASE builder as an expression.</summary>
public class IdentifierAliasTests
{
    [Fact]
    public void QuotedIdentifierAliasPrintsWithQuotes() =>
        Assert.Equal("SELECT x AS \"key_\"", Sql.Select(Sql.Col("x").As(new Identifier { Value = "key_", Quoted = true })).ToSql(target: null));

    [Fact]
    public void UnquotedIdentifierAliasPrintsAsItsSpelling()
    {
        Assert.Equal("SELECT x AS KEY_", Sql.Select(Sql.Col("x").As(new Identifier { Value = "KEY_" })).ToSql(target: null));
        Assert.Equal("SELECT x AS key_", Sql.Select(Sql.Col("x").As(new Identifier { Value = "KEY_", Text = "key_" })).ToSql(target: null));
    }

    [Fact]
    public void QuotedIdentifierAliasKeepsItsCase() =>
        Assert.Equal("SELECT x AS \"Mixed\"", Sql.Select(Sql.Col("x").As(new Identifier { Value = "Mixed", Quoted = true })).ToSql(target: null));

    [Fact]
    public void AddColumnTakesAnIdentifierAlias() =>
        Assert.Equal("SELECT a, x.y AS \"k\" FROM t",
            Sql.Select("a").AddColumn(Sql.Col("x.y"), new Identifier { Value = "k", Quoted = true }).From("t").ToSql(target: null));

    [Theory]
    [InlineData("LEVEL")]
    [InlineData("EXCEPT")]
    public void UnquotedReservedIdentifierAliasIsRefused(string value) =>
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(new Identifier { Value = value }));

    [Fact]
    public void QuotedReservedIdentifierAliasIsAllowed() =>
        Assert.Equal("SELECT x AS \"LEVEL\"", Sql.Select(Sql.Col("x").As(new Identifier { Value = "LEVEL", Quoted = true })).ToSql(target: null));

    [Fact]
    public void EmptyIdentifierAliasIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(new Identifier { Value = "", Quoted = true }));
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(new Identifier { Value = "" }));
    }

    [Fact]
    public void QuoteInsideQuotedIdentifierAliasIsRefused() =>
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(new Identifier { Value = "a\"b", Quoted = true }));

    [Fact]
    public void NullIdentifierAliasThrowsNamingAlias()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => Sql.Col("x").As((Identifier)null!));
        Assert.Equal("alias", ex.ParamName);
        var ex2 = Assert.Throws<ArgumentNullException>(() => Sql.Select("a").AddColumn(Sql.Col("x"), (Identifier)null!));
        Assert.Equal("alias", ex2.ParamName);
    }

    [Fact]
    public void StarCannotTakeAnIdentifierAlias() =>
        Assert.Throws<ArgumentException>(() => Sql.Star().As(new Identifier { Value = "s", Quoted = true }));

    [Fact]
    public void IdentifierAliasIsCopiedNotShared()
    {
        var alias = new Identifier { Value = "k", Quoted = true };
        var item = Sql.Col("x").As(alias);
        alias.Value = "changed";
        Assert.Equal("k", item.Alias!.Value);
    }
}

/// <summary>A CASE builder is an expression through the implicit conversion, which calls <see cref="CaseBuilder.End"/>.</summary>
public class CaseBuilderConversionTests
{
    private static Expression Cond() => Sql.Col("x").Gt(Sql.Lit(1));

    [Fact]
    public void CaseBuilderPassesAsFunctionArgument() =>
        Assert.Equal("MAX(CASE WHEN x > 1 THEN 1 END)", Sql.Func("MAX", Sql.Case().When(Cond(), Sql.Lit(1))).ToSql(target: null));

    [Fact]
    public void CaseBuilderPassesAsSelectItem() =>
        Assert.Equal("SELECT CASE WHEN x > 1 THEN 1 END FROM t", Sql.Select(Sql.Case().When(Cond(), Sql.Lit(1))).From("t").ToSql());

    [Fact]
    public void ConversionIsTheSameAsEnd()
    {
        Expression converted = Sql.Case().When(Cond(), Sql.Lit(1));
        Assert.Equal(Sql.Case().When(Cond(), Sql.Lit(1)).End().ToSql(target: null), converted.ToSql(target: null));
        Assert.IsType<CaseExpression>(converted);
    }

    [Fact]
    public void BuilderWithoutWhenThrowsAtTheConversion() =>
        Assert.Throws<InvalidOperationException>(() => Sql.Func("MAX", Sql.Case()));

    [Fact]
    public void NullBuilderThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => { Expression e = (CaseBuilder)null!; _ = e; });
    }

    [Fact]
    public void EndStillWorks() => Assert.Equal("CASE WHEN x > 1 THEN 1 END", Sql.Case().When(Cond(), Sql.Lit(1)).End().ToSql(target: null));
}
