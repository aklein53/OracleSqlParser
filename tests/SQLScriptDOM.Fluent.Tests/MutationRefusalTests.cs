using System.Collections;
using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Xunit.Abstractions;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Trees that print wrongly, or not at all, are refused with InvalidOperationException by ToSql, Validate and their Try forms. These tests cover
/// the read-back of a table reference, the generator's crashes, and a sweep that nulls each reference-typed property of parsed statements.
/// </summary>
public class MutationRefusalTests
{
    private readonly ITestOutputHelper output;

    public MutationRefusalTests(ITestOutputHelper output) => this.output = output;

    private static Identifier Raw(string value, QuoteType quote = QuoteType.NotQuoted) => new() { Value = value, QuoteType = quote };

    /// <summary>Asserts that ToSql, Validate, TryToSql and TryValidate all refuse the fragment with the same InvalidOperationException message.</summary>
    private static void AssertRefusedEverywhere(TSqlFragment fragment)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => fragment.ToSql());
        Assert.Throws<InvalidOperationException>(() => fragment.Validate());
        Assert.False(fragment.TryToSql(out _, out var error));
        Assert.Equal(refusal.Message, error);
        Assert.False(fragment.TryValidate(out var validateError));
        Assert.Equal(refusal.Message, validateError);
    }

    // ---- read-back of a table reference ----

    [Fact]
    public void AliasThatReadsBackAsAUnionIsRefusedNotCast()
    {
        // The printed text is SELECT * FROM dbo.T AS u UNION SELECT 1, which reads back as a set operation, not one table.
        var reference = Sql.Table("dbo.T");
        reference.Alias = Raw("u UNION SELECT 1");
        AssertRefusedEverywhere(reference);
    }

    [Fact]
    public void AliasThatReadsBackAsTwoTablesIsRefused()
    {
        // The printed text is SELECT * FROM dbo.T AS u, v, which reads back as two table references.
        var reference = Sql.Table("dbo.T");
        reference.Alias = Raw("u, v");
        AssertRefusedEverywhere(reference);
    }

    // ---- generator crashes ----

    [Fact]
    public void FunctionCallWithNoNameIsRefusedWithAMessage()
    {
        var call = new FunctionCall();
        var refusal = Assert.Throws<InvalidOperationException>(() => call.ToSql());
        Assert.Contains("has no name", refusal.Message);
        AssertRefusedEverywhere(call);
    }

    [Fact]
    public void StringLiteralWithNoValueIsRefusedWithAMessage()
    {
        var literal = new StringLiteral();
        var refusal = Assert.Throws<InvalidOperationException>(() => literal.ToSql());
        Assert.Contains("has no value", refusal.Message);
        AssertRefusedEverywhere(literal);
    }

    [Fact]
    public void OutOfRangeOperatorTypeIsRefusedWithTheCrashAsInnerException()
    {
        var binary = new BinaryExpression
        {
            BinaryExpressionType = (BinaryExpressionType)999,
            FirstExpression = Sql.Lit(1),
            SecondExpression = Sql.Lit(2),
        };
        var refusal = Assert.Throws<InvalidOperationException>(() => binary.ToSql());
        Assert.Contains("could not be printed", refusal.Message);
        Assert.NotNull(refusal.InnerException);
        Assert.False(binary.TryToSql(out _, out var error));
        Assert.Equal(refusal.Message, error);
        Assert.False(binary.TryValidate(out _));
    }

    // ---- the sweep ----

    /// <summary>Parsed statements that cover the shapes the builders make, and some they do not.</summary>
    private static readonly string[] Statements =
    [
        "SELECT a.x, b FROM dbo.T a JOIN dbo.U u ON u.id = a.id WHERE a.x > 1 ORDER BY b",
        "SELECT a FROM t UNION ALL SELECT b FROM u",
        "WITH c AS (SELECT a FROM t) SELECT c.a FROM c",
        "SELECT s.a FROM (SELECT a FROM t) AS s",
        "SELECT CASE WHEN a = 1 THEN 'x' ELSE 'y' END AS k FROM t",
        "SELECT COUNT(*) AS n, MAX(b) FROM t GROUP BY a HAVING COUNT(*) > 1",
        "SELECT TOP 10 a FROM t ORDER BY a DESC",
        "SELECT a FROM t ORDER BY a OFFSET 5 ROWS FETCH NEXT 10 ROWS ONLY",
        "SELECT a FROM t WHERE a IN (1, 2, 3) AND b IS NOT NULL",
        "SELECT a FROM t WHERE EXISTS (SELECT 1 FROM u WHERE u.id = t.id)",
        "SELECT ROW_NUMBER() OVER (PARTITION BY a ORDER BY b) AS rn FROM t",
        "SELECT CAST(a AS INT), CONVERT(VARCHAR(10), b, 101) FROM t",
        "SELECT a + b * 2, -c, a / NULLIF(b, 0) FROM t",
        "SELECT N'text', 1.5e2, 0x1F FROM t",
        "SELECT a FROM t WHERE a LIKE 'x%'",
        "SELECT a FROM t CROSS JOIN u LEFT JOIN v ON v.id = u.id",
        "SELECT DISTINCT a, b FROM t WHERE b BETWEEN 1 AND 5",
        "SELECT a FROM t UNION SELECT b FROM u INTERSECT SELECT c FROM v",
        "SELECT t.* FROM t WHERE t.a = @p",
        "SELECT a FROM [dbo].[Order Lines] AS ol WHERE ol.[Id] = 1",
    ];

    /// <summary>Every fragment in the tree, parents before children, in a fixed order, so a clone's nodes line up with the original's.</summary>
    private static List<TSqlFragment> Walk(TSqlFragment root)
    {
        var nodes = new List<TSqlFragment>();
        void Visit(TSqlFragment node)
        {
            nodes.Add(node);
            foreach (var property in FragmentShape.Properties(node.GetType()))
            {
                switch (FragmentShape.Classify(property))
                {
                    case PropertyKind.Fragment:
                        if (property.GetValue(node) is TSqlFragment child) Visit(child);
                        break;
                    case PropertyKind.FragmentList:
                        if (property.GetValue(node) is IEnumerable items)
                        {
                            foreach (var item in items)
                            {
                                if (item is TSqlFragment listed) Visit(listed);
                            }
                        }

                        break;
                }
            }
        }

        Visit(root);
        return nodes;
    }

    [Fact]
    public void NullingAnyReferencePropertyNeverMakesTheChecksThrow()
    {
        var mutations = 0;
        var refusals = 0;
        var failures = new List<string>();

        foreach (var sql in Statements)
        {
            var statement = RoundTrip.ParseStatement(sql);
            var nodes = Walk(statement);

            // Every non-null reference-typed property (a fragment or a string) of every node. Position and token properties are not in this list.
            var targets = new List<(int Node, string Property)>();
            for (var i = 0; i < nodes.Count; i++)
            {
                foreach (var property in FragmentShape.Properties(nodes[i].GetType()))
                {
                    var kind = FragmentShape.Classify(property);
                    if ((kind == PropertyKind.Fragment || kind == PropertyKind.Text) && property.GetValue(nodes[i]) is not null)
                        targets.Add((i, property.Name));
                }
            }

            foreach (var (index, name) in targets)
            {
                var copy = statement.DeepClone();
                var node = Walk(copy)[index];
                var property = FragmentShape.Properties(node.GetType()).Single(p => p.Name == name);
                if (!property.CanWrite) continue;
                property.SetValue(node, null);
                mutations++;

                var label = $"{sql} / node {index} ({node.GetType().Name}).{name} = null";
                try
                {
                    if (!copy.TryToSql(out _, out _)) refusals++;
                }
                catch (Exception exception)
                {
                    failures.Add($"TryToSql threw {exception.GetType().Name}: {label}: {exception.Message}");
                }

                try
                {
                    if (!copy.TryValidate(out _)) refusals++;
                }
                catch (Exception exception)
                {
                    failures.Add($"TryValidate threw {exception.GetType().Name}: {label}: {exception.Message}");
                }
            }
        }

        output.WriteLine($"Mutation sweep: {Statements.Length} statements, {mutations} single-property nulls, {refusals} refusals returned by TryToSql or TryValidate.");
        Assert.Empty(failures);
        Assert.True(mutations > 400, $"Only {mutations} mutations ran; the sweep is supposed to cover every reference property.");
    }
}
