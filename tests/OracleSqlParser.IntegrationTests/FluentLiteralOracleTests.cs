using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// Date and time literals built by <c>Sql.Lit</c>, run on Oracle. Each one is printed back with TO_CHAR, so the test checks
/// that Oracle reads the value that was meant, not only that the SQL parses.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentLiteralOracleTests(OracleFixture db)
{
    [SkippableFact]
    public async Task DateAndTimestampLiteralsKeepTheirValueOnOracle()
    {
        db.SkipIfUnavailable();
        var at = new DateTime(2024, 3, 15, 14, 30, 5).AddTicks(1234567);
        var query = Sql.Select(
                Sql.Func("TO_CHAR", Sql.Lit(new DateOnly(2024, 3, 15)), Sql.Lit("YYYY-MM-DD HH24:MI:SS")).As("d"),
                Sql.Func("TO_CHAR", Sql.Lit(DateOnly.MinValue), Sql.Lit("YYYY-MM-DD")).As("dmin"),
                Sql.Func("TO_CHAR", Sql.Lit(at), Sql.Lit("YYYY-MM-DD HH24:MI:SS.FF7")).As("ts"),
                Sql.Func("TO_CHAR", Sql.Lit(DateTime.MaxValue), Sql.Lit("YYYY-MM-DD HH24:MI:SS.FF7")).As("tsmax"),
                Sql.Func("TO_CHAR", Sql.Lit(new DateTimeOffset(at, new TimeSpan(-5, -30, 0))), Sql.Lit("YYYY-MM-DD HH24:MI:SS.FF7 TZH:TZM")).As("tz"))
            .From("dual");

        await using var c = await db.OpenAppAsync();
        var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));

        Assert.Equal(
            ["2024-03-15 00:00:00", "0001-01-01", "2024-03-15 14:30:05.1234567", "9999-12-31 23:59:59.9999999", "2024-03-15 14:30:05.1234567 -05:30"],
            result.Rows.Single());
    }

    /// <summary>The float overload prints the shortest form Oracle reads back as the same value; the char overload is a string literal.</summary>
    [SkippableFact]
    public async Task FloatAndCharLiteralsKeepTheirValueOnOracle()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select(
                Sql.Func("TO_CHAR", Sql.Lit(0.1f), Sql.Lit("FM990.999999")).As("a"),
                Sql.Func("TO_CHAR", Sql.Lit(-2.5f), Sql.Lit("FM990.999999")).As("b"),
                Sql.Func("TO_CHAR", Sql.Lit(1e-5f), Sql.Lit("FM990.999999")).As("c"),
                Sql.Lit('Y').As("d"),
                Sql.Lit('\'').As("e"))
            .From("dual");

        await using var c = await db.OpenAppAsync();
        var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));

        Assert.Equal(["0.1", "-2.5", "0.00001", "Y", "'"], result.Rows.Single());
    }

    /// <summary>
    /// The float overload at the extremes: the smallest subnormal, the largest finite value, 1E20, negative zero and the smallest
    /// normal. Oracle reads each printed literal, and TO_CHAR in scientific form gives the value back, which must equal the float.
    /// </summary>
    [SkippableTheory]
    [InlineData(1e-45f)]
    [InlineData(float.MaxValue)]
    [InlineData(1e20f)]
    [InlineData(-0f)]
    [InlineData(1.17549435E-38f)]
    public async Task FloatLiteralAtTheExtremesReadsBackOnOracle(float value)
    {
        db.SkipIfUnavailable();
        var literal = Sql.Lit(value).ToSql(target: OracleVersion.Oracle19);
        var query = Sql.Select(Sql.Func("TO_CHAR", Sql.Expr(literal), Sql.Lit("FM9.99999999999999999999999999999999999999EEEE")).As("v"))
            .From("dual");

        await using var c = await db.OpenAppAsync();
        var result = await OracleFixture.QueryAsync(c, query.ToSql(target: OracleVersion.Oracle19));

        var text = result.Rows.Single()[0];
        var read = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(value, (float)read);
    }
}
