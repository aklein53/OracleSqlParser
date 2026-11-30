using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLScriptDOM.Fluent;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Shows the comparer is not blind. Every compared property of every node of every parseable corpus tree, changed in a
/// clone, must make the clone unequal to the original. Three rules, in order:
/// (1) the property's own value is changed (a string gets "x", a bool is negated, an enum moves to the next value, an int
/// goes up by one, a fragment is nulled, a list loses its last item);
/// (2) a null fragment or an empty list gets the same property from another corpus tree;
/// (3) a settable property that is null or unset in every corpus tree gets a synthetic value: a default instance of a
/// concrete type (for a fragment) or a value that differs from the current one (for an enum).
/// Whatever stays uncovered must be listed, with a reason, in Corpus/MutationUncovered.txt. The list must match exactly.
/// </summary>
public class MutationTests(ITestOutputHelper output)
{
    private readonly record struct Site(TSqlFragment Node, PropertyInfo Property, string Path);

    [Fact]
    public void EveryReachedPropertyIsCompared()
    {
        var clock = Stopwatch.StartNew();
        var trees = new List<(string Name, TSqlScript Tree)>();
        foreach (var name in CorpusScripts.AllScripts)
        {
            var tree = CorpusScripts.TryParse(CorpusScripts.ReadScript(name));
            if (tree is not null)
            {
                trees.Add((name, tree));
            }
        }

        var donors = BuildDonors(trees);

        var mutations = 0;
        var donorMutations = 0;
        var derivedSites = 0;
        var emptySites = 0;
        var pairsCovered = new HashSet<(string Type, string Property)>();
        var pairsSeen = new HashSet<(string Type, string Property)>();
        var pairsDonorCovered = new HashSet<(string Type, string Property)>();
        var pairTree = new Dictionary<(string Type, string Property), int>();
        var misses = new List<string>();

        for (var treeIndex = 0; treeIndex < trees.Count; treeIndex++)
        {
            var (name, tree) = trees[treeIndex];
            var clone = tree.DeepClone();
            if (!FragmentComparer.StructurallyEqual(tree, clone))
            {
                misses.Add($"{name}: the clone is not equal to the original before any mutation");
                continue;
            }

            var sites = new List<Site>();
            Collect(clone, clone.GetType().Name, sites);
            foreach (var site in sites)
            {
                var pair = (site.Node.GetType().Name, site.Property.Name);
                pairsSeen.Add(pair);
                pairTree.TryAdd(pair, treeIndex);
                if (site.Property.SetMethod is null && FragmentShape.Classify(site.Property) != PropertyKind.FragmentList)
                {
                    derivedSites++;
                    continue;
                }

                var revert = Mutate(site);
                var donorUsed = false;
                if (revert is null)
                {
                    // Null or empty in this tree: take the value from another corpus tree instead.
                    var donor = FindDonor(donors, site, treeIndex);
                    if (donor is not null)
                    {
                        revert = MutateWithDonor(site, donor);
                        donorUsed = revert is not null;
                    }
                }

                if (revert is null)
                {
                    emptySites++;
                    continue;
                }

                if (donorUsed)
                {
                    donorMutations++;
                    pairsDonorCovered.Add(pair);
                }
                else
                {
                    mutations++;
                    pairsCovered.Add(pair);
                }

                try
                {
                    if (FragmentComparer.StructurallyEqual(tree, clone))
                    {
                        misses.Add($"{name}: {site.Path} ({pair.Item1}.{pair.Item2}) was mutated{(donorUsed ? " with a donor value" : "")} but the trees compare equal");
                    }
                }
                finally
                {
                    revert();
                }
            }

            if (!FragmentComparer.StructurallyEqual(tree, clone))
            {
                misses.Add($"{name}: the clone did not return to equal after the mutations were reverted");
            }
        }

        // Rule 3: settable properties that no tree sets. A default or differing value is put into one tree's clone.
        var synthetic = 0;
        var syntheticCovered = new HashSet<(string Type, string Property)>();
        var unmutatedBefore = pairsSeen.Where(p => !pairsCovered.Contains(p) && !pairsDonorCovered.Contains(p)).ToList();
        foreach (var pair in unmutatedBefore.OrderBy(p => p.Type).ThenBy(p => p.Property))
        {
            if (!pairTree.TryGetValue(pair, out var treeIndex))
            {
                continue;
            }

            var (name, tree) = trees[treeIndex];
            var clone = tree.DeepClone();
            var sites = new List<Site>();
            Collect(clone, clone.GetType().Name, sites);
            var site = sites.FirstOrDefault(s => s.Node.GetType().Name == pair.Type && s.Property.Name == pair.Property
                && s.Property.SetMethod is not null && FragmentShape.Classify(s.Property) is PropertyKind.Fragment or PropertyKind.Value);
            if (site.Node is null)
            {
                continue;
            }

            var current = site.Property.GetValue(site.Node);
            var replacement = SyntheticValue(site.Property, current);
            if (replacement is null)
            {
                continue;
            }

            synthetic++;
            site.Property.SetValue(site.Node, replacement);
            try
            {
                if (FragmentComparer.StructurallyEqual(tree, clone))
                {
                    misses.Add($"{name}: {site.Path} ({pair.Type}.{pair.Property}) was set to a synthetic value but the trees compare equal");
                }
                else
                {
                    syntheticCovered.Add(pair);
                }
            }
            finally
            {
                site.Property.SetValue(site.Node, current);
            }
        }

        var uncovered = pairsSeen
            .Where(p => !pairsCovered.Contains(p) && !pairsDonorCovered.Contains(p) && !syntheticCovered.Contains(p))
            .Select(p => $"{p.Type}.{p.Property}")
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var allowlist = ReadAllowlist();
        output.WriteLine($"ScriptDom {typeof(TSqlFragment).Assembly.GetName().Version}: {trees.Count} parseable trees");
        output.WriteLine($"mutations={mutations} (rule 1) + {donorMutations} (rule 2, donor values) + {synthetic} (rule 3, synthetic values, {syntheticCovered.Count} covering)");
        output.WriteLine($"distinct (type, property) pairs covered by rule 1={pairsCovered.Count} of {pairsSeen.Count} seen; by rules 2 and 3 (not rule 1)={pairsDonorCovered.Count + syntheticCovered.Count}");
        output.WriteLine($"uncovered={uncovered.Count}, allowlisted={allowlist.Count}");
        output.WriteLine($"sites not mutated: read-only derived={derivedSites}, null or empty with no donor={emptySites}");
        output.WriteLine($"seconds={clock.Elapsed.TotalSeconds:F1}");

        Assert.True(mutations > 100_000, $"only {mutations} rule-1 mutations; the corpus is not being walked");
        Assert.True(pairsCovered.Count > 2_000, $"only {pairsCovered.Count} pairs covered by rule 1");
        Assert.Empty(misses.Take(50));

        var newlyUncovered = uncovered.Where(p => !allowlist.ContainsKey(p)).ToList();
        var nowCovered = allowlist.Keys.Where(p => !uncovered.Contains(p)).ToList();
        Assert.True(newlyUncovered.Count == 0 && nowCovered.Count == 0,
            "MutationUncovered.txt does not match the uncovered set exactly.\n"
            + $"Uncovered but not listed: {string.Join(", ", newlyUncovered)}\n"
            + $"Listed but covered now (remove them): {string.Join(", ", nowCovered)}");
    }

