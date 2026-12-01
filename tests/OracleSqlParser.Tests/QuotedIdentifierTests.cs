using OracleSqlParser;
using Xunit;

namespace OracleSqlParser.Tests;

/// <summary>
/// A double quotation mark inside a quoted identifier. Oracle has no escape there: 23ai Free 23.26 reports ORA-25716 and
/// XE 18c and 21c report ORA-03001 for each form below, so the parser refuses a doubled quote in any version.
/// </summary>
public class QuotedIdentifierTests
{
    public static IEnumerable<object[]> DoubledQuoteStatements => new object[][]
    {
        ["SELECT 1 \"A\"\"B\" FROM dual"],
        ["SELECT 1 AS \"x\"\"\" FROM dual"],
        ["CREATE TABLE t_q (\"A\"\"B\" NUMBER)"],
        ["SELECT 1 FROM dual WHERE 1 = \"A\"\"B\""],
        ["SELECT \"\"\"\" FROM dual"],
    };

    [Theory]
    [MemberData(nameof(DoubledQuoteStatements))]
    public void DoubledQuoteInsideQuotedIdentifier_IsRefusedAtEveryTarget(string sql)
    {
        foreach (var version in new[] { OracleVersion.Oracle19, OracleVersion.Oracle21, OracleVersion.Oracle23 })
        {
            var r = SqlParser.Parse(sql, new ParseOptions { OracleVersion = version });
            Assert.False(r.Success, $"accepted at {version}: {sql}");
            // One diagnostic per name: the lexer reports it once and parsing carries on over the rest of the statement.
            var error = Assert.Single(r.Errors);
            Assert.Contains("double quotation mark cannot appear inside a quoted identifier", error.Message);
        }
    }

    public static IEnumerable<object[]> EmptyAndNulStatements => new object[][]
    {
        ["SELECT 1 \"\" FROM dual", "cannot be empty"],
        ["SELECT 1 AS \"\" FROM dual", "cannot be empty"],
        ["SELECT 1 FROM dual WHERE 1 = \"\"", "cannot be empty"],
        ["CREATE TABLE t_e (\"\" NUMBER)", "cannot be empty"],
        ["SELECT 1 \"A\0B\" FROM dual", "NUL character"],
        ["SELECT 1 \"\0\" FROM dual", "NUL character"],
    };

    /// <summary>An empty quoted name, and a NUL inside one: Oracle refuses both (ORA-01741 and ORA-01740), so the parser does at every target.</summary>
    [Theory]
    [MemberData(nameof(EmptyAndNulStatements))]
    public void EmptyOrNulQuotedIdentifier_IsRefusedAtEveryTarget(string sql, string reason)
    {
        foreach (var version in new[] { OracleVersion.Oracle19, OracleVersion.Oracle21, OracleVersion.Oracle23 })
        {
            var r = SqlParser.Parse(sql, new ParseOptions { OracleVersion = version });
            Assert.False(r.Success, $"accepted at {version}: {sql}");
            var error = Assert.Single(r.Errors);
            Assert.Contains(reason, error.Message);
        }
    }

    [Theory]
    [InlineData("SELECT 1 \"A B\" FROM dual")]
    [InlineData("SELECT 1 AS \"x\" FROM dual")]
    [InlineData("SELECT \"a'b\" FROM t")]
    [InlineData("SELECT 1 FROM dual WHERE 1 = 'A\"\"B'")]
    public void QuotedIdentifiersWithoutDoubledQuotes_AreAccepted(string sql)
    {
        Assert.True(SqlParser.Parse(sql).Success, sql);
    }

    /// <summary>
    /// An Identifier whose Value holds a quotation mark is printed with the mark doubled, which the parser now refuses. This
    /// pins that behaviour: the generator is unchanged, and the printed name does not read back.
    /// </summary>
    [Fact]
    public void GeneratedNameWithQuoteMark_DoesNotReadBack()
    {
        var select = SqlParser.ParseSelect("SELECT a FROM t");
        var query = Assert.IsType<QuerySpecification>(select.Body);
        var item = Assert.IsType<ExpressionSelectItem>(Assert.Single(query.SelectList));
        var column = Assert.IsType<ColumnReference>(item.Expression);
        column.Parts[0] = new Identifier { Value = "A\"B", Quoted = true };

        var text = new SqlScriptGenerator().Generate(select);
        Assert.Contains("\"A\"\"B\"", text);
        Assert.False(SqlParser.Parse(text).Success, text);
    }
}
