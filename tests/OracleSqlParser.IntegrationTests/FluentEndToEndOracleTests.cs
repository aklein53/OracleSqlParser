using System.Data;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// End-to-end Fluent scenarios. Each test builds SQL with OracleSqlParser.Fluent the way an application would, prints it for
/// Oracle 19c, runs it on Oracle with bind values, and checks the exact rows in (or read back from) the tables. Every test
/// gets its own small schema (tables prefixed <c>fe_</c>) and drops it afterwards.
/// </summary>
[Collection(OracleCollection.Name)]
public class FluentEndToEndOracleTests(OracleFixture db)
{
    private static readonly string[] Tables =
    [
        "fe_customer", "fe_order", "fe_order_line", "fe_cust_feed", "fe_archive", "fe_event",
    ];

    private static readonly string[] Setup =
    [
        "CREATE TABLE fe_customer (tenant NUMBER, cust_id NUMBER, name VARCHAR2(30), region VARCHAR2(10))",
        "CREATE TABLE fe_order (tenant NUMBER, order_id NUMBER, cust_id NUMBER, placed DATE, status VARCHAR2(1), total NUMBER)",
        "CREATE TABLE fe_order_line (tenant NUMBER, order_id NUMBER, line_no NUMBER, sku VARCHAR2(10), qty NUMBER, price NUMBER)",
        "CREATE TABLE fe_cust_feed (tenant NUMBER, cust_id NUMBER, name VARCHAR2(30), region VARCHAR2(10))",
        "CREATE TABLE fe_archive (tenant NUMBER, order_id NUMBER, status VARCHAR2(1))",
        "CREATE TABLE fe_event (tenant NUMBER, evt_id NUMBER, happened_at TIMESTAMP)",

        "INSERT INTO fe_customer VALUES (1, 1, 'Ann', 'EU')",
        "INSERT INTO fe_customer VALUES (1, 2, 'Ben', 'US')",
        "INSERT INTO fe_customer VALUES (1, 3, 'Cy', 'EU')",
        "INSERT INTO fe_customer VALUES (2, 1, 'Dee', 'EU')",
        "INSERT INTO fe_customer VALUES (2, 4, 'Eve', 'US')",

        "INSERT INTO fe_order VALUES (1, 101, 1, DATE '2024-01-05', 'O', 50)",
        "INSERT INTO fe_order VALUES (1, 102, 1, DATE '2024-02-10', 'C', 75)",
        "INSERT INTO fe_order VALUES (1, 103, 2, DATE '2024-02-11', 'O', 20)",
        "INSERT INTO fe_order VALUES (1, 104, 3, DATE '2024-03-01', 'O', 90)",
        "INSERT INTO fe_order VALUES (1, 105, 3, DATE '2024-03-15', 'C', 35)",
        "INSERT INTO fe_order VALUES (1, 106, 2, DATE '2024-03-20', 'O', 60)",
        "INSERT INTO fe_order VALUES (2, 201, 1, DATE '2024-01-07', 'O', 999)",
        "INSERT INTO fe_order VALUES (2, 202, 4, DATE '2024-02-01', 'C', 10)",

        "INSERT INTO fe_order_line VALUES (1, 101, 1, 'PEN', 2, 5)",
        "INSERT INTO fe_order_line VALUES (1, 101, 2, 'INK', 1, 40)",
        "INSERT INTO fe_order_line VALUES (1, 102, 1, 'PAD', 3, 25)",
        "INSERT INTO fe_order_line VALUES (1, 103, 1, 'PEN', 4, 5)",
        "INSERT INTO fe_order_line VALUES (1, 104, 1, 'DESK', 1, 90)",
        "INSERT INTO fe_order_line VALUES (1, 105, 1, 'PEN', 1, 5)",
        "INSERT INTO fe_order_line VALUES (1, 105, 2, 'INK', 1, 30)",
        "INSERT INTO fe_order_line VALUES (1, 106, 1, 'PAD', 2, 25)",
        "INSERT INTO fe_order_line VALUES (1, 106, 2, 'PEN', 1, 5)",
        "INSERT INTO fe_order_line VALUES (2, 201, 1, 'PEN', 100, 5)",

        "INSERT INTO fe_cust_feed VALUES (1, 1, 'Ann B', 'EU')",
        "INSERT INTO fe_cust_feed VALUES (1, 2, 'Benjamin', 'DE')",
        "INSERT INTO fe_cust_feed VALUES (1, 3, 'Cy', 'GONE')",
        "INSERT INTO fe_cust_feed VALUES (1, 9, 'Zed', 'EU')",
        "INSERT INTO fe_cust_feed VALUES (1, 10, 'Old', 'GONE')",
        "INSERT INTO fe_cust_feed VALUES (2, 1, 'Dee2', 'EU')",

        "INSERT INTO fe_event VALUES (1, 1, TIMESTAMP '2024-03-15 14:29:59.999999')",
        "INSERT INTO fe_event VALUES (1, 2, TIMESTAMP '2024-03-15 14:30:00')",
        "INSERT INTO fe_event VALUES (1, 3, TIMESTAMP '2024-03-15 14:30:00.000001')",
        "INSERT INTO fe_event VALUES (1, 4, TIMESTAMP '2024-03-16 00:00:00')",
        "INSERT INTO fe_event VALUES (1, 5, TIMESTAMP '2024-03-14 23:59:59')",
        "INSERT INTO fe_event VALUES (2, 6, TIMESTAMP '2024-03-15 15:00:00')",
        "COMMIT",
    ];

