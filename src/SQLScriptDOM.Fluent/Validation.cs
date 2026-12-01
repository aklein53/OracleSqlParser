using System.Collections;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// The checks behind <c>Validate</c> and <c>ToSql</c>: the target is a supported version, the tree is complete and is not its own ancestor, and the
/// printed SQL parses for the target and reads back as the same tree.
/// </summary>
internal static class Validation
{
    /// <summary>Checks <paramref name="fragment"/>, printing it with the default options. Nodes that cannot be parsed alone get the completeness check only.</summary>
    internal static void Check(TSqlFragment fragment, SqlVersion? target)
    {
        Print(fragment, new SqlScriptGeneratorOptions(), target);
    }

    /// <summary>
    /// Checks and prints <paramref name="fragment"/>. Completeness is checked first, so the messages name a missing part and not a parse error.
    /// Then the SQL is parsed for <paramref name="target"/> and the reparsed tree must equal the fragment.
    /// </summary>
    /// <returns>The printed SQL.</returns>
    internal static string Print(TSqlFragment fragment, SqlScriptGeneratorOptions options, SqlVersion? target)
    {
        var parser = ParserFor(target);
        if (!IsCheckable(fragment))
            throw new InvalidOperationException(
                $"A {fragment.GetType().Name} cannot be checked on its own, so it is not printed. Check or print the statement, expression or query that contains it.");
        CheckComplete(fragment);
        var sql = Generate(fragment, options);

        var reparsed = Reparse(fragment, parser, sql, target);
        var difference = FragmentComparer.FirstDifference(fragment, reparsed);
        if (difference is not null)
            throw new InvalidOperationException($"The printed SQL does not read back as the same tree: {difference}. The SQL was:\n{sql}");
        return sql;
    }

    /// <summary>The parser for a target. Null means the newest parser ScriptDom ships, for a round-trip check without a version check.</summary>
    internal static TSqlParser ParserFor(SqlVersion? target) => target switch
    {
        null => new TSql170Parser(true),
        SqlVersion.Sql150 => new TSql150Parser(true),
        SqlVersion.Sql160 => new TSql160Parser(true),
        SqlVersion.Sql170 => new TSql170Parser(true),
        _ => throw new ArgumentOutOfRangeException(
            nameof(target),
            target,
            "The target must be SQL Server 2019 (Sql150) or later, or null for the round-trip check only. Earlier versions are not supported."),
    };

    /// <summary>
    /// Statements, scripts, queries, expressions, conditions and table references are printed and parsed back. Any other node (a select element, a
    /// WHERE clause, and so on) cannot be checked alone, so it is refused rather than printed unchecked.
    /// </summary>
    private static bool IsCheckable(TSqlFragment fragment) =>
        fragment is TSqlScript or TSqlStatement or QueryExpression or ScalarExpression or BooleanExpression or TableReference;

    /// <summary>
    /// Prints the fragment with the generator, as it is. A table reference prints on its own, such as <c>(SELECT ...) AS s</c>, and the
    /// generator's text is the text that is checked.
    /// </summary>
    private static string Generate(TSqlFragment fragment, SqlScriptGeneratorOptions options)
    {
        var generator = new Sql170ScriptGenerator(options);
        // A query is printed as the body of a SELECT, since the generator cannot print a query block alone. The body is not copied.
        var printed = fragment is QueryExpression query ? new SelectStatement { QueryExpression = query } : fragment;
        try
        {
            generator.GenerateScript(printed, out var sql);
            return sql;
        }
        catch (Exception crash) when (crash is NullReferenceException or ArgumentOutOfRangeException)
        {
            // The generator crashes on a part it cannot print, such as a missing function name or an out-of-range operator type. The crash is a
            // refusal of the tree, so it is reported as one, with the crash kept as the inner exception.
            throw new InvalidOperationException($"The tree could not be printed: a part is missing or invalid ({crash.Message}).", crash);
        }
    }

