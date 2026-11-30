using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Floating-point literals stay inside the range Oracle NUMBER literals accept (below 1E126 in magnitude).</summary>
public class LiteralRangeTests
{
    [Theory]
    [InlineData(1E125, "1E+125")]
    [InlineData(9.99E125, "9.99E+125")]
    [InlineData(-9.99E125, "-9.99E+125")]
    public void LargestAcceptedValuesPrint(double value, string printed) =>
        Assert.Equal(printed, Sql.Lit(value).ToSql());

    [Theory]
    [InlineData(1E126)]
    [InlineData(-1E126)]
    [InlineData(double.MaxValue)]
    [InlineData(double.MinValue)]
    public void MagnitudeOfOneE126OrMoreThrows(double value)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(value));
        Assert.Equal("value", ex.ParamName);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NaNAndInfinityThrow(double value) => Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(value));

    [Theory]
    [InlineData(1E-131)]
    [InlineData(1E-300)]
    public void SmallValuesAreNotRefused(double value) => Assert.NotNull(Sql.Lit(value));
}
