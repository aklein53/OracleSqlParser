using System.Reflection;
using OracleSqlParser;
using OracleSqlParser.Fluent;
using Xunit.Abstractions;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// For every node of a varied set of statements and every required child or list (a non-nullable node or list property of the core
/// AST), the part is set to null on a clone. The clone must be refused by <c>TryToSql</c> and <c>TryValidate</c> without an exception
/// other than the refusal, and the generated check must name that part. The properties are found here by reflection, so the test does not
/// depend on the generator it checks.
/// </summary>
public class RequiredPartMatrixTests(ITestOutputHelper output)
{
    internal static readonly string[] Statements =
    [
        "SELECT e.*, d.dname FROM emp e, dept d WHERE e.deptno = d.deptno(+) AND e.sal > :min GROUP BY ROLLUP(a) ORDER BY 1 DESC NULLS LAST",
        "WITH x (a, b) AS (SELECT 1, 2 FROM dual) SELECT CASE WHEN a > 1 THEN 'x' ELSE 'z' END, CAST(b AS NUMBER(10,2)) FROM x UNION ALL SELECT 1, 2 FROM dual",
        "SELECT a FROM t WHERE a BETWEEN 1 AND 2 AND b LIKE 'x%' AND c IS NOT NULL AND EXISTS (SELECT 1 FROM u WHERE u.x = t.a) AND d > ANY (SELECT 1 FROM dual)",
        "SELECT a FROM t START WITH a = 1 CONNECT BY PRIOR a = b",
        "SELECT a FROM t ORDER BY a OFFSET 5 ROWS FETCH NEXT 10 ROWS ONLY",
        "SELECT a FROM t FOR UPDATE OF a NOWAIT",
        "SELECT a, COUNT(*) FROM t GROUP BY a HAVING COUNT(*) > 1 ORDER BY a FETCH FIRST 5 ROWS ONLY",
        "SELECT DISTINCT a FROM t t1 WHERE EXISTS (SELECT 1 FROM u WHERE u.k = t1.a) UNION SELECT b FROM v",
        "SELECT * FROM t PIVOT (SUM(x) FOR y IN ('a' AS a, 'b' AS b))",
        "SELECT * FROM t UNPIVOT (v FOR k IN (a, b))",
        "SELECT * FROM t SAMPLE (10)",
        "SELECT * FROM JSON_TABLE(:j, '$[*]' COLUMNS (id NUMBER PATH '$.id')) jt",
        "SELECT * FROM XMLTABLE('/r' PASSING :x COLUMNS a NUMBER PATH 'a') xt",
        "INSERT INTO t (a, b) VALUES (1, 2) RETURNING a INTO :x",
        "UPDATE t SET a = 1, (b, c) = (SELECT 1, 2 FROM dual) WHERE d = 2 RETURNING a INTO :y",
        "DELETE FROM t WHERE a = 1 RETURNING a INTO :z",
        "MERGE INTO t USING s ON (t.id = s.id) WHEN MATCHED THEN UPDATE SET t.a = s.a WHEN NOT MATCHED THEN INSERT (id) VALUES (s.id)",
        "CREATE TABLE t (id NUMBER(10) PRIMARY KEY, name VARCHAR2(20 CHAR) DEFAULT 'x' NOT NULL)",
        "CREATE INDEX i ON t (a, b)",
        "ALTER TABLE t ADD (c NUMBER DEFAULT 1 NOT NULL)",
        "CREATE OR REPLACE VIEW v AS SELECT a FROM t WITH CHECK OPTION",
        "BEGIN FOR i IN 1..10 LOOP IF i > 5 THEN NULL; END IF; END LOOP; END;",
        "SELECT SUM(x) OVER (PARTITION BY d ORDER BY s ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) FROM t JOIN u ON t.id = u.id LEFT JOIN v ON v.a = u.a",
        "SELECT a FROM t WHERE (a, b) IN ((1, 2), (3, 4))",
        "SELECT CAST(a AS VARCHAR2(10)), a || 'x', -b, (a + 1) * 2, TRIM(c) FROM t",
        "SELECT x FROM t WHERE a IN (SELECT b FROM u) AND a NOT BETWEEN 1 AND 2 AND NOT b IS NULL",
    ];

    private static readonly MethodInfo FindRequired =
        typeof(SqlNodeFluentExtensions).Assembly.GetType("OracleSqlParser.Fluent.RequiredParts")!
            .GetMethod("Find", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>The generated check's answer for one node: the first required part that is not set, as (node type, property).</summary>
    private static (string Node, string Part)? Find(SqlNode node)
    {
        object? boxed = FindRequired.Invoke(null, [node]);
        return boxed is null ? null : ((string, string))boxed;
    }

    /// <summary>The non-nullable node and list properties of a type, found by reflection.</summary>
    private static List<PropertyInfo> RequiredProperties(Type type, NullabilityInfoContext ctx) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.DeclaringType != typeof(SqlNode) && p.GetIndexParameters().Length == 0)
            .Where(p => typeof(SqlNode).IsAssignableFrom(p.PropertyType) || IsList(p.PropertyType))
            .Where(p => ctx.Create(p).ReadState != NullabilityState.Nullable)
            .ToList();

    private static bool IsList(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>);

    /// <summary>Nulls each required part of each node, one at a time, and checks the refusal. Returns the number of cases run.</summary>
    private static int RunMatrix(Func<PropertyInfo, bool> selectProperty, List<string> failures)
    {
        var ctx = new NullabilityInfoContext();
        int cases = 0;
        foreach (var sql in Statements)
        {
            var parsed = SqlParser.Parse(sql);
            Assert.True(parsed.Success, $"does not parse: {sql}: {string.Join("; ", parsed.Errors)}");
            var root = parsed.Script;
            root.ToSql();
            var nodes = root.Descendants().ToList();
            foreach (var node in nodes)
                Assert.Null(Find(node));

            for (int i = 0; i < nodes.Count; i++)
            {
                var type = nodes[i].GetType();
                foreach (var prop in RequiredProperties(type, ctx).Where(selectProperty))
                {
                    cases++;
                    string label = $"{sql} :: {type.Name}.{prop.Name} (node {i})";
                    var clone = root.DeepClone();
                    var target = clone.Descendants().ElementAt(i);
                    prop.SetValue(target, null);
                    try
                    {
                        if (clone.TryToSql(out _, out _)) failures.Add(label + ": TryToSql printed the tree");
                        if (clone.TryValidate(out _)) failures.Add(label + ": TryValidate accepted the tree");
                        var found = Find(target);
                        if (found != (type.Name, prop.Name)) failures.Add($"{label}: the check named {found?.ToString() ?? "nothing"}");
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{label}: threw {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }
        return cases;
    }

    [Fact]
    public void EveryRequiredChildSetToNullIsRefused()
    {
        var failures = new List<string>();
        int cases = RunMatrix(p => !IsList(p.PropertyType), failures);
        output.WriteLine($"required child cases: {cases}");
        Assert.True(cases > 0);
        Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(40)));
    }

    [Fact]
    public void EveryRequiredListSetToNullIsRefused()
    {
        var failures = new List<string>();
        int cases = RunMatrix(p => IsList(p.PropertyType), failures);
        output.WriteLine($"required list cases: {cases}");
        Assert.True(cases > 0);
        Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(40)));
    }
}
