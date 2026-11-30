using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

public class CorpusRoundTripTests(ITestOutputHelper output)
{
    /// <summary>Every (script, option set) pair where the script parses under 170 and the pair is not excluded.</summary>
    public static IEnumerable<object[]> RoundTripCases()
    {
        foreach (var name in CorpusScripts.AllScripts)
        {
            if (CorpusScripts.TryParse(CorpusScripts.ReadScript(name)) is null)
            {
                continue;
            }

            foreach (var set in CorpusScripts.OptionSets.Keys)
            {
                if (!CorpusScripts.IsExcluded(name, set))
                {
                    yield return new object[] { name, set };
                }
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
        // Each excluded (script, option set) pair must still fail, and its first difference must start with the path
        // recorded for it. A different failure in an excluded script then shows up here. A pair that now passes is stale.
        var problems = new List<string>();
        foreach (var ((name, set), exclusion) in CorpusScripts.Exclusions.Value)
        {
            var original = CorpusScripts.TryParse(CorpusScripts.ReadScript(name));
            if (original is null)
            {
                problems.Add($"{name} [{set}] does not parse under 170 (reason was: {exclusion.Reason})");
                continue;
            }

            var failure = CorpusScripts.RoundTrip(original, CorpusScripts.OptionSets[set]);
            if (failure is null)
            {
                problems.Add($"{name} [{set}] now round-trips (reason was: {exclusion.Reason})");
            }
            else if (!failure.StartsWith(exclusion.ExpectedPathPrefix + ": ", StringComparison.Ordinal))
            {
                problems.Add($"{name} [{set}] fails differently. Expected path '{exclusion.ExpectedPathPrefix}', got: {failure.Split('\n')[0]}");
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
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

        var allFour = parseable.Where(p => CorpusScripts.OptionSets.Values.All(o => CorpusScripts.RoundTrip(p.Tree, o) is null)).Select(p => p.Name).ToList();
        var reached = new HashSet<Type>();
        foreach (var (_, tree) in parseable)
        {
            foreach (var node in CorpusScripts.Nodes(tree))
            {
                reached.Add(node.GetType());
            }
        }

        var roundTripReached = new HashSet<Type>();
        foreach (var name in allFour)
        {
            foreach (var node in CorpusScripts.Nodes(CorpusScripts.TryParse(CorpusScripts.ReadScript(name))!))
            {
                roundTripReached.Add(node.GetType());
            }
        }

        var totalTypes = typeof(TSqlFragment).Assembly.GetTypes()
            .Count(t => t.IsClass && !t.IsAbstract && typeof(TSqlFragment).IsAssignableFrom(t));

        output.WriteLine($"ScriptDom {typeof(TSqlFragment).Assembly.GetName().Version}");
        output.WriteLine($"scripts={scripts.Count} parseable={parseable.Count} notParseable={scripts.Count - parseable.Count}");
        output.WriteLine($"roundTripUnderAllFourSets={allFour.Count} fragmentTypesReachedByThem={roundTripReached.Count} of {totalTypes}");
        output.WriteLine($"excludedPairs={CorpusScripts.Exclusions.Value.Count} of {parseable.Count * CorpusScripts.OptionSets.Count}");
        output.WriteLine($"fragmentTypesReachedByAllParseable={reached.Count} of {totalTypes}");
        Assert.True(parseable.Count > 0);
    }
}
