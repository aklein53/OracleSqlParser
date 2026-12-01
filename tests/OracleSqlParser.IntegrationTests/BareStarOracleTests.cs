using OracleSqlParser;
using Xunit;
using Xunit.Abstractions;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// A bare '*' beside other select items, which the parser reports below Oracle 23. Live results, checked by hand with
/// sqlplus on the gvenzl images (these containers are not fixtures in this project; only the Free image is used here):
/// <list type="bullet">
/// <item>Oracle Database 18c XE 18.4.0.0.0: <c>SELECT *, 1 FROM dual</c> ORA-00923; <c>SELECT 1, * FROM dual</c> ORA-00936; <c>SELECT d.*, 1 FROM dual d</c> runs.</item>
/// <item>Oracle Database 21c XE 21.3.0.0.0: the same three results as 18c.</item>
/// <item>Oracle AI Database 26ai Free 23.26.4.0.0 (the Free fixture image): all three run.</item>
/// </list>
/// The gate is Oracle 23 because the parser has no release finer than that.
/// </summary>
[Collection(OracleCollection.Name)]
public class BareStarOracleTests(OracleFixture db, ITestOutputHelper output)
{
    /// <summary>
    /// Statements Oracle 23 Free runs, the single row Oracle returns over <c>dual</c>, and whether the parser reports the
    /// bare star below 23 (a qualified <c>d.*</c> is not gated).
    /// </summary>
    public static TheoryData<string, string[], bool> OracleFreeRuns => new()
    {
        { "SELECT *, 1 FROM dual", new[] { "X", "1" }, true },
        { "SELECT 1, * FROM dual", new[] { "1", "X" }, true },
        { "SELECT d.*, 1 FROM dual d", new[] { "X", "1" }, false },
    };

    [SkippableTheory]
    [MemberData(nameof(OracleFreeRuns))]
    public async Task OracleFreeRunsTheStatement(string sql, string[] expectedRow, bool gatedBelow23)
    {
        db.SkipIfUnavailable();
        Assert.True(SqlParser.Parse(sql).Success, $"the parser rejected:\n{sql}");
        var at19 = SqlParser.Parse(sql, new ParseOptions { OracleVersion = OracleVersion.Oracle19 });
        Assert.Equal(gatedBelow23 ? 1 : 0, at19.Errors.Count);

        await using var c = await db.OpenAppAsync();
        var result = await OracleFixture.QueryAsync(c, sql);
        Assert.Equal(expectedRow, Assert.Single(result.Rows));
    }

    [SkippableFact]
    public async Task OracleFreeBannerIsLogged()
    {
        db.SkipIfUnavailable();
        await using var c = await db.OpenAppAsync();
        var banner = await OracleFixture.QueryAsync(c, "SELECT banner_full FROM v$version WHERE ROWNUM = 1");
        output.WriteLine($"Oracle banner: {banner.Render()}");
        Assert.Single(banner.Rows);
    }
}
