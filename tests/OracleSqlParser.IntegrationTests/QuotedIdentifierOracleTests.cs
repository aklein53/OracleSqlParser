using Xunit;

namespace OracleSqlParser.IntegrationTests;

/// <summary>
/// A doubled quotation mark inside a quoted identifier. Oracle rejects every form here: Free 23.26.4 reports ORA-25716
/// ("The identifier contains a double quotation mark"), and XE 18.4 and 21.3 report ORA-03001 (unimplemented feature), checked
/// by hand with sqlplus. The parser refuses them at every target, so this file pins the Oracle side on the Free image.
/// </summary>
[Collection(OracleCollection.Name)]
public class QuotedIdentifierOracleTests(OracleFixture db)
{
    public static TheoryData<string> DoubledQuoteForms => new()
    {
        "SELECT 1 \"A\"\"B\" FROM dual",
        "SELECT 1 AS \"x\"\"\" FROM dual",
        "CREATE TABLE t_q (\"A\"\"B\" NUMBER)",
        "SELECT 1 FROM dual WHERE 1 = \"A\"\"B\"",
    };

    [SkippableTheory]
    [MemberData(nameof(DoubledQuoteForms))]
    public async Task OracleRejectsDoubledQuoteInsideQuotedIdentifier(string sql)
    {
        db.SkipIfUnavailable();
        Assert.False(SqlParser.Parse(sql).Success, $"the parser accepted:\n{sql}");
        var (outcome, detail) = await OracleHarness.RunInScratchSchema(db, $"QIO{Math.Abs(sql.GetHashCode())}", OracleHarness.Prepare(sql), true);
        Assert.True(outcome == Outcome.Rejected, $"expected Oracle to reject:\n{sql}\nbut the outcome was {outcome}: {detail}");
        Assert.Contains("ORA-25716", detail);
    }
}

/// <summary>
/// An empty quoted name (<c>""</c>) is refused by Oracle at every version checked: ORA-01741 on 23ai Free 23.26.4, XE 18.4 and
/// XE 21.3, for a name in a select list, an alias, a WHERE clause and a column definition.
/// </summary>
[Collection(OracleCollection.Name)]
public class EmptyQuotedIdentifierOracleTests(OracleFixture db)
{
    public static TheoryData<string> EmptyForms => new()
    {
        "SELECT 1 \"\" FROM dual",
        "SELECT 1 AS \"\" FROM dual",
        "SELECT 1 FROM dual WHERE 1 = \"\"",
        "CREATE TABLE t_e (\"\" NUMBER)",
    };

    [SkippableTheory]
    [MemberData(nameof(EmptyForms))]
    public async Task OracleRejectsEmptyQuotedIdentifier(string sql)
    {
        db.SkipIfUnavailable();
        Assert.False(SqlParser.Parse(sql).Success, $"the parser accepted:\n{sql}");
        var (outcome, detail) = await OracleHarness.RunInScratchSchema(db, $"QIE{Math.Abs(sql.GetHashCode())}", OracleHarness.Prepare(sql), true);
        Assert.True(outcome == Outcome.Rejected, $"expected Oracle to reject:\n{sql}\nbut the outcome was {outcome}: {detail}");
        Assert.Contains("ORA-01741", detail);
    }
}

/// <summary>
/// A NUL character inside a quoted name. The statement is built on the server with CHR(0) and run with EXECUTE IMMEDIATE, since
/// sqlplus truncates a NUL in its input. Oracle reports ORA-01740 (missing double quote) on 23ai Free 23.26.4, XE 18.4 and XE 21.3.
/// The parser side is checked with a real NUL in the string.
/// </summary>
[Collection(OracleCollection.Name)]
public class NulQuotedIdentifierOracleTests(OracleFixture db)
{
    [SkippableFact]
    public async Task OracleRejectsNulInsideQuotedIdentifier()
    {
        db.SkipIfUnavailable();
        Assert.False(SqlParser.Parse("SELECT 1 \"A\0B\" FROM dual").Success);
        const string block =
            "DECLARE s VARCHAR2(200) := 'SELECT 1 \"A' || CHR(0) || 'B\" FROM dual'; " +
            "BEGIN EXECUTE IMMEDIATE s; EXCEPTION WHEN OTHERS THEN RAISE_APPLICATION_ERROR(-20000, SQLERRM); END;";
        await using var c = await db.OpenAppAsync();
        var ex = await Assert.ThrowsAsync<Oracle.ManagedDataAccess.Client.OracleException>(() => OracleFixture.ExecAsync(c, block));
        Assert.Contains("ORA-01740", ex.Message);
    }
}
