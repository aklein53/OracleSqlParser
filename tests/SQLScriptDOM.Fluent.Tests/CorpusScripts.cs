using System.Collections;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLScriptDOM.Fluent;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>The vendored SqlScriptDOM test scripts, the option sets they are printed with, and the round-trip check.</summary>
public static class CorpusScripts
{
    public static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "Corpus");

    /// <summary>The option sets from the plan: the defaults, BrM's set, lowercase keywords, and the compact layout.</summary>
    public static readonly IReadOnlyDictionary<string, SqlScriptGeneratorOptions> OptionSets =
        new Dictionary<string, SqlScriptGeneratorOptions>
        {
            ["defaults"] = new SqlScriptGeneratorOptions(),
            ["no-semicolons"] = new SqlScriptGeneratorOptions { IncludeSemicolons = false },
            ["lowercase"] = new SqlScriptGeneratorOptions { KeywordCasing = KeywordCasing.Lowercase },
            ["compact"] = new SqlScriptGeneratorOptions { AlignClauseBodies = false, NewLineBeforeFromClause = false },
        };

    private static readonly Lazy<IReadOnlyList<string>> ScriptNames = new(() =>
        System.IO.Directory.GetFiles(Directory, "*.sql").Select(Path.GetFileName).Cast<string>().OrderBy(n => n, StringComparer.Ordinal).ToList());

    /// <summary>Every <c>.sql</c> file in the corpus, by file name.</summary>
    public static IReadOnlyList<string> AllScripts => ScriptNames.Value;

    /// <summary>The excluded scripts: <c>&lt;file name&gt; | &lt;reason&gt;</c> lines in CorpusExclusions.txt.</summary>
    public static readonly Lazy<IReadOnlyDictionary<string, string>> Exclusions = new(() =>
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var path = Path.Combine(Directory, "CorpusExclusions.txt");
        if (!File.Exists(path))
        {
            return result;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var bar = line.IndexOf('|');
            if (bar < 0)
            {
                throw new InvalidOperationException($"CorpusExclusions.txt line has no reason: {line}");
            }

            var name = line[..bar].Trim();
            var reason = line[(bar + 1)..].Trim();
            if (reason.Length == 0 || !result.TryAdd(name, reason))
            {
                throw new InvalidOperationException($"CorpusExclusions.txt line is empty or repeated: {line}");
            }
        }

        return result;
    });

    public static string ReadScript(string name) => File.ReadAllText(Path.Combine(Directory, name));

    /// <summary>Parses a script with the SQL Server 2022 parser (170), or returns null when it has parse errors.</summary>
    public static TSqlScript? TryParse(string sql)
    {
        var parser = new TSql170Parser(true);
        var tree = parser.Parse(new StringReader(sql), out var errors);
        return errors.Count == 0 ? (TSqlScript)tree : null;
    }

    /// <summary>
    /// Prints the tree with the option set, reparses the printed text and compares the two trees. Returns null on a
    /// round trip, or a message saying what failed.
    /// </summary>
    public static string? RoundTrip(TSqlScript original, SqlScriptGeneratorOptions options)
    {
        string printed;
        try
        {
            var generator = new Sql170ScriptGenerator(options);
            generator.GenerateScript(original, out printed);
        }
        catch (Exception ex)
        {
            return $"generator threw {ex.GetType().Name}: {ex.Message}";
        }

        var parser = new TSql170Parser(true);
        var reparsed = parser.Parse(new StringReader(printed), out var errors);
        if (errors.Count > 0)
        {
            return $"printed text does not parse: {errors[0].Message} (line {errors[0].Line}) in:\n{printed}";
        }

        var difference = FragmentComparer.FirstDifference(original, (TSqlScript)reparsed);
        return difference is null ? null : $"{difference}\nprinted as:\n{printed}";
    }

    /// <summary>Every fragment reachable from <paramref name="root"/>, including the root.</summary>
    public static IEnumerable<TSqlFragment> Nodes(TSqlFragment root)
    {
        var pending = new Stack<TSqlFragment>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;
            foreach (var property in FragmentShape.Properties(node.GetType()))
            {
                switch (FragmentShape.Classify(property))
                {
                    case PropertyKind.Fragment:
                        if (property.GetValue(node) is TSqlFragment child)
                        {
                            pending.Push(child);
                        }
                        break;
                    case PropertyKind.FragmentList:
                        foreach (var item in (IEnumerable)property.GetValue(node)!)
                        {
                            if (item is TSqlFragment listed)
                            {
                                pending.Push(listed);
                            }
                        }
                        break;
                }
            }
        }
    }
}
