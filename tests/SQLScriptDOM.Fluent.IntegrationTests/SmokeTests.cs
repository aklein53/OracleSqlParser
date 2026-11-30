using Xunit;

namespace SQLScriptDOM.Fluent.IntegrationTests;

/// <summary>
/// Proves the containers run and that each one is the server version it claims to be. GREATEST exists only from SQL Server 2022,
/// so on 2019 it fails with error 195 ("not a recognized built-in function name"); on 2022 it succeeds.
/// </summary>
[Collection(SqlServer2019Collection.Name)]
public class SmokeSqlServer2019Tests(SqlServer2019Fixture db)
{
    [SkippableFact]
    public async Task Select1_returns_1()
    {
        db.SkipIfUnavailable();
        Assert.Equal(1, await db.ScalarAsync("SELECT 1"));
    }

    [SkippableFact]
    public async Task Greatest_is_not_a_builtin_on_2019()
    {
        db.SkipIfUnavailable();
        Assert.Equal(195, await db.ErrorNumberOf("SELECT GREATEST(1, 2)"));
    }
}

[Collection(SqlServer2022Collection.Name)]
public class SmokeSqlServer2022Tests(SqlServer2022Fixture db)
{
    [SkippableFact]
    public async Task Select1_returns_1()
    {
        db.SkipIfUnavailable();
        Assert.Equal(1, await db.ScalarAsync("SELECT 1"));
    }

    [SkippableFact]
    public async Task Greatest_is_a_builtin_on_2022()
    {
        db.SkipIfUnavailable();
        Assert.Null(await db.ErrorNumberOf("SELECT GREATEST(1, 2)"));
    }
}
