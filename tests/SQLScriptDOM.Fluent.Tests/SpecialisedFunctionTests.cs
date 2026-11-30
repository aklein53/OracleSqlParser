using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Some function forms parse to a specialised node, not to a FunctionCall. A builder must use the canonical node. These tests
/// pin the list the comparer's remarks document.
/// </summary>
public class SpecialisedFunctionTests
{
    /// <summary>Native syntax, and the node the parser returns for it.</summary>
    public static IEnumerable<object[]> NativeForms() =>
    [
        ["SELECT CAST(1 AS int)", typeof(CastCall)],
        ["SELECT CONVERT(int, 1)", typeof(ConvertCall)],
        ["SELECT TRY_CAST(1 AS int)", typeof(TryCastCall)],
        ["SELECT TRY_CONVERT(int, 1)", typeof(TryConvertCall)],
        ["SELECT PARSE('1' AS int)", typeof(ParseCall)],
        ["SELECT TRY_PARSE('1' AS int)", typeof(TryParseCall)],
        ["SELECT LEFT('ab', 1)", typeof(LeftFunctionCall)],
        ["SELECT RIGHT('ab', 1)", typeof(RightFunctionCall)],
        ["SELECT NULLIF(1, 2)", typeof(NullIfExpression)],
        ["SELECT IIF(1 = 1, 2, 3)", typeof(IIfCall)],
        ["SELECT COALESCE(1, 2)", typeof(CoalesceExpression)],
        ["SELECT NEXT VALUE FOR s", typeof(NextValueForExpression)],
        ["SELECT 'a' AT TIME ZONE 'UTC'", typeof(AtTimeZoneCall)],
        ["SELECT ISNULL(1, 2)", typeof(FunctionCall)],
    ];

    [Theory]
    [MemberData(nameof(NativeForms))]
    public void NativeFormParsesToItsCanonicalNode(string sql, Type expected)
    {
        Assert.Equal(expected, ExpressionOf(CorpusScripts.TryParse(sql)!).GetType());
    }

    /// <summary>A FunctionCall built by hand with these names prints as a function and parses back as the canonical node.</summary>
    [Theory]
    [InlineData("COALESCE", typeof(CoalesceExpression))]
    [InlineData("NULLIF", typeof(NullIfExpression))]
    [InlineData("LEFT", typeof(LeftFunctionCall))]
    [InlineData("RIGHT", typeof(RightFunctionCall))]
    [InlineData("ISNULL", typeof(FunctionCall))]
    public void HandBuiltFunctionCallParsesBackAsCanonicalNode(string name, Type expected)
    {
        var select = (SelectStatement)CorpusScripts.TryParse("SELECT 1")!.Batches[0].Statements[0];
        var call = new FunctionCall { FunctionName = new Identifier { Value = name, QuoteType = QuoteType.NotQuoted } };
        call.Parameters.Add(new IntegerLiteral { Value = "1" });
        call.Parameters.Add(new IntegerLiteral { Value = "2" });
        ((QuerySpecification)select.QueryExpression).SelectElements[0] = new SelectScalarExpression { Expression = call };
        new Sql170ScriptGenerator().GenerateScript(select, out var printed);

        Assert.Equal(expected, ExpressionOf(CorpusScripts.TryParse(printed)!).GetType());
    }

    /// <summary>The function forms that a FunctionCall cannot print: the parser rejects the plain call syntax.</summary>
    [Theory]
    [InlineData("CAST")]
    [InlineData("CONVERT")]
    [InlineData("TRY_CAST")]
    [InlineData("TRY_CONVERT")]
    [InlineData("PARSE")]
    [InlineData("TRY_PARSE")]
    [InlineData("IIF")]
    public void FunctionFormsWithTheirOwnSyntaxAreNotPrintableAsFunctionCalls(string name)
    {
        var select = (SelectStatement)CorpusScripts.TryParse("SELECT 1")!.Batches[0].Statements[0];
        var call = new FunctionCall { FunctionName = new Identifier { Value = name, QuoteType = QuoteType.NotQuoted } };
        call.Parameters.Add(new IntegerLiteral { Value = "1" });
        call.Parameters.Add(new IntegerLiteral { Value = "2" });
        ((QuerySpecification)select.QueryExpression).SelectElements[0] = new SelectScalarExpression { Expression = call };
        new Sql170ScriptGenerator().GenerateScript(select, out var printed);

        var reparsed = CorpusScripts.TryParse(printed);
        Assert.True(reparsed is null || ExpressionOf(reparsed).GetType() != typeof(FunctionCall), printed);
    }

    private static ScalarExpression ExpressionOf(TSqlScript script)
    {
        var select = (SelectStatement)script.Batches[0].Statements[0];
        return ((SelectScalarExpression)((QuerySpecification)select.QueryExpression).SelectElements[0]).Expression;
    }
}
