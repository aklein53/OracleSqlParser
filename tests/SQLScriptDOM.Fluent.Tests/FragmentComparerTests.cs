using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

public class FragmentComparerTests(ITestOutputHelper output)
{
    private static TSqlScript Parse(string sql)
    {
        var parser = new TSql170Parser(true);
        var tree = parser.Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);
        return (TSqlScript)tree;
    }

    private static TSqlFragment FirstStatement(string sql) => Parse(sql).Batches[0].Statements[0];

    [Fact]
    public void SameTextIsEqual()
    {
        var a = FirstStatement("SELECT a, b FROM t WHERE x = 1");
        var b = FirstStatement("SELECT a, b FROM t WHERE x = 1");

        Assert.True(FragmentComparer.StructurallyEqual(a, b));
        Assert.Null(FragmentComparer.FirstDifference(a, b));
    }

    [Fact]
    public void FormattingDoesNotMatter()
    {
        var a = FirstStatement("select a from t");
        var b = FirstStatement("SELECT   a\nFROM t");

        Assert.True(FragmentComparer.StructurallyEqual(a, b));
    }

    [Fact]
    public void DifferentColumnIsUnequal()
    {
        var a = FirstStatement("SELECT a FROM t");
        var b = FirstStatement("SELECT b FROM t");

        Assert.False(FragmentComparer.StructurallyEqual(a, b));
        var difference = FragmentComparer.FirstDifference(a, b);
        Assert.NotNull(difference);
        Assert.EndsWith("'a' vs 'b'", difference);
    }

    [Theory]
    [InlineData("[a]", "\"a\"")]
    [InlineData("[a]", "a")]
    [InlineData("[a]", "A")]
    [InlineData("\"a\"", "a")]
    [InlineData("\"a\"", "A")]
    [InlineData("a", "A")]
    public void QuoteTypeAndCaseMatter(string left, string right)
    {
        var a = FirstStatement($"SELECT {left} FROM t");
        var b = FirstStatement($"SELECT {right} FROM t");

        Assert.False(FragmentComparer.StructurallyEqual(a, b));
        Assert.NotNull(FragmentComparer.FirstDifference(a, b));
    }

    [Fact]
    public void NullClauseDiffersFromEmptyClause()
    {
        var withEmpty = (SelectStatement)FirstStatement("SELECT a FROM t GROUP BY a");
        var withNull = (SelectStatement)FirstStatement("SELECT a FROM t GROUP BY a");
        var spec1 = (QuerySpecification)withEmpty.QueryExpression;
        var spec2 = (QuerySpecification)withNull.QueryExpression;
        spec1.GroupByClause = new GroupByClause();
        spec2.GroupByClause = null;

        Assert.False(FragmentComparer.StructurallyEqual(withEmpty, withNull));
        Assert.NotNull(FragmentComparer.FirstDifference(withEmpty, withNull));
    }

    [Fact]
    public void NullsAreEqualAndOneNullIsNot()
    {
        var statement = FirstStatement("SELECT a FROM t");

        Assert.True(FragmentComparer.StructurallyEqual(null, null));
        Assert.False(FragmentComparer.StructurallyEqual(statement, null));
        Assert.False(FragmentComparer.StructurallyEqual(null, statement));
    }

    [Fact]
    public void UnsupportedPropertyTypeThrows()
    {
        var fragment = new UnsupportedFragment();

        var ex = Assert.Throws<NotSupportedException>(() => FragmentComparer.StructurallyEqual(fragment, new UnsupportedFragment()));
        Assert.Contains("UnsupportedFragment.Map", ex.Message);
        Assert.Throws<NotSupportedException>(() => FragmentComparer.FirstDifference(fragment, new UnsupportedFragment()));
    }

    [Fact]
    public void EveryScriptDomPropertyTypeIsHandled()
    {
        var types = typeof(TSqlFragment).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(TSqlFragment).IsAssignableFrom(t))
            .ToList();

        var properties = 0;
        var kinds = new Dictionary<PropertyKind, int>();
        var unhandled = new List<string>();
        foreach (var type in types)
        {
            foreach (var property in FragmentShape.Properties(type))
            {
                properties++;
                var kind = FragmentShape.Classify(property);
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                if (kind == PropertyKind.Unsupported)
                {
                    unhandled.Add($"{type.Name}.{property.Name} of type {property.PropertyType}");
                }
            }
        }

        output.WriteLine($"ScriptDom {typeof(TSqlFragment).Assembly.GetName().Version}: {types.Count} fragment types, {properties} compared properties");
        foreach (var (kind, count) in kinds.OrderBy(k => k.Key))
        {
            output.WriteLine($"  {kind}: {count}");
        }

        Assert.Empty(unhandled);
    }

    [Fact]
    public void IgnoredPropertiesAreTheOnlyPositionAndTokenPropertiesOnTheBase()
    {
        var basePropertyNames = typeof(TSqlFragment)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal);

        Assert.Equal(
            new[] { "FirstTokenIndex", "FragmentLength", "LastTokenIndex", "ScriptTokenStream", "StartColumn", "StartLine", "StartOffset" },
            basePropertyNames);
        Assert.Equal(basePropertyNames, FragmentShape.IgnoredProperties.OrderBy(n => n, StringComparer.Ordinal));
    }
}

/// <summary>A fragment with a property type the comparer does not model.</summary>
public class UnsupportedFragment : TSqlFragment
{
    public Dictionary<string, int> Map { get; set; } = new();

    public override void Accept(TSqlFragmentVisitor visitor) { }
}
