using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The checks most builder tests use. Each one prints the tree with the default generator, checks the exact text, and reparses that text
/// with the 2019 parser and asserts the reparsed tree is structurally equal to the built one.
/// </summary>
internal static class RoundTrip
{
    /// <summary>Asserts the scalar expression prints as <paramref name="expectedSql"/> and reads back as the same tree.</summary>
    public static void AssertExpression(ScalarExpression built, string expectedSql)
    {
        Assert.Equal(expectedSql, built.ToSql());
        var parsed = new TSql170Parser(true).ParseExpression(new StringReader(expectedSql), out var errors);
        Assert.Empty(errors);
        Assert.True(FragmentComparer.StructurallyEqual(built, parsed), $"Built expression is not structurally equal to the parse of: {expectedSql}");
    }

    /// <summary>Asserts the condition prints as <paramref name="expectedSql"/> and reads back as the same tree.</summary>
    public static void AssertCondition(BooleanExpression built, string expectedSql)
    {
        Assert.Equal(expectedSql, built.ToSql());
        var parsed = new TSql170Parser(true).ParseBooleanExpression(new StringReader(expectedSql), out var errors);
        Assert.Empty(errors);
        Assert.True(FragmentComparer.StructurallyEqual(built, parsed), $"Built condition is not structurally equal to the parse of: {expectedSql}");
    }

    /// <summary>Asserts the statement prints as <paramref name="expectedSql"/> with <paramref name="options"/>, and reads back as the same tree.</summary>
    public static void AssertStatement(TSqlStatement built, string expectedSql, SqlScriptGeneratorOptions? options = null)
    {
        Assert.Equal(expectedSql, built.ToSql(options));
        var parsed = ParseStatement(expectedSql);
        Assert.True(FragmentComparer.StructurallyEqual(built, parsed), $"Built statement is not structurally equal to the parse of: {expectedSql}");
    }

    /// <summary>Parses one statement with the 2019 parser, failing the test on any error.</summary>
    public static TSqlStatement ParseStatement(string sql)
    {
        var tree = new TSql170Parser(true).Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);
        var script = Assert.IsType<TSqlScript>(tree);
        Assert.Single(script.Batches);
        Assert.Single(script.Batches[0].Statements);
        return script.Batches[0].Statements[0];
    }

    /// <summary>The printed text of any fragment with the default generator, with no check.</summary>
    public static string Print(TSqlFragment fragment)
    {
        new Sql170ScriptGenerator().GenerateScript(fragment, out var sql);
        return sql;
    }
}
