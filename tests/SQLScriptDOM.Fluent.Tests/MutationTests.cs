using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLScriptDOM.Fluent;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Shows the comparer is not blind: every compared property of every node of every parseable corpus tree, when changed in a
/// clone, must make the clone unequal to the original.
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

        var mutations = 0;
        var derivedSites = 0;
        var emptySites = 0;
        var pairsCovered = new HashSet<(string Type, string Property)>();
        var pairsSeen = new HashSet<(string Type, string Property)>();
        var misses = new List<string>();

        foreach (var (name, tree) in trees)
        {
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
                if (site.Property.SetMethod is null && FragmentShape.Classify(site.Property) != PropertyKind.FragmentList)
                {
                    derivedSites++;
                    continue;
                }

                var revert = Mutate(site);
                if (revert is null)
                {
                    emptySites++;
                    continue;
                }

                mutations++;
                pairsCovered.Add(pair);
                try
                {
                    if (FragmentComparer.StructurallyEqual(tree, clone))
                    {
                        misses.Add($"{name}: {site.Path} ({pair.Item1}.{pair.Item2}) was mutated but the trees compare equal");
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

        output.WriteLine($"ScriptDom {typeof(TSqlFragment).Assembly.GetName().Version}: {trees.Count} parseable trees");
        output.WriteLine($"mutations={mutations} distinct (type, property) pairs mutated={pairsCovered.Count} of {pairsSeen.Count} seen");
        output.WriteLine("pairs seen but never mutated (every instance null, empty or read-only): " +
            string.Join(", ", pairsSeen.Where(p => !pairsCovered.Contains(p)).OrderBy(p => p.Type).ThenBy(p => p.Property).Select(p => $"{p.Type}.{p.Property}")));
        output.WriteLine($"sites not mutated: read-only derived={derivedSites}, null or empty={emptySites}");
        output.WriteLine($"seconds={clock.Elapsed.TotalSeconds:F1}");
        Assert.Empty(misses.Take(50));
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