    /// <summary>Parses the printed SQL for the target and returns the part of it that corresponds to <paramref name="fragment"/>.</summary>
    private static TSqlFragment Reparse(TSqlFragment fragment, TSqlParser parser, string sql, SqlVersion? target)
    {
        var where = TargetName(target);
        switch (fragment)
        {
            case ScalarExpression:
            {
                var expression = parser.ParseExpression(new StringReader(sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                return expression;
            }
            case BooleanExpression:
            {
                var condition = parser.ParseBooleanExpression(new StringReader(sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                return condition;
            }
            case QueryExpression:
            {
                var script = parser.Parse(new StringReader(sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                return OnlyStatement(script, where, sql).QueryExpression!;
            }
            case TableReference:
            {
                // The table reference is read back as the FROM item of a SELECT, since ScriptDom cannot parse one alone.
                var script = parser.Parse(new StringReader("SELECT * FROM " + sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                return ReadBackTableReference(OnlyStatement(script, where, sql), where, sql);
            }
            case TSqlStatement:
            {
                var script = parser.Parse(new StringReader(sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                if (script is TSqlScript { Batches.Count: 1 } one && one.Batches[0].Statements.Count == 1) return one.Batches[0].Statements[0];
                throw new InvalidOperationException($"The printed SQL is not one statement for {where}. The SQL was:\n{sql}");
            }
            default:
            {
                var script = parser.Parse(new StringReader(sql), out var errors);
                ThrowIfErrors(errors, where, sql);
                return script;
            }
        }
    }

    /// <summary>
    /// The table reference of a parsed <c>SELECT * FROM ...</c>. The printed text can read back as something else (an alias that carries
    /// a UNION, say), so a body that is not one query block with one FROM table is refused rather than cast.
    /// </summary>
    private static TableReference ReadBackTableReference(SelectStatement select, string where, string sql)
    {
        if (select.QueryExpression is QuerySpecification { FromClause.TableReferences.Count: 1 } query)
            return query.FromClause.TableReferences[0];
        throw new InvalidOperationException($"The printed SQL does not read back as one table reference for {where}. The SQL was:\n{sql}");
    }

    /// <summary>The one statement of a parsed script, which a table reference is printed inside, as the FROM of a SELECT.</summary>
    private static SelectStatement OnlyStatement(TSqlFragment tree, string where, string sql)
    {
        if (tree is TSqlScript { Batches.Count: 1 } script && script.Batches[0].Statements.Count == 1 && script.Batches[0].Statements[0] is SelectStatement select)
            return select;
        throw new InvalidOperationException($"The printed SQL is not one SELECT for {where}. The SQL was:\n{sql}");
    }

    private static void ThrowIfErrors(IList<ParseError> errors, string where, string sql)
    {
        if (errors.Count == 0) return;
        var first = errors[0];
        throw new InvalidOperationException($"The printed SQL does not parse for {where}: {first.Message} (line {first.Line}). The SQL was:\n{sql}");
    }

    private static string TargetName(SqlVersion? target) => target is null ? "the newest parser (no version check)" : target.Value.ToString();

    /// <summary>
    /// Throws when the tree has a missing part, or a node is its own ancestor. Only two checks are made: a SELECT needs a body and a select list, and
    /// a tree must not contain itself (see <see cref="CycleRefusal"/>).
    /// </summary>
    internal static void CheckComplete(TSqlFragment fragment)
    {
        if (CycleRefusal(fragment) is { } cycle) throw cycle;
        foreach (var node in Nodes(fragment))
        {
            if (node is QuerySpecification { SelectElements.Count: 0 })
                throw new InvalidOperationException("A query block has no select list. Give it at least one item.");
            if (node is FunctionCall { FunctionName: null })
                throw new InvalidOperationException("A function call has no name. Build it with Sql.Func.");
            if (node is StringLiteral { Value: null })
                throw new InvalidOperationException("A string literal has no value.");
            if (node is not SelectStatement select) continue;
            if (select.QueryExpression is null)
                throw new InvalidOperationException("A SELECT has no query body. Build it with Sql.Select.");
            if (select.QueryExpression is QuerySpecification { SelectElements.Count: 0 })
                throw new InvalidOperationException("A SELECT has no select list. Give it at least one item.");
        }
    }

    /// <summary>
    /// The refusal for a tree that contains itself, or null. A node is refused when the walk reaches it again while it is still on the path from
    /// <paramref name="root"/> down to the node being walked: a query or expression inside its own tree has no finite printed form or copy. A node
    /// reached by two paths that do not loop is not a cycle. When <paramref name="receiver"/> is given, the tree is also refused when it reaches
    /// that node by reference, which is a query that contains the statement it is being attached to. The walk is iterative, so a deep tree does
    /// not overflow the stack, and it returns the refusal rather than throwing, so the Can* predicates can use it.
    /// </summary>
    internal static InvalidOperationException? CycleRefusal(TSqlFragment root, TSqlFragment? receiver = null)
    {
        // onPath holds the nodes from the root down to the node being walked; finished holds the nodes whose subtrees are done.
        var onPath = new HashSet<TSqlFragment>(ReferenceEqualityComparer.Instance);
        var finished = new HashSet<TSqlFragment>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(TSqlFragment Node, bool Leaving)>();
        stack.Push((root, false));
        while (stack.Count > 0)
        {
            var (node, leaving) = stack.Pop();
            if (leaving)
            {
                onPath.Remove(node);
                finished.Add(node);
                continue;
            }

            if (receiver is not null && ReferenceEquals(node, receiver)) return ContainsItself();
            if (finished.Contains(node)) continue;
            if (onPath.Contains(node)) return ContainsItself();
            onPath.Add(node);
            stack.Push((node, true));
            foreach (var child in Children(node)) stack.Push((child, false));
        }

        return null;
    }

    private static InvalidOperationException ContainsItself() =>
        new("The tree contains itself: a query or expression is inside its own tree, so it has no finite printed form. Build the inner query separately.");

    /// <summary>Every node reachable from <paramref name="root"/>, the root included, each once.</summary>
    private static IEnumerable<TSqlFragment> Nodes(TSqlFragment root)
    {
        var seen = new HashSet<TSqlFragment>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<TSqlFragment>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!seen.Add(node)) continue;
            yield return node;
            foreach (var child in Children(node)) stack.Push(child);
        }
    }

    /// <summary>The non-null fragment children of a node: its fragment properties and the items of its fragment lists.</summary>
    private static IEnumerable<TSqlFragment> Children(TSqlFragment node)
    {
        foreach (var property in FragmentShape.Properties(node.GetType()))
        {
            switch (FragmentShape.Classify(property))
            {
                case PropertyKind.Fragment:
                    if (property.GetValue(node) is TSqlFragment child) yield return child;
                    break;
                case PropertyKind.FragmentList:
                    if (property.GetValue(node) is IEnumerable items)
                    {
                        foreach (var item in items)
                        {
                            if (item is TSqlFragment listed) yield return listed;
                        }
                    }

                    break;
            }
        }
    }
}
