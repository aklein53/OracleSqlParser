using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit;

// One SQL Server container at a time: the 2019 and 2022 collections would otherwise start in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SQLScriptDOM.Fluent.IntegrationTests;

[CollectionDefinition(SqlServer2019Collection.Name)]
public class SqlServer2019Collection : ICollectionFixture<SqlServer2019Fixture>
{
    public const string Name = "SqlServer2019";
}

[CollectionDefinition(SqlServer2022Collection.Name)]
public class SqlServer2022Collection : ICollectionFixture<SqlServer2022Fixture>
{
    public const string Name = "SqlServer2022";
}

public sealed class SqlServer2019Fixture() : SqlServerFixture("mcr.microsoft.com/mssql/server:2019-latest");

public sealed class SqlServer2022Fixture() : SqlServerFixture("mcr.microsoft.com/mssql/server:2022-latest");

/// <summary>
/// One SQL Server container per fixture (per collection) for the test run. If Docker is unavailable or the container does not
/// become ready, <see cref="SkipReason"/> is set and tests skip, unless <see cref="RequiredEnvVar"/> is "true", which fails them.
/// </summary>
public abstract class SqlServerFixture : IAsyncLifetime
{
    /// <summary>Set to <c>true</c> (CI does) to fail instead of skip when SQL Server is unavailable, so a broken container cannot pass as green.</summary>
    public const string RequiredEnvVar = "SQLSERVER_TESTS_REQUIRED";

    /// <summary>Overrides the container readiness timeout (default 8 minutes; the amd64 images are slow under emulation on Apple Silicon).</summary>
    public const string TimeoutEnvVar = "SQLSERVER_TEST_STARTUP_TIMEOUT_SECONDS";

    private const string SaPassword = "Strong_Pw_123!";
    private readonly string _image;
    private MsSqlContainer? _container;
    private string _server = "";

    protected SqlServerFixture(string image) => _image = image;

    /// <summary>The image this fixture runs, for example mcr.microsoft.com/mssql/server:2019-latest.</summary>
    public string Image => _image;

    public string? SkipReason { get; private set; }
    public TimeSpan StartupTime { get; private set; }

    private static TimeSpan StartupTimeout() =>
        int.TryParse(Environment.GetEnvironmentVariable(TimeoutEnvVar), out var secs) && secs > 0
            ? TimeSpan.FromSeconds(secs)
            : TimeSpan.FromMinutes(8);

    public async Task InitializeAsync()
    {
        var sw = Stopwatch.StartNew();
        var timeout = StartupTimeout();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            _container = new MsSqlBuilder(_image).WithPassword(SaPassword).Build();
            await _container.StartAsync(cts.Token).WaitAsync(cts.Token);
            _server = $"{_container.Hostname},{_container.GetMappedPublicPort(1433)}";
            await using var probe = await OpenAsync(cts.Token);
        }
        catch (Exception e)
        {
            SkipReason = cts.IsCancellationRequested
                ? $"SQL Server container ({_image}) did not become ready within {timeout.TotalSeconds:F0}s (override with {TimeoutEnvVar}); tests skipped."
                : $"SQL Server container ({_image}) could not be started; is Docker running? {e.GetType().Name}: {e.Message}";
            try { if (_container != null) await _container.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(60)); } catch { }
            _container = null;
        }
        StartupTime = sw.Elapsed;
        Console.Error.WriteLine($"[SqlServerFixture {_image}] startup: {StartupTime.TotalSeconds:F1}s, skip={SkipReason ?? "no"}");
    }

    public async Task DisposeAsync()
    {
        if (_container != null) await _container.DisposeAsync();
    }

    /// <summary>Fails when the fixture is required and unavailable, otherwise skips the calling test.</summary>
    public void SkipIfUnavailable()
    {
        if (SkipReason != null && string.Equals(Environment.GetEnvironmentVariable(RequiredEnvVar), "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{RequiredEnvVar}=true but SQL Server is unavailable: {SkipReason}");
        Skip.If(SkipReason != null, SkipReason);
    }

    private string ConnectionString(string database) =>
        $"Server={_server};Database={database};User Id=sa;Password={SaPassword};TrustServerCertificate=True;Encrypt=False;Connect Timeout=60;Pooling=false";

    /// <summary>Opens a connection to master as sa.</summary>
    public Task<SqlConnection> OpenAsync(CancellationToken ct = default) => OpenAsync("master", ct);

    public async Task<SqlConnection> OpenAsync(string database, CancellationToken ct = default)
    {
        var c = new SqlConnection(ConnectionString(database));
        try
        {
            await c.OpenAsync(ct);
            return c;
        }
        catch
        {
            await c.DisposeAsync();
            throw;
        }
    }

    /// <summary>Runs a batch that returns no rows. Throws <see cref="SqlException"/> on error.</summary>
    public async Task ExecuteAsync(string sql, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Runs a query and returns the first column of the first row (null for SQL NULL, or when there are no rows).</summary>
    public async Task<object?> ScalarAsync(string sql, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is DBNull ? null : value;
    }

    /// <summary>
    /// Runs the SQL as a batch on a fresh connection to master and returns the SQL Server error number, or null if it succeeded.
    /// A connection-level failure (not a SQL Server error) is rethrown rather than reported as a number.
    /// </summary>
    public async Task<int?> ErrorNumberOf(string sql, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        try
        {
            await cmd.ExecuteNonQueryAsync(ct);
            return null;
        }
        catch (SqlException e)
        {
            return e.Number;
        }
    }
}
