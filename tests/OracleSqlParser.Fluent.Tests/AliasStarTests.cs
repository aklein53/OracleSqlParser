using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>A star cannot take an alias. That is a bad argument, so it is an ArgumentException, not an InvalidOperationException.</summary>
public class AliasStarTests
{
    [Fact]
    public void AliasOnBareStarIsAnArgumentException()
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Star().As("x"));
        Assert.Equal("expression", ex.ParamName);
    }

    [Fact]
    public void AliasOnQualifiedStarIsAnArgumentException() =>
        Assert.Throws<ArgumentException>(() => Sql.Star("e").As("x"));

    [Fact]
    public void AliasOnAColumnStillWorks() => RoundTrip.AssertStatement(Sql.Select(Sql.Col("e.sal").As("pay")), "SELECT e.sal AS pay", OracleVersion.Oracle23);
}