    /// <summary>Corpus/MutationUncovered.txt: one <c>Type.Property | reason</c> line per pair no rule can reach.</summary>
    private static Dictionary<string, string> ReadAllowlist()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadAllLines(Path.Combine(CorpusScripts.Directory, "MutationUncovered.txt")))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split('|');
            if (parts.Length != 2 || parts[1].Trim().Length == 0 || !result.TryAdd(parts[0].Trim(), parts[1].Trim()))
            {
                throw new InvalidOperationException($"MutationUncovered.txt line must be 'Type.Property | reason' and unique: {line}");
            }
        }

        return result;
    }

    /// <summary>
    /// For each (owner type, property), up to two values from different trees: a fragment, or the first item of a non-empty
    /// list. They are cloned into a clone when the property is null or empty there.
    /// </summary>
    private static Dictionary<(Type Owner, string Property), List<(int Tree, TSqlFragment Value)>> BuildDonors(List<(string Name, TSqlScript Tree)> trees)
    {
        var donors = new Dictionary<(Type Owner, string Property), List<(int Tree, TSqlFragment Value)>>();
        for (var treeIndex = 0; treeIndex < trees.Count; treeIndex++)
        {
            var sites = new List<Site>();
            Collect(trees[treeIndex].Tree, "root", sites);
            foreach (var site in sites)
            {
                var value = site.Property.GetValue(site.Node);
                var donor = FragmentShape.Classify(site.Property) switch
                {
                    PropertyKind.Fragment => value as TSqlFragment,
                    PropertyKind.FragmentList => value is IList { Count: > 0 } list ? list[0] as TSqlFragment : null,
                    _ => null,
                };
                if (donor is null)
                {
                    continue;
                }

                var key = (site.Node.GetType(), site.Property.Name);
                if (!donors.TryGetValue(key, out var entries))
                {
                    donors[key] = entries = [];
                }

                if (entries.Count < 2 && entries.All(e => e.Tree != treeIndex))
                {
                    entries.Add((treeIndex, donor));
                }
            }
        }

        return donors;
    }

    private static TSqlFragment? FindDonor(Dictionary<(Type Owner, string Property), List<(int Tree, TSqlFragment Value)>> donors, Site site, int treeIndex)
    {
        if (!donors.TryGetValue((site.Node.GetType(), site.Property.Name), out var entries))
        {
            return null;
        }

        return entries.FirstOrDefault(e => e.Tree != treeIndex).Value;
    }

    /// <summary>Sets a null fragment, or adds to an empty list, a copy of the donor value. Returns the undo action.</summary>
    private static Action? MutateWithDonor(Site site, TSqlFragment donor)
    {
        var (node, property, _) = site;
        switch (FragmentShape.Classify(property))
        {
            case PropertyKind.Fragment:
                property.SetValue(node, FragmentExtensions.DeepClone(donor));
                return () => property.SetValue(node, null);

            case PropertyKind.FragmentList:
                var list = (IList)property.GetValue(node)!;
                list.Add(FragmentExtensions.DeepClone(donor));
                return () => list.RemoveAt(list.Count - 1);

            default:
                return null;
        }
    }

    /// <summary>
    /// A value for a settable property that no corpus tree sets: a default instance of the first concrete ScriptDom type
    /// that fits a fragment property, or an enum value different from the current one. Null when there is none.
    /// </summary>
    private static object? SyntheticValue(PropertyInfo property, object? current)
    {
        switch (FragmentShape.Classify(property))
        {
            case PropertyKind.Fragment:
                var target = property.PropertyType;
                return typeof(TSqlFragment).Assembly.GetTypes()
                    .Where(t => t.IsClass && !t.IsAbstract && target.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
                    .OrderBy(t => t.FullName, StringComparer.Ordinal)
                    .Select(Activator.CreateInstance)
                    .FirstOrDefault();

            case PropertyKind.Value:
                var underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (!underlying.IsEnum)
                {
                    return null;
                }

                if (current is null)
                {
                    var names = Enum.GetValues(underlying);
                    return names.Length > 0 ? names.GetValue(0) : null;
                }

                // Any integer that the enum does not hold now, so the value certainly differs from the current one.
                var unused = Convert.ToInt64(current) == 12345 ? 54321 : 12345;
                return Enum.ToObject(underlying, unused);

            default:
                return null;
        }
    }

    /// <summary>Every (node, property) of the tree, with the path to it. Collected before any mutation.</summary>
    private static void Collect(TSqlFragment node, string path, List<Site> sites)
    {
        foreach (var property in FragmentShape.Properties(node.GetType()))
        {
            var propertyPath = $"{path}.{property.Name}";
            switch (FragmentShape.Classify(property))
            {
                case PropertyKind.Fragment:
                    sites.Add(new Site(node, property, propertyPath));
                    if (property.GetValue(node) is TSqlFragment child)
                    {
                        Collect(child, propertyPath, sites);
                    }
                    break;

                case PropertyKind.FragmentList:
                    sites.Add(new Site(node, property, propertyPath));
                    var index = 0;
                    foreach (var item in (IEnumerable)property.GetValue(node)!)
                    {
                        if (item is TSqlFragment listed)
                        {
                            Collect(listed, $"{propertyPath}[{index}]", sites);
                        }
                        index++;
                    }
                    break;

                default:
                    sites.Add(new Site(node, property, propertyPath));
                    break;
            }
        }
    }

    /// <summary>
    /// Applies one mutation to the site and returns the action that undoes it, or null when the site has no value to
    /// change (a null child, an empty list, or an enum with one value).
    /// </summary>
    private static Action? Mutate(Site site)
    {
        var (node, property, _) = site;
        switch (FragmentShape.Classify(property))
        {
            case PropertyKind.Text:
                var text = (string?)property.GetValue(node);
                property.SetValue(node, (text ?? string.Empty) + "x");
                return () => property.SetValue(node, text);

            case PropertyKind.Value:
                var old = property.GetValue(node);
                var replacement = NextValue(property.PropertyType, old);
                if (replacement is null)
                {
                    return null;
                }

                property.SetValue(node, replacement);
                return () => property.SetValue(node, old);

            case PropertyKind.Fragment:
                var child = (TSqlFragment?)property.GetValue(node);
                if (child is null)
                {
                    return null;
                }

                property.SetValue(node, null);
                return () => property.SetValue(node, child);

            case PropertyKind.FragmentList:
                var list = (IList)property.GetValue(node)!;
                if (list.Count == 0)
                {
                    return null;
                }

                var last = list[list.Count - 1];
                list.RemoveAt(list.Count - 1);
                return () => list.Add(last);

            default:
                throw FragmentShape.Unsupported(node.GetType(), property);
        }
    }

    /// <summary>The next value of a bool, enum or number, different from <paramref name="current"/>; null when there is none.</summary>
    private static object? NextValue(Type propertyType, object? current)
    {
        var underlying = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (underlying == typeof(bool))
        {
            return current is bool b ? !b : true;
        }

        if (underlying.IsEnum)
        {
            var values = Enum.GetValues(underlying).Cast<object>().ToList();
            if (current is null)
            {
                return values.Count > 0 ? values[0] : null;
            }

            var index = values.FindIndex(v => v.Equals(current));
            for (var step = 1; step <= values.Count; step++)
            {
                var candidate = values[(index + step) % values.Count];
                if (!candidate.Equals(current))
                {
                    return candidate;
                }
            }

            return null;
        }

        if (underlying == typeof(int))
        {
            return current is int i ? i + 1 : 1;
        }

        throw new NotSupportedException($"no mutation for {propertyType}");
    }
}
