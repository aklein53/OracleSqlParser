using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;

namespace SQLScriptDOM.Fluent.IntegrationTests;

/// <summary>
/// The shared schema and row helpers for the SQL Server tests. The schema is created once per container, the first time a test asks for it, and
/// the tests only read it, so every test class sees the same rows.
/// </summary>
public static class SqlServerTestSupport
{
    /// <summary>
    /// Every reserved word the RefusalsSqlServerTests use as an alias, a column and a table. Each gets a table named after it, and <c>dbo.Rw</c> has
    /// a column named after each, so the bracketed control forms run.
    /// </summary>
    public static readonly string[] ReservedSample =
    [
        "SELECT", "FROM", "WHERE", "ORDER", "GROUP", "TABLE", "KEY", "JOIN", "AND", "OR", "NOT", "IS", "IN", "AS", "BY", "CASE", "THEN", "TOP",
        "UNION", "WITH", "VALUES", "INDEX", "FULL", "HAVING", "FETCH", "PERCENT",
    ];

    private static readonly ConditionalWeakTable<SqlServerFixture, Task> Built = new();

    /// <summary>Creates the shared schema on first use for this container, and returns the same task to every later caller.</summary>
    public static Task EnsureSchemaAsync(SqlServerFixture db) => Built.GetValue(db, CreateSchemaAsync);

    private static async Task CreateSchemaAsync(SqlServerFixture db)
    {
        var drops = new List<string> { "DROP TABLE IF EXISTS dbo.Assets", "DROP TABLE IF EXISTS dbo.AssetSites", "DROP TABLE IF EXISTS dbo.T",
            "DROP TABLE IF EXISTS dbo.U", "DROP TABLE IF EXISTS dbo.Rw", "DROP TABLE IF EXISTS dbo.Niladic" };
        drops.AddRange(ReservedSample.Select(w => $"DROP TABLE IF EXISTS dbo.[{w}]"));
        foreach (var sql in drops) await db.ExecuteAsync(sql);
        await db.ExecuteAsync("DROP FUNCTION IF EXISTS dbo.fn");

        await db.ExecuteAsync(
            """
            CREATE TABLE dbo.Assets (AssetID int NOT NULL, Name nvarchar(50) NOT NULL, Category nvarchar(20) NOT NULL, Value int NOT NULL);
            INSERT INTO dbo.Assets VALUES (1, N'Pump', N'A', 100), (2, N'Valve', N'B', 50), (3, N'Motor', N'A', 200), (4, N'Gauge', N'C', 10);
            CREATE TABLE dbo.AssetSites (AssetID int NOT NULL, Site nvarchar(20) NOT NULL, Zone nvarchar(10) NOT NULL);
            INSERT INTO dbo.AssetSites VALUES (1, N'North', N'Z1'), (2, N'North', N'Z2'), (3, N'South', N'Z1'), (4, N'South', N'Z3');
            CREATE TABLE dbo.T (id int NOT NULL, name nvarchar(20) NOT NULL, value int NOT NULL);
            INSERT INTO dbo.T VALUES (1, N'v', 10), (2, N'w', 20), (3, N'v', 30), (4, N'x', 40);
            CREATE TABLE dbo.U (id int NOT NULL, label nvarchar(20) NOT NULL);
            INSERT INTO dbo.U VALUES (1, N'one'), (2, N'two'), (3, N'three'), (9, N'nine');
            """);

        var columns = string.Join(", ", ReservedSample.Select(w => $"[{w}] int"));
        await db.ExecuteAsync($"CREATE TABLE dbo.Rw ({columns}); INSERT INTO dbo.Rw DEFAULT VALUES;");

        // Columns named after the niladic words, with distinct values, so an unquoted read is told apart from the column.
        await db.ExecuteAsync(
            """
            CREATE TABLE dbo.Niladic ([NULL] int NOT NULL, [USER] nvarchar(10) NOT NULL, [CURRENT_USER] nvarchar(10) NOT NULL,
                [SESSION_USER] nvarchar(10) NOT NULL, [SYSTEM_USER] nvarchar(10) NOT NULL);
            INSERT INTO dbo.Niladic VALUES (7, N'col', N'col', N'col', N'col');
            """);
        foreach (var w in ReservedSample) await db.ExecuteAsync($"CREATE TABLE dbo.[{w}] (x int); INSERT INTO dbo.[{w}] VALUES (7);");

        await db.ExecuteAsync("CREATE FUNCTION dbo.fn (@x int) RETURNS int AS BEGIN RETURN @x * 2 END");
    }

    /// <summary>
    /// Runs a query and returns each row as its values joined with <c>|</c>, with NULL written as <c>NULL</c> and numbers and dates in invariant
    /// form. Rows keep the order the server returned them in.
    /// </summary>
    public static async Task<List<string>> RowsAsync(SqlServerFixture db, string sql, params (string Name, object Value)[] parameters)
    {
        await using var c = await db.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            var values = new string[reader.FieldCount];
            for (var i = 0; i < values.Length; i++) values[i] = Format(reader.GetValue(i));
            rows.Add(string.Join("|", values));
        }

        return rows;
    }

    /// <summary>The row text of one value, as <see cref="RowsAsync"/> writes it.</summary>
    public static string Format(object? value) => value switch
    {
        null or DBNull => "NULL",
        DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>The rows in a fixed order, for results the SQL does not order.</summary>
    public static List<string> Sorted(IEnumerable<string> rows) => rows.Order(StringComparer.Ordinal).ToList();
}
