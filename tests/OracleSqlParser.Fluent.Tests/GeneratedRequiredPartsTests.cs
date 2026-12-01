namespace OracleSqlParser.Fluent.Tests;

#if NET10_0_OR_GREATER
/// <summary>
/// Fails when a node type or property was added or changed without running <c>dotnet run --project tools/AstGen</c>. The same check
/// covers the core library's files in <c>GeneratedCodeTests</c>.
/// </summary>
public class GeneratedRequiredPartsTests
{
    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "OracleSqlParser.slnx"))) return d.FullName;
        throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void GeneratedFluentFiles_AreUpToDate()
    {
        var generated = AstGen.AstGenerator.GenerateFluent(typeof(OracleSqlParser.SqlNode).Assembly);
        var dir = Path.Combine(RepoRoot(), "src", "OracleSqlParser.Fluent", "Generated");
        foreach (var (name, text) in generated)
        {
            var path = Path.Combine(dir, name);
            Assert.True(File.Exists(path), $"{name} is missing; run: dotnet run --project tools/AstGen");
            Assert.True(File.ReadAllText(path).ReplaceLineEndings("\n") == text,
                $"{name} is stale; run: dotnet run --project tools/AstGen");
        }
        var extra = Directory.GetFiles(dir, "*.g.cs").Select(Path.GetFileName).Except(generated.Keys).ToList();
        Assert.True(extra.Count == 0, "unexpected generated files: " + string.Join(", ", extra));
    }
}
#endif
