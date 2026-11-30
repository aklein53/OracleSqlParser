using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

public class SmokeTests
{
    [Fact]
    public void ParsesAndPrints()
    {
        var parser = new TSql170Parser(true);
        using var reader = new StringReader("SELECT a FROM t");
        var tree = parser.Parse(reader, out var errors);

        Assert.Empty(errors);
        var generator = new Sql170ScriptGenerator();
        generator.GenerateScript(tree, out var sql);
        Assert.Equal("SELECT a\nFROM   t;\n\n", sql);
    }
}