    [SkippableFact]
    public async Task PagedQueryWithBindsReturnsEachPage()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("o.order_id")
            .From("fe_order", "o")
            .Join("fe_customer", "c", Sql.Col("c.tenant").Eq(Sql.Col("o.tenant")).And(Sql.Col("c.cust_id").Eq(Sql.Col("o.cust_id"))))
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("c.region").Eq(Sql.Bind("region"))))
            .OrderByDesc("o.placed")
            .OrderBy("o.order_id")
            .Offset(Sql.Bind("off"))
            .FetchFirst(Sql.Bind("n"));
        var sql = query.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "SELECT o.order_id FROM fe_order o JOIN fe_customer c ON c.tenant = o.tenant AND c.cust_id = o.cust_id " +
            "WHERE o.tenant = :tenant AND c.region = :region ORDER BY o.placed DESC, o.order_id OFFSET :off ROWS FETCH FIRST :n ROWS ONLY",
            sql);

        await WithShop(async c =>
        {
            // Tenant 1, EU customers (1 and 3): orders 105 (Mar 15), 104 (Mar 1), 102 (Feb 10), 101 (Jan 5).
            var first = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1), ("region", "EU"), ("off", 0), ("n", 2)));
            Assert.Equal([["105"], ["104"]], first.Rows);
            var second = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1), ("region", "EU"), ("off", 2), ("n", 2)));
            Assert.Equal([["102"], ["101"]], second.Rows);
        });
    }

    [SkippableFact]
    public async Task ParsedOrConditionStaysGroupedWhenTenantFilterIsAdded()
    {
        db.SkipIfUnavailable();
        // The statement as an application would have written it, parsed from text.
        var app = (SelectStatement)SqlParser.ParseStatement("SELECT o.order_id FROM fe_order o WHERE o.status = 'O' OR o.total > 80 ORDER BY o.order_id");
        app.AndWhere(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")));
        var sql = app.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "SELECT o.order_id FROM fe_order o WHERE (o.status = 'O' OR o.total > 80) AND o.tenant = :tenant ORDER BY o.order_id",
            sql);

        await WithShop(async c =>
        {
            // Tenant 1 open orders are 101, 103, 104, 106; 104 also matches total > 80. Tenant 2's order 201 is open too, so
            // an ungrouped "status = 'O' OR (total > 80 AND tenant = :tenant)" would return it. It must not appear.
            var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
            Assert.Equal([["101"], ["103"], ["104"], ["106"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task CteFilterSelectsCustomersWithLargeOrders()
    {
        db.SkipIfUnavailable();
        var large = Sql.Select("o.cust_id")
            .From("fe_order", "o")
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("o.total").Ge(Sql.Lit(75))));
        var query = Sql.Select("c.cust_id", "c.name")
            .From("fe_customer", "c")
            .Where(Sql.Col("c.tenant").Eq(Sql.Bind("tenant")))
            .AndWhere(Sql.Col("c.cust_id").In(Sql.Select("b.cust_id").From("fe_large", "b")))
            .OrderBy("c.cust_id")
            .With("fe_large", large);
        var sql = query.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "WITH fe_large AS (SELECT o.cust_id FROM fe_order o WHERE o.tenant = :tenant AND o.total >= 75) " +
            "SELECT c.cust_id, c.name FROM fe_customer c WHERE c.tenant = :tenant AND c.cust_id IN (SELECT b.cust_id FROM fe_large b) " +
            "ORDER BY c.cust_id",
            sql);

        await WithShop(async c =>
        {
            // Orders of 75 or more in tenant 1: 102 (customer 1) and 104 (customer 3).
            var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
            Assert.Equal([["1", "Ann"], ["3", "Cy"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task GroupByHavingAndDistinctCountFiltersGroups()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("o.cust_id")
            .AddColumn(Sql.Func("COUNT", Sql.Star()), "lines")
            .AddColumn(Sql.Func("COUNT", Sql.Col("l.sku")).Distinct(), "skus")
            .From("fe_order", "o")
            .Join("fe_order_line", "l", Sql.Col("l.tenant").Eq(Sql.Col("o.tenant")).And(Sql.Col("l.order_id").Eq(Sql.Col("o.order_id"))))
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")))
            .GroupBy("o.cust_id")
            .Having(Sql.Func("COUNT", Sql.Star()).Ge(Sql.Lit(2)))
            .AndHaving(Sql.Func("COUNT", Sql.Col("l.sku")).Distinct().Lt(Sql.Func("COUNT", Sql.Star())))
            .OrderBy("o.cust_id");
        var sql = query.ToSql(target: OracleVersion.Oracle19);

        await WithShop(async c =>
        {
            Assert.Equal(
                "SELECT o.cust_id, COUNT(*) AS lines, COUNT(DISTINCT l.sku) AS skus FROM fe_order o JOIN fe_order_line l ON l.tenant = o.tenant AND l.order_id = o.order_id " +
                "WHERE o.tenant = :tenant GROUP BY o.cust_id HAVING COUNT(*) >= 2 AND COUNT(DISTINCT l.sku) < COUNT(*) ORDER BY o.cust_id",
                sql);
            // Tenant 1 line counts per customer: customer 1 has 3 lines (PEN, INK, PAD), customer 2 has 3 lines with 2 distinct
            // SKUs (PEN, PAD, PEN), customer 3 has 3 lines (DESK, PEN, INK). Only customer 2 has repeated SKUs. Tenant 2's line
            // for customer 1 is excluded by the tenant filter; with it, customer 1 would have 4 lines and 3 SKUs.
            var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
            Assert.Equal([["2", "3", "2"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task RowNumberPicksLatestOrderPerCustomer()
    {
        db.SkipIfUnavailable();
        var ranked = Sql.Select("o.cust_id", "o.order_id")
            .AddColumn(
                Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("o.cust_id").OrderByDesc("o.placed").OrderByDesc("o.order_id")),
                "rn")
            .From("fe_order", "o")
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")));
        var latest = Sql.Select("x.cust_id", "x.order_id")
            .From(ranked, "x")
            .Where(Sql.Col("x.rn").Eq(Sql.Lit(1)))
            .OrderBy("x.cust_id");
        var sql = latest.ToSql(target: OracleVersion.Oracle19);

        await WithShop(async c =>
        {
            Assert.Equal(
                "SELECT x.cust_id, x.order_id FROM (SELECT o.cust_id, o.order_id, ROW_NUMBER() OVER (PARTITION BY o.cust_id ORDER BY o.placed DESC, o.order_id DESC) AS rn " +
                "FROM fe_order o WHERE o.tenant = :tenant) x WHERE x.rn = 1 ORDER BY x.cust_id",
                sql);
            // Latest order by placed date: customer 1 has 102 (Feb 10) over 101, customer 2 has 106 (Mar 20) over 103,
            // customer 3 has 105 (Mar 15) over 104.
            var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
            Assert.Equal([["1", "102"], ["2", "106"], ["3", "105"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task InsertValuesWithBindsAddsTheRow()
    {
        db.SkipIfUnavailable();
        var insert = Sql.InsertInto("fe_customer")
            .Columns("tenant", "cust_id", "name", "region")
            .Values(Sql.Bind("tenant"), Sql.Bind("cust_id"), Sql.Bind("cust_name"), Sql.Bind("region"));
        var sql = insert.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("INSERT INTO fe_customer (tenant, cust_id, name, region) VALUES (:tenant, :cust_id, :cust_name, :region)", sql);

        await WithShop(async c =>
        {
            var affected = await Exec(c, sql, Binds(("tenant", 1), ("cust_id", 4), ("cust_name", "Dot"), ("region", "US")));
            Assert.Equal(1, affected);
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, cust_id, name, region FROM fe_customer ORDER BY tenant, cust_id");
            Assert.Equal(
                [["1", "1", "Ann", "EU"], ["1", "2", "Ben", "US"], ["1", "3", "Cy", "EU"], ["1", "4", "Dot", "US"], ["2", "1", "Dee", "EU"], ["2", "4", "Eve", "US"]],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task InsertSelectCopiesOnlyTheRequestedTenantsRows()
    {
        db.SkipIfUnavailable();
        var insert = Sql.InsertInto("fe_archive")
            .Columns("tenant", "order_id", "status")
            .Query(Sql.Select("o.tenant", "o.order_id", "o.status")
                .From("fe_order", "o")
                .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("o.status").Eq(Sql.Bind("status")))));
        var sql = insert.ToSql(target: OracleVersion.Oracle19);

        await WithShop(async c =>
        {
            Assert.Equal(
                "INSERT INTO fe_archive (tenant, order_id, status) SELECT o.tenant, o.order_id, o.status FROM fe_order o WHERE o.tenant = :tenant AND o.status = :status",
                sql);
            var affected = await Exec(c, sql, Binds(("tenant", 1), ("status", "C")));
            Assert.Equal(2, affected);
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, order_id, status FROM fe_archive ORDER BY order_id");
            Assert.Equal([["1", "102", "C"], ["1", "105", "C"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task UpdateSetTwiceKeepsTheLastValueAndWhereFiltersRows()
    {
        db.SkipIfUnavailable();
        var update = Sql.Update("fe_order")
            .Set("status", Sql.Lit("X"))
            .Set("status", Sql.Lit("P"))
            .Set("total", Sql.Col("total").Plus(Sql.Bind("bump")))
            .Where(Sql.Col("tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("status").Eq(Sql.Lit("O"))));
        var sql = update.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("UPDATE fe_order SET status = 'P', total = total + :bump WHERE tenant = :tenant AND status = 'O'", sql);

        await WithShop(async c =>
        {
            var affected = await Exec(c, sql, Binds(("tenant", 1), ("bump", 10)));
            Assert.Equal(4, affected);
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, order_id, status, total FROM fe_order ORDER BY tenant, order_id");
            Assert.Equal(
                [
                    ["1", "101", "P", "60"], ["1", "102", "C", "75"], ["1", "103", "P", "30"], ["1", "104", "P", "100"],
                    ["1", "105", "C", "35"], ["1", "106", "P", "70"], ["2", "201", "O", "999"], ["2", "202", "C", "10"],
                ],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task DeleteWithInSubqueryRemovesLinesOfClosedOrders()
    {
        db.SkipIfUnavailable();
        var delete = Sql.DeleteFrom("fe_order_line", "l")
            .Where(Sql.Col("l.tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("l.order_id").In(
                Sql.Select("o.order_id")
                    .From("fe_order", "o")
                    .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("o.status").Eq(Sql.Lit("C")))))));
        var sql = delete.ToSql(target: OracleVersion.Oracle19);

        await WithShop(async c =>
        {
            Assert.Equal(
                "DELETE FROM fe_order_line l WHERE l.tenant = :tenant AND l.order_id IN (SELECT o.order_id FROM fe_order o WHERE o.tenant = :tenant AND o.status = 'C')",
                sql);
            // Closed tenant 1 orders are 102 (one line) and 105 (two lines).
            var affected = await Exec(c, sql, Binds(("tenant", 1)));
            Assert.Equal(3, affected);
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, order_id, line_no FROM fe_order_line ORDER BY tenant, order_id, line_no");
            Assert.Equal(
                [["1", "101", "1"], ["1", "101", "2"], ["1", "103", "1"], ["1", "104", "1"], ["1", "106", "1"], ["1", "106", "2"], ["2", "201", "1"]],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task DeleteWithCorrelatedExistsRemovesLinesOfOpenOrders()
    {
        db.SkipIfUnavailable();
        var delete = Sql.DeleteFrom("fe_order_line", "l")
            .Where(Sql.Col("l.tenant").Eq(Sql.Bind("tenant")).And(Sql.Exists(
                Sql.Select("o.order_id")
                    .From("fe_order", "o")
                    .Where(Sql.Col("o.tenant").Eq(Sql.Col("l.tenant"))
                        .And(Sql.Col("o.order_id").Eq(Sql.Col("l.order_id")))
                        .And(Sql.Col("o.status").Eq(Sql.Bind("status")))))));
        var sql = delete.ToSql(target: OracleVersion.Oracle19);

        await WithShop(async c =>
        {
            Assert.Equal(
                "DELETE FROM fe_order_line l WHERE l.tenant = :tenant AND EXISTS (SELECT o.order_id FROM fe_order o WHERE o.tenant = l.tenant AND o.order_id = l.order_id AND o.status = :status)",
                sql);
            // Open tenant 1 orders 101 (two lines), 103, 104 and 106 (two lines) lose their lines: six rows.
            var affected = await Exec(c, sql, Binds(("tenant", 1), ("status", "O")));
            Assert.Equal(6, affected);
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, order_id, line_no FROM fe_order_line ORDER BY tenant, order_id, line_no");
            Assert.Equal([["1", "102", "1"], ["1", "105", "1"], ["1", "105", "2"], ["2", "201", "1"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task MergeUpsertAppliesMatchedWhereDeleteWhereAndNotMatchedWhere()
    {
        db.SkipIfUnavailable();
        var merge = Sql.MergeInto("fe_customer", "c")
            .Using("fe_cust_feed", "f")
            .On(Sql.Col("c.tenant").Eq(Sql.Col("f.tenant")).And(Sql.Col("c.cust_id").Eq(Sql.Col("f.cust_id"))))
            .WhenMatchedUpdate(("name", Sql.Col("f.name")), ("region", Sql.Col("f.region")))
            .WhenMatchedUpdateWhere(Sql.Col("f.region").Ne(Sql.Col("c.region")))
            .WhenMatchedDeleteWhere(Sql.Col("c.region").Eq(Sql.Lit("GONE")))
            .WhenNotMatchedInsert(
                ["tenant", "cust_id", "name", "region"],
                [Sql.Col("f.tenant"), Sql.Col("f.cust_id"), Sql.Col("f.name"), Sql.Col("f.region")])
            .WhenNotMatchedWhere(Sql.Col("f.region").Ne(Sql.Lit("GONE")));
        var sql = merge.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "MERGE INTO fe_customer c USING fe_cust_feed f ON (c.tenant = f.tenant AND c.cust_id = f.cust_id) " +
            "WHEN MATCHED THEN UPDATE SET name = f.name, region = f.region WHERE f.region <> c.region DELETE WHERE c.region = 'GONE' " +
            "WHEN NOT MATCHED THEN INSERT (tenant, cust_id, name, region) VALUES (f.tenant, f.cust_id, f.name, f.region) WHERE f.region <> 'GONE'",
            sql);

        await WithShop(async c =>
        {
            await Exec(c, sql);
            // Ann: same region, so the WHERE skips the update. Benjamin: region changes, so he is updated. Cy: updated to GONE,
            // then the DELETE WHERE sees the new region and deletes her. Zed is new and kept; Old is new with GONE and skipped.
            // Tenant 2's Dee has the same region, so she is left alone.
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, cust_id, name, region FROM fe_customer ORDER BY tenant, cust_id");
            Assert.Equal(
                [["1", "1", "Ann", "EU"], ["1", "2", "Benjamin", "DE"], ["1", "9", "Zed", "EU"], ["2", "1", "Dee", "EU"], ["2", "4", "Eve", "US"]],
                result.Rows);
        });
    }

    [SkippableFact]
    public async Task DateOnlyLiteralSelectsRowsOfADateColumn()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("o.order_id")
            .From("fe_order", "o")
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant"))
                .And(Sql.Col("o.placed").Ge(Sql.Lit(new DateOnly(2024, 2, 10))))
                .And(Sql.Col("o.placed").Lt(Sql.Lit(new DateOnly(2024, 3, 1)))))
            .OrderBy("o.order_id");
        var sql = query.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "SELECT o.order_id FROM fe_order o WHERE o.tenant = :tenant AND o.placed >= DATE '2024-02-10' AND o.placed < DATE '2024-03-01' ORDER BY o.order_id",
            sql);

        await WithShop(async c =>
        {
            // Placed from Feb 10 up to, not including, Mar 1: 102 (Feb 10) and 103 (Feb 11). 104 is on Mar 1.
            var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
            Assert.Equal([["102"], ["103"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task DateTimeLiteralSelectsRowsOfATimestampColumn()
    {
        db.SkipIfUnavailable();
        var window = Sql.Select("e.evt_id")
            .From("fe_event", "e")
            .Where(Sql.Col("e.tenant").Eq(Sql.Bind("tenant"))
                .And(Sql.Col("e.happened_at").Ge(Sql.Lit(new DateTime(2024, 3, 15, 14, 30, 0))))
                .And(Sql.Col("e.happened_at").Lt(Sql.Lit(new DateTime(2024, 3, 16)))))
            .OrderBy("e.evt_id");
        var windowSql = window.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "SELECT e.evt_id FROM fe_event e WHERE e.tenant = :tenant AND e.happened_at >= TIMESTAMP '2024-03-15 14:30:00' " +
            "AND e.happened_at < TIMESTAMP '2024-03-16 00:00:00' ORDER BY e.evt_id",
            windowSql);

        // Ten ticks is one microsecond; the literal must keep it, so the event at .000001 is in and the one at .999999 before is out.
        var fraction = Sql.Select("e.evt_id")
            .From("fe_event", "e")
            .Where(Sql.Col("e.tenant").Eq(Sql.Bind("tenant"))
                .And(Sql.Col("e.happened_at").Ge(Sql.Lit(new DateTime(2024, 3, 15, 14, 30, 0).AddTicks(10))))
                .And(Sql.Col("e.happened_at").Lt(Sql.Lit(new DateTime(2024, 3, 16)))))
            .OrderBy("e.evt_id");
        var fractionSql = fraction.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "SELECT e.evt_id FROM fe_event e WHERE e.tenant = :tenant AND e.happened_at >= TIMESTAMP '2024-03-15 14:30:00.000001' " +
            "AND e.happened_at < TIMESTAMP '2024-03-16 00:00:00' ORDER BY e.evt_id",
            fractionSql);

        await WithShop(async c =>
        {
            // Tenant 1 events from 14:30:00 up to midnight: events 2 and 3. Event 4 is at midnight and excluded by <.
            var result = await OracleFixture.QueryAsync(c, windowSql, Binds(("tenant", 1)));
            Assert.Equal([["2"], ["3"]], result.Rows);
            var precise = await OracleFixture.QueryAsync(c, fractionSql, Binds(("tenant", 1)));
            Assert.Equal([["3"]], precise.Rows);
        });
    }

    [SkippableFact]
    public async Task ForUpdateSkipLockedReturnsOnlyUnlockedRows()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("o.order_id")
            .From("fe_order", "o")
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")))
            .OrderBy("o.order_id")
            .ForUpdateOf("o.order_id")
            .SkipLocked();
        var sql = query.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("SELECT o.order_id FROM fe_order o WHERE o.tenant = :tenant ORDER BY o.order_id FOR UPDATE OF o.order_id SKIP LOCKED", sql);

        await WithShop(async c =>
        {
            await using var holder = await db.OpenAppAsync();
            var holderTx = await holder.BeginTransactionAsync();
            var tx = await c.BeginTransactionAsync();
            try
            {
                // Another session holds order 102, the one row of tenant 1 that SKIP LOCKED should leave out.
                await OracleFixture.QueryAsync(holder, "SELECT order_id FROM fe_order WHERE order_id = 102 FOR UPDATE");
                var result = await OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1)));
                Assert.Equal([["101"], ["103"], ["104"], ["105"], ["106"]], result.Rows);
            }
            finally
            {
                await tx.RollbackAsync();
                await holderTx.RollbackAsync();
            }
        });
    }

    [SkippableFact]
    public async Task ForUpdateWaitZeroFailsOnALockedRow()
    {
        db.SkipIfUnavailable();
        var query = Sql.Select("o.order_id")
            .From("fe_order", "o")
            .Where(Sql.Col("o.tenant").Eq(Sql.Bind("tenant")))
            .OrderBy("o.order_id")
            .ForUpdateOf("o.order_id")
            .Wait(0);
        var sql = query.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("SELECT o.order_id FROM fe_order o WHERE o.tenant = :tenant ORDER BY o.order_id FOR UPDATE OF o.order_id WAIT 0", sql);

        await WithShop(async c =>
        {
            await using var holder = await db.OpenAppAsync();
            var holderTx = await holder.BeginTransactionAsync();
            var tx = await c.BeginTransactionAsync();
            try
            {
                await OracleFixture.QueryAsync(holder, "SELECT order_id FROM fe_order WHERE order_id = 102 FOR UPDATE");
                // WAIT 0 does not wait: it behaves like NOWAIT, so the locked row fails at once with ORA-00054 (not ORA-30006).
                var ex = await Assert.ThrowsAsync<OracleException>(() => OracleFixture.QueryAsync(c, sql, Binds(("tenant", 1))));
                Assert.Equal(54, ex.Number);
            }
            finally
            {
                await tx.RollbackAsync();
                await holderTx.RollbackAsync();
            }
        });
    }

    [SkippableFact]
    public async Task UpdateReturningFillsOutputParameters()
    {
        db.SkipIfUnavailable();
        var update = Sql.Update("fe_order")
            .Set("status", Sql.Bind("new_status"))
            .Where(Sql.Col("tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("order_id").Eq(Sql.Bind("oid"))))
            .Returning(["total", "status"], [":out_total", ":out_status"]);
        var sql = update.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "UPDATE fe_order SET status = :new_status WHERE tenant = :tenant AND order_id = :oid RETURNING total, status INTO :out_total, :out_status",
            sql);

        await WithShop(async c =>
        {
            await using var cmd = CreateCommand(c, sql, Binds(("new_status", "C"), ("tenant", 1), ("oid", 106)));
            var outTotal = new OracleParameter { ParameterName = "out_total", OracleDbType = OracleDbType.Decimal, Direction = ParameterDirection.Output };
            var outStatus = new OracleParameter { ParameterName = "out_status", OracleDbType = OracleDbType.Varchar2, Size = 1, Direction = ParameterDirection.Output };
            cmd.Parameters.Add(outTotal);
            cmd.Parameters.Add(outStatus);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
            Assert.Equal("60", OutputText(outTotal));
            Assert.Equal("C", OutputText(outStatus));
            var result = await OracleFixture.QueryAsync(c, "SELECT order_id, status FROM fe_order WHERE order_id = 106");
            Assert.Equal([["106", "C"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task InsertReturningFillsOutputParameters()
    {
        db.SkipIfUnavailable();
        var insert = Sql.InsertInto("fe_customer")
            .Columns("tenant", "cust_id", "name", "region")
            .Values(Sql.Bind("tenant"), Sql.Bind("cust_id"), Sql.Bind("cust_name"), Sql.Bind("region"))
            .Returning(["name", "region"], [":out_name", ":out_region"]);
        var sql = insert.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal(
            "INSERT INTO fe_customer (tenant, cust_id, name, region) VALUES (:tenant, :cust_id, :cust_name, :region) RETURNING name, region INTO :out_name, :out_region",
            sql);

        await WithShop(async c =>
        {
            await using var cmd = CreateCommand(c, sql, Binds(("tenant", 1), ("cust_id", 6), ("cust_name", "Gus"), ("region", "EU")));
            var outName = new OracleParameter { ParameterName = "out_name", OracleDbType = OracleDbType.Varchar2, Size = 30, Direction = ParameterDirection.Output };
            var outRegion = new OracleParameter { ParameterName = "out_region", OracleDbType = OracleDbType.Varchar2, Size = 10, Direction = ParameterDirection.Output };
            cmd.Parameters.Add(outName);
            cmd.Parameters.Add(outRegion);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
            Assert.Equal("Gus", OutputText(outName));
            Assert.Equal("EU", OutputText(outRegion));
            var result = await OracleFixture.QueryAsync(c, "SELECT cust_id, name FROM fe_customer WHERE tenant = 1 AND cust_id = 6");
            Assert.Equal([["6", "Gus"]], result.Rows);
        });
    }

    [SkippableFact]
    public async Task DeleteReturningFillsOutputParameter()
    {
        db.SkipIfUnavailable();
        var delete = Sql.DeleteFrom("fe_customer")
            .Where(Sql.Col("tenant").Eq(Sql.Bind("tenant")).And(Sql.Col("cust_id").Eq(Sql.Bind("cid"))))
            .Returning(["name"], [":old_name"]);
        var sql = delete.ToSql(target: OracleVersion.Oracle19);
        Assert.Equal("DELETE FROM fe_customer WHERE tenant = :tenant AND cust_id = :cid RETURNING name INTO :old_name", sql);

        await WithShop(async c =>
        {
            await using var cmd = CreateCommand(c, sql, Binds(("tenant", 1), ("cid", 3)));
            var oldName = new OracleParameter { ParameterName = "old_name", OracleDbType = OracleDbType.Varchar2, Size = 30, Direction = ParameterDirection.Output };
            cmd.Parameters.Add(oldName);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
            Assert.Equal("Cy", OutputText(oldName));
            var result = await OracleFixture.QueryAsync(c, "SELECT tenant, cust_id FROM fe_customer ORDER BY tenant, cust_id");
            Assert.Equal([["1", "1"], ["1", "2"], ["2", "1"], ["2", "4"]], result.Rows);
        });
    }

    /// <summary>Creates the tables and rows, runs the body, then rolls back and drops the tables. Leftovers from an earlier failed run are dropped first.</summary>
    private async Task WithShop(Func<OracleConnection, Task> body)
    {
        await using var c = await db.OpenAppAsync();
        foreach (var t in Tables) await DropIfExists(c, t);
        foreach (var s in Setup) await OracleFixture.ExecAsync(c, s);
        try
        {
            await body(c);
        }
        finally
        {
            await OracleFixture.ExecAsync(c, "ROLLBACK");
            foreach (var t in Tables) await DropIfExists(c, t);
        }
    }

    private static async Task DropIfExists(OracleConnection c, string table)
    {
        try
        {
            await OracleFixture.ExecAsync(c, $"DROP TABLE {table} PURGE");
        }
        catch (OracleException e) when (e.Number == 942)
        {
            // ORA-00942: the table does not exist, which is what we want.
        }
    }

    private static Dictionary<string, object?> Binds(params (string Name, object? Value)[] binds) =>
        binds.ToDictionary(b => b.Name, b => b.Value);

    private static OracleCommand CreateCommand(OracleConnection c, string sql, IReadOnlyDictionary<string, object?>? binds)
    {
        var cmd = c.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = sql;
        if (binds != null)
            foreach (var (name, value) in binds) cmd.Parameters.Add(new OracleParameter(name, value ?? DBNull.Value));
        return cmd;
    }

    /// <summary>Runs a DML statement with binds and returns the number of rows it changed.</summary>
    private static async Task<int> Exec(OracleConnection c, string sql, IReadOnlyDictionary<string, object?>? binds = null)
    {
        await using var cmd = CreateCommand(c, sql, binds);
        return await cmd.ExecuteNonQueryAsync();
    }

    private static string OutputText(OracleParameter p) => p.Value switch
    {
        OracleDecimal d => d.ToString(),
        OracleString s => s.Value,
        var v => Convert.ToString(v) ?? "",
    };
}
