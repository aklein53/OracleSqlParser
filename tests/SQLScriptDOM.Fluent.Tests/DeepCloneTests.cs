using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

public class DeepCloneTests
{
    private const string Sql =
        "SELECT a.x, CASE WHEN a.x > 1 THEN 'hi' ELSE 'lo' END AS c, COUNT(*) AS n " +
        "FROM t AS a INNER JOIN u AS b ON a.id = b.id " +
        "WHERE a.x > 0 " +
        "GROUP BY a.x, CASE WHEN a.x > 1 THEN 'hi' ELSE 'lo' END";

    private static TSqlScript Parse(string sql)
    {
        var parser = new TSql170Parser(true);
        var tree = parser.Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);
        return (TSqlScript)tree;
    }

    private static string Print(TSqlFragment fragment)
    {
        new Sql170ScriptGenerator().GenerateScript(fragment, out var sql);
        return sql;
    }

    /// <summary>Every fragment reachable from <paramref name="root"/>, by reference.</summary>
    private static List<TSqlFragment> Nodes(TSqlFragment root)
    {
        var nodes = new List<TSqlFragment>();
        var pending = new Stack<TSqlFragment>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            nodes.Add(node);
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
                        foreach (var item in (System.Collections.IEnumerable)property.GetValue(node)!)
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

        return nodes;
    }

    [Fact]
    public void CloneIsEqualAndIndependent()
    {
        var original = Parse(Sql);
        var clone = original.DeepClone();

        Assert.True(FragmentComparer.StructurallyEqual(original, clone));
        Assert.NotSame(original, clone);

        var originalNodes = Nodes(original);
        var cloneNodes = Nodes(clone);
        var originalSet = new HashSet<TSqlFragment>(originalNodes, ReferenceEqualityComparer.Instance);
        Assert.DoesNotContain(cloneNodes, node => originalSet.Contains(node));

        var identifierBefore = originalNodes.OfType<Identifier>().First().Value;
        var cloneIdentifier = cloneNodes.OfType<Identifier>().First();
        cloneIdentifier.Value = "changed";

        Assert.False(FragmentComparer.StructurallyEqual(original, clone));
        Assert.Equal(identifierBefore, originalNodes.OfType<Identifier>().First().Value);
    }

    [Fact]
    public void ClonePrintsLikeOriginal()
    {
        var original = Parse(Sql);
        var clone = original.DeepClone();

        Assert.Equal(Print(original), Print(clone));
    }

    [Fact]
    public void SharedNodeIsComparedAndCloned()
    {
        // One ScalarExpression instance is the select element's expression and the GROUP BY item.
        var shared = (TSqlScript)Parse("SELECT a.x FROM t AS a GROUP BY a.x");
        var statement = (SelectStatement)shared.Batches[0].Statements[0];
        var spec = (QuerySpecification)statement.QueryExpression;
        var selectExpression = ((SelectScalarExpression)spec.SelectElements[0]).Expression;
        ((ExpressionGroupingSpecification)spec.GroupByClause.GroupingSpecifications[0]).Expression = selectExpression;

        var twin = Parse("SELECT a.x FROM t AS a GROUP BY a.x");
        Assert.True(FragmentComparer.StructurallyEqual(shared, twin));

        var clone = shared.DeepClone();
        Assert.True(FragmentComparer.StructurallyEqual(shared, clone));
    }

    [Fact]
    public void NullThrows()
    {
        Assert.Throws<ArgumentNullException>(() => FragmentExtensions.DeepClone<TSqlFragment>(null!));
    }
}
