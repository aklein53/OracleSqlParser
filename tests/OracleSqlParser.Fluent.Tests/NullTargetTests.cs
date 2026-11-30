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
    public void ParsedTemplatePrintsByteIdenticalWithNullTarget()
    {
        const string template = "SELECT e.name FROM emp e WHERE e.active = TRUE AND e.sal > :min ORDER BY e.name";
        var statement = SqlParser.ParseStatement(template);
        var options = new SqlScriptGeneratorOptions { IdentifierCasing = IdentifierCasing.Preserve, IncludeSemicolons = false };
        Assert.Equal(template, statement.ToSql(options, target: null));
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
