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
