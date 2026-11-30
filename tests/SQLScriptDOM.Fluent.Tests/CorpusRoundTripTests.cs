using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

public class CorpusRoundTripTests(ITestOutputHelper output)
{
    /// <summary>Every (script, option set) pair where the script parses under 170 and is not excluded.</summary>
    public static IEnumerable<object[]> RoundTripCases()
    {
        foreach (var name in CorpusScripts.AllScripts)
        {
            if (CorpusScripts.Exclusions.Value.ContainsKey(name) || CorpusScripts.TryParse(CorpusScripts.ReadScript(name)) is null)
            {
                continue;
            }

            foreach (var set in CorpusScripts.OptionSets.Keys)
            {
                yield return new object[] { name, set };
            }
        }
    }

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void EveryParseableScriptRoundTrips(string script, string optionSet)
    {
        var original = CorpusScripts.TryParse(CorpusScripts.ReadScript(script));
        Assert.NotNull(original);

        var failure = CorpusScripts.RoundTrip(original, CorpusScripts.OptionSets[optionSet]);
        Assert.True(failure is null, $"{script} [{optionSet}]: {failure}");
    }

    [Fact]
    public void ExclusionsStillFail()
    {
        // An exclusion is only valid while the script still fails under the option sets it is listed for. Scripts listed
        // here must also parse under 170, otherwise the list is stale.
        var stale = new List<string>();
        foreach (var (name, reason) in CorpusScripts.Exclusions.Value)
        {
            var original = CorpusScripts.TryParse(CorpusScripts.ReadScript(name));
            if (original is null)
            {
                stale.Add($"{name} does not parse under 170 (reason was: {reason})");
                continue;
            }

            var passesEverywhere = CorpusScripts.OptionSets.Values.All(options => CorpusScripts.RoundTrip(original, options) is null);
            if (passesEverywhere)
            {
                stale.Add($"{name} now round-trips under every option set (reason was: {reason})");
            }
        }

        Assert.True(stale.Count == 0, string.Join("\n", stale));
    }

    [Fact]
    public void CorpusSummary()
    {
        var scripts = CorpusScripts.AllScripts;
        var parseable = new List<(string Name, TSqlScript Tree)>();
        foreach (var name in scripts)
        {
            var tree = CorpusScripts.TryParse(CorpusScripts.ReadScript(name));
            if (tree is not null)
            {
                parseable.Add((name, tree));
            }
        }

        var excluded = parseable.Count(p => CorpusScripts.Exclusions.Value.ContainsKey(p.Name));
        var roundTripped = parseable.Count(p => !CorpusScripts.Exclusions.Value.ContainsKey(p.Name)
            && CorpusScripts.OptionSets.Values.All(options => CorpusScripts.RoundTrip(p.Tree, options) is null));
        var reached = new HashSet<Type>();
        foreach (var (_, tree) in parseable)
        {
            foreach (var node in CorpusScripts.Nodes(tree))
            {
                reached.Add(node.GetType());
            }
        }

        var totalTypes = typeof(TSqlFragment).Assembly.GetTypes()
            .Count(t => t.IsClass && !t.IsAbstract && typeof(TSqlFragment).IsAssignableFrom(t));

        output.WriteLine($"ScriptDom {typeof(TSqlFragment).Assembly.GetName().Version}");
        output.WriteLine($"scripts={scripts.Count} parseable={parseable.Count} notParseable={scripts.Count - parseable.Count}");
        output.WriteLine($"excluded={excluded} roundTripped(all option sets, not excluded)={roundTripped} optionSets={CorpusScripts.OptionSets.Count}");
        output.WriteLine($"fragmentTypesReached={reached.Count} of {totalTypes}");
        Assert.True(parseable.Count > 0);
    }
}
