using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// <c>target: null</c> checks the round trip only, against the newest version the core parser defines. It prints SQL that Oracle
/// 19c would reject, so an application serving several versions can print without knowing which one it targets.
/// </summary>
public class NullTargetTests
{
    [Fact]
    public void NullTargetPrintsBooleanLiteralThatOracle19Rejects() =>
        Assert.Equal("TRUE", Sql.Lit(true).ToSql(target: null));

    [Fact]
    public void DefaultTargetStillRefusesBooleanLiteral() =>
        Assert.Throws<InvalidOperationException>(() => Sql.Lit(true).ToSql());

    [Fact]
    public void NullTargetPrintsSelectWithoutFrom() =>
        Assert.Equal("SELECT 1", Sql.Select(Sql.Lit(1)).ToSql(target: null));

    [Fact]
    public void ValidateAcceptsNullTarget() =>
        Assert.Equal("TRUE", Sql.Lit(true).Validate(target: null).ToSql(target: null));

    [Fact]
    public void CanonicalTemplatePrintsByteIdenticalWithNullTarget()
    {
        // Byte identity holds only for canonical spelling: uppercase keywords, LEFT OUTER JOIN written in full, and no
        // semicolon. The printer writes a template in that form, so the text comes back unchanged.
        const string template = "SELECT e.name FROM emp e WHERE e.active = TRUE AND e.sal > :min ORDER BY e.name";
        var statement = SqlParser.ParseStatement(template);
        var options = new SqlScriptGeneratorOptions { IdentifierCasing = IdentifierCasing.Preserve, IncludeSemicolons = false };
        Assert.Equal(template, statement.ToSql(options, target: null));
    }

    [Fact]
    public void NonCanonicalTemplateRoundTripsStructurallyWithNullTarget()
    {
        // Lower-case keywords and LEFT JOIN are not byte-identical after printing: the printer upper-cases the keywords, writes
        // LEFT JOIN as LEFT OUTER JOIN, and keeps the names as spelled (IdentifierCasing.Preserve). The printed text is documented
        // here, and the tree it reads back as is the one the template parses to.
        const string template = "select e.name from emp e left join dept d on e.dept_id = d.id where e.active = true";
        var statement = SqlParser.ParseStatement(template);
        var options = new SqlScriptGeneratorOptions { IdentifierCasing = IdentifierCasing.Preserve, IncludeSemicolons = false };
        string printed = statement.ToSql(options, target: null);
        Assert.Equal("SELECT e.name FROM emp e LEFT OUTER JOIN dept d ON e.dept_id = d.id WHERE e.active = TRUE", printed);
        Assert.NotEqual(template, printed);
        Assert.True(SqlNodeComparer.StructurallyEqual(statement, SqlParser.ParseStatement(printed)));
    }

    [Fact]
    public void TreeThatDoesNotRoundTripStillThrowsWithNullTarget()
    {
        // A negative number literal prints as -5, which the parser reads back as a unary minus, so the trees differ.
        var bad = new Literal { Kind = LiteralKind.Number, Value = "-5" };
        Assert.Throws<InvalidOperationException>(() => bad.ToSql(target: null));
    }

    [Fact]
    public void CompletenessIsCheckedWithNullTarget() =>
        Assert.Throws<InvalidOperationException>(() => Sql.Update("t").ToSql(target: null));
}
