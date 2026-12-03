using System.Diagnostics.CodeAnalysis;

namespace OracleSqlParser.Fluent;

/// <summary>
/// The checks behind <c>Validate</c> and <c>ToSql</c>: the tree must be complete, and the printed SQL must parse for the target
/// Oracle version and read back as the same tree. The core generator checks neither, so it would print <c>SET </c> or
/// <c>ON </c> with nothing after them.
/// </summary>
internal static class Validation
{
    /// <summary>
    /// Prints <paramref name="node"/> and checks the result. Completeness is checked first, so the messages name the missing
    /// part and not a parse error. Statements, scripts and expressions are then reparsed for <paramref name="target"/>, and the
    /// reparsed tree must equal the node. A table reference is reparsed as the only item of <c>SELECT * FROM</c>. Other node types
    /// are checked for completeness only.
    /// </summary>
    /// <returns>The printed SQL.</returns>
    internal static string Print(SqlNode node, SqlScriptGeneratorOptions options, OracleVersion? target)
    {
        CheckComplete(node);
        string sql = new SqlScriptGenerator(options).Generate(node);
        if (node is TableReference table)
        {
            // A lone table reference cannot be parsed on its own, so it is checked where it is read: as the only FROM item of
            // SELECT * FROM. The text returned is the reference's own text, as for an expression.
            if (table is NamedTable { Name.Count: > 2 } named)
                throw new InvalidOperationException(
                    $"The table reference '{sql}' has {named.Name.Count} name parts; a table name has at most two (schema.table).");
            CheckReferenceInSelect(table, sql, options, target);
            return sql;
        }
        var parse = new ParseOptions { OracleVersion = target ?? NewestVersion() };
        switch (node)
        {
            case SqlScript script:
            {
                var result = SqlParser.Parse(sql, parse);
                ThrowIfErrors(result.Errors, target, sql, null);
                CheckSameTree(script, result.Script, sql);
                break;
            }
            case Statement statement:
            {
                Statement parsed;
                try
                {
                    parsed = SqlParser.ParseStatement(sql, parse);
                }
                catch (ParseException ex)
                {
                    // ParseStatement reports only its first diagnostic; Parse reports every one.
                    var errors = SqlParser.Parse(sql, parse).Errors;
                    ThrowIfErrors(errors.Count > 0 ? errors : ex.Errors, target, sql, null);
                    throw;
                }
                CheckSameTree(statement, parsed, sql);
                break;
            }
            case Expression expression:
            {
                Expression parsed;
                try
                {
                    parsed = SqlParser.ParseExpression(sql, parse);
                }
                catch (ParseException ex)
                {
                    ThrowIfErrors(ex.Errors, target, sql, null);
                    throw;
                }
                CheckSameTree(expression, parsed, sql);
                break;
            }
        }
        return sql;
    }

    /// <summary>The query <c>SELECT * FROM table</c>, the smallest statement that reads a table reference back.</summary>
    private static SelectStatement WrapInSelect(TableReference table) => new()
    {
        Body = new QuerySpecification
        {
            SelectList = [new StarSelectItem()],
            From = new FromClause { Tables = [table] },
        },
    };

    /// <summary>
    /// The check behind <c>Validate</c>. A statement, script, expression or table reference is printed and reparsed, as <c>ToSql</c>
    /// does. Any other node gets the completeness check only, because the generator cannot print it alone and nothing is printed here.
    /// </summary>
    internal static void Check(SqlNode node, OracleVersion? target)
    {
        if (node is SqlScript or Statement or Expression or TableReference) Print(node, new SqlScriptGeneratorOptions(), target);
        else CheckComplete(node);
    }

    /// <summary>
    /// Throws <see cref="ArgumentNullException"/> naming <paramref name="paramName"/> when one of the names is null. The argument that
    /// the name came from is the caller's, so the report names the array or parameter the caller passed, not the name parser's.
    /// </summary>
    internal static void RejectNullNames(IEnumerable<string?> names, string paramName)
    {
        if (names.Any(n => n is null)) throw new ArgumentNullException(paramName, "A name in the list is null.");
    }

    /// <summary>
    /// Throws <paramref name="error"/> when it is not null. A guard check returns the exception its method would throw, or null, and
    /// the method calls this, so the rule is written once and the predicate reports the same exception.
    /// </summary>
    internal static void Throw(Exception? error)
    {
        if (error is not null) throw error;
    }

    /// <summary>
    /// Reports a guard check to a <c>Can*</c> predicate: true when <paramref name="error"/> is null, otherwise false with its message.
    /// </summary>
    internal static bool Report(Exception? error, [NotNullWhen(false)] out string? reason)
    {
        if (error is null)
        {
            reason = null;
            return true;
        }
        reason = error.Message;
        return false;
    }

    /// <summary>
    /// Runs a builder helper that reports a bad argument by throwing <see cref="ArgumentException"/>, and returns that exception instead
    /// of throwing it, so a guard check can report it. <see cref="ArgumentNullException"/> is not caught: it is a caller bug, and the check
    /// lets it propagate as the method does. On success <paramref name="value"/> holds the result and the return value is null.
    /// </summary>
    internal static ArgumentException? Try<T>(Func<T> build, out T? value) where T : class
    {
        try
        {
            value = build();
            return null;
        }
        catch (ArgumentNullException)
        {
            throw;
        }
        catch (ArgumentException ex)
        {
            value = null;
            return ex;
        }
    }

    /// <summary>Throws when the tree has a missing part, or a shape that a fluent call would print as invalid SQL.</summary>
    internal static void CheckComplete(SqlNode node)
    {
        CheckNoCycle(node);
        var all = node.Descendants().ToList();
        // The checks in CheckParts never dereference a part that is not set, so they run first and keep their messages (a FOR UPDATE
        // refusal that does not depend on the missing part still wins). The missing part is reported after them, before printing.
        CheckParts(all);
        Validation.Throw(MissingPartError(all));
    }

    /// <summary>
    /// The first required part that is not set, or null. <c>RequiredParts.Find</c> is generated from the non-nullable node and list
    /// properties of the core AST, so every required part is covered. The printer cannot print a tree with one of them missing.
    /// </summary>
    private static InvalidOperationException? MissingPartError(IEnumerable<SqlNode> all)
    {
        foreach (var n in all)
            if (RequiredParts.Find(n) is { } missing) return Incomplete(MissingPartMessage(missing.Node, missing.Part));
        return null;
    }

    /// <summary>
    /// The message for a required part that is not set. The wording of the parts that were reported first, in the style of the other
    /// completeness messages, is kept; every other required part gets the generic message.
    /// </summary>
    private static string MissingPartMessage(string node, string part) => (node, part) switch
    {
        ("SelectStatement", "Body") => "A SELECT has no query body.",
        ("ExpressionSelectItem", "Expression") => "A select item has no expression.",
        ("WhereClause", "Condition") => "A WHERE clause has no condition.",
        ("HavingClause", "Condition") => "A HAVING clause has no condition.",
        ("OrderByItem", "Expression") => "An ORDER BY item has no expression.",
        ("ExpressionGrouping", "Expression") => "A GROUP BY item has no expression.",
        ("JoinTable", "Left") => "A join has no left table.",
        ("JoinTable", "Right") => "A join has no right table.",
        ("BinaryExpression", "Left") => "A binary expression has no left operand.",
        ("BinaryExpression", "Right") => "A binary expression has no right operand.",
        ("UnaryExpression", "Operand") => "A unary expression has no operand.",
        ("SetOperation", "Left") => "A set operation has no left query.",
        ("SetOperation", "Right") => "A set operation has no right query.",
        ("ParenthesizedQuery", "Query") => "A parenthesized query has no query.",
        ("SubqueryExpression", "Query") => "A subquery has no query.",
        ("SubqueryTable", "Query") => "A FROM subquery has no query.",
        ("CommonTableExpression", "Query") => "A WITH item has no query.",
        ("Argument", "Value") => "A function argument has no value.",
        ("SetItem", "Value") => "A SET item has no value.",
        ("UpdateStatement", "Target") => "UPDATE has no target table.",
        ("DeleteStatement", "Target") => "DELETE has no target table.",
        ("InsertStatement", "Target") => "INSERT has no target table.",
        ("WhenClause", "When") => "A WHEN clause has no condition.",
        ("WhenClause", "Then") => "A WHEN clause has no result.",
        ("BetweenExpression", "Low") => "BETWEEN has no lower bound.",
        ("InExpression", "Value") => "IN has no value to test.",
        ("CastExpression", "Value") => "CAST has no value.",
        ("ParenthesizedExpression", "Inner") => "A parenthesized expression has no inner expression.",
        ("ParenthesizedTable", "Inner") => "A parenthesized table has no inner table.",
        ("ReturningItem", "Expression") => "A RETURNING item has no expression.",
        _ => $"A {node} has no {part}: a required part was never set (null).",
    };

    /// <summary>The checks that throw for a bad tree, in the order they always ran. The walk has been done, and <paramref name="all"/> holds the nodes.</summary>
    private static void CheckParts(List<SqlNode> all)
    {
        foreach (var n in all) CheckStatementParts(n);
        foreach (var n in all)
        {
            if (n is NamedTable { Name.Count: 0 })
                throw Incomplete("A table name is empty. A table was never set, such as a MERGE source that was not given with Using.");
            if (n is ColumnReference { Parts.Count: 0 })
                throw Incomplete("A column reference has no name, such as a column that was never set.");
        }
        foreach (var n in all)
        {
            if (n is InsertStatement insert) CheckInsertWidth(insert);
        }
        foreach (var n in all)
        {
            if (n is FunctionCall { Quantifier: QuantifierKind.Distinct or QuantifierKind.Unique } call) CheckDistinctCall(call);
        }
        foreach (var n in all)
        {
            if (n is SelectStatement { ForUpdate: not null } select) CheckForUpdate(select);
        }
        foreach (var n in all)
        {
            if (n is SubqueryTable derived) CheckDerivedTableQuery(derived.Query);
        }
    }

    /// <summary>
    /// Throws when a node is its own ancestor, which happens when a statement is passed into its own tree (for example
    /// <c>q.Where(Sql.Col("x").In(q))</c>). Such a tree has no finite printed form, and <c>Descendants</c> would never end. A null entry
    /// in a list is reported after the walk, as an incomplete tree.
    /// </summary>
    private static void CheckNoCycle(SqlNode root) => Validation.Throw(FindCycle(root, out var nullEntry) ?? nullEntry);

    /// <summary>
    /// The error for attaching <paramref name="tree"/> to a query, or null when it may be attached. The tree must not contain a cycle, and
    /// when <paramref name="attachTo"/> is given, it must not contain that query by reference: attaching it would put the query inside its
    /// own tree. A tree that contains <paramref name="attachTo"/> is a cycle, so it is refused as a cycle. When <paramref name="intoBody"/> is
    /// true, the tree goes inside the statement's query block, so reaching that block is a cycle too. Otherwise (ORDER BY, OFFSET, FETCH, WITH,
    /// a set operation's new node) the block may be shared: a plain set operation shares a body without its statement, and that is no cycle. Null entries in a list are not
    /// reported here; the completeness check reports them, so a guard check that runs before a copy does not change its outcome.
    /// </summary>
    internal static InvalidOperationException? CycleError(SqlNode tree, SqlNode? attachTo = null, bool intoBody = false)
    {
        if (FindCycle(tree, out _) is { } cycle) return cycle;
        // A plain set operation shares the other query's body without the statement itself. A tree attached inside that body which
        // reaches the body would put the body inside its own tree; attached elsewhere, reaching the body is only sharing.
        bool reachesStatement = attachTo is not null && Reaches(tree, attachTo);
        bool reachesBody = intoBody && attachTo is SelectStatement { Body: { } body } && Reaches(tree, body);
        if (reachesStatement || reachesBody)
            return new InvalidOperationException(
                "The tree contains itself: the query passed in contains the statement it would be attached to, which would put the statement inside its own tree. Build the inner query separately.");
        return null;
    }

    /// <summary>
    /// The check that a caller-supplied node may be attached to <paramref name="receiver"/>, a statement the builder is about to change:
    /// <paramref name="node"/> must not be null, and must not contain a cycle or the receiver (see <see cref="CycleError"/>). A null node
    /// throws <see cref="ArgumentNullException"/> naming <paramref name="paramName"/>, which is why the callers run it after their other
    /// null checks. Returns the refusal, or null when the node may be attached.
    /// </summary>
    internal static InvalidOperationException? AttachError(SqlNode receiver, SqlNode? node, string paramName, bool intoBody = false)
    {
        ArgumentNullException.ThrowIfNull(node, paramName);
        return CycleError(node, receiver, intoBody) ?? NestedWithFunctionError(node);
    }

    /// <summary>
    /// <see cref="AttachError(SqlNode, SqlNode?, string, bool)"/> for a list of nodes. A null entry is skipped here: the caller reports null
    /// entries itself, before this check, so a null is never hidden behind a cycle.
    /// </summary>
    internal static InvalidOperationException? AttachError(SqlNode receiver, IEnumerable<SqlNode?> nodes, string paramName, bool intoBody = false)
    {
        ArgumentNullException.ThrowIfNull(nodes, paramName);
        foreach (var node in nodes)
            if (node is not null && (CycleError(node, receiver, intoBody) ?? NestedWithFunctionError(node)) is { } error) return error;
        return null;
    }

    /// <summary>
    /// Walks the tree for a cycle, and returns the error for the first one found, or null. A null list entry is not a cycle: it is
    /// returned in <paramref name="nullEntry"/> and the walk goes on, so a cycle found later is still reported first.
    /// </summary>
    private static InvalidOperationException? FindCycle(SqlNode root, out InvalidOperationException? nullEntry)
    {
        // onPath holds the nodes from the root down to the node being walked; finished holds the nodes whose subtrees are done.
        var onPath = new HashSet<SqlNode>(ReferenceEqualityComparer.Instance);
        var finished = new HashSet<SqlNode>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(SqlNode Node, bool Leaving)>();
        nullEntry = null;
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
            if (finished.Contains(node)) continue;
            if (onPath.Contains(node))
                return new InvalidOperationException(
                    "The tree contains itself: a statement or expression is inside its own tree, so it has no finite printed form. Build the inner query separately.");
            onPath.Add(node);
            stack.Push((node, true));
            foreach (var child in node.GetChildren())
            {
                // A null entry in a list is a part that was never set. The walk skips it, so a cycle found later is still reported
                // first, as it was before; the entry is reported after the walk.
                if (child is null) nullEntry ??= Incomplete($"A {node.GetType().Name} has an empty entry in a list: a part was never set (null).");
                else stack.Push((child, false));
            }
        }
        return null;
    }

    /// <summary>True when <paramref name="target"/> is <paramref name="root"/> or one of its descendants, compared by reference.</summary>
    private static bool Reaches(SqlNode root, SqlNode target)
    {
        var seen = new HashSet<SqlNode>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<SqlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (ReferenceEquals(node, target)) return true;
            if (!seen.Add(node)) continue;
            foreach (var child in node.GetChildren())
                if (child is not null) stack.Push(child);
        }
        return false;
    }

    /// <summary>
    /// The rules for <c>FOR UPDATE</c> on a statement. <c>ForUpdate</c> applies them when the clause is set, and
    /// <see cref="CheckComplete"/> applies them again when the tree is printed, because a query that is already inside a
    /// parenthesized body can change afterwards (for example <c>Distinct</c> or <c>OrderBy</c> on it). Both must give the same answer,
    /// so the rules live here only.
    /// </summary>
    /// <param name="statement">The statement, which need not have a <c>FOR UPDATE</c> clause yet.</param>
    /// <exception cref="InvalidOperationException">The statement breaks one of the rules.</exception>
    internal static void CheckForUpdate(SelectStatement statement)
    {
        RejectRowLimit(statement);
        var body = statement.Body;
        while (body is ParenthesizedQuery parenthesized)
        {
            // A query that is not set is a missing part, reported by the completeness check, so this rule has nothing to say about it.
            var inner = parenthesized.Query;
            if (inner is null) return;
            RejectRowLimit(inner);
            if (inner.OrderBy is not null)
                throw new InvalidOperationException("FOR UPDATE cannot follow a parenthesized query with ORDER BY (ORA-00907).");
            body = inner.Body;
        }
        if (body is null) return;
        var query = body as QuerySpecification
            ?? throw new InvalidOperationException($"ForUpdate requires a query block; the statement body is a {body.GetType().Name}.");
        if (query.Quantifier is QuantifierKind.Distinct or QuantifierKind.Unique)
            throw new InvalidOperationException("FOR UPDATE cannot be used with DISTINCT or UNIQUE (ORA-01786).");
        if (query.GroupBy is not null)
            throw new InvalidOperationException("FOR UPDATE cannot be used with GROUP BY (ORA-01786).");
        if (query.Having is not null)
            throw new InvalidOperationException("FOR UPDATE cannot be used with HAVING (ORA-01786).");
    }

    /// <summary>Rejects <c>FOR UPDATE</c> on a query with <c>OFFSET</c> or <c>FETCH</c>, which Oracle 19c rejects (ORA-02014).</summary>
    private static void RejectRowLimit(SelectStatement statement)
    {
        if (statement.Offset is not null || statement.Fetch is not null)
            throw new InvalidOperationException("FOR UPDATE cannot be used with OFFSET or FETCH: Oracle rejects that combination (ORA-02014).");
    }

    /// <summary>
    /// A <c>DISTINCT</c> call cannot have a <c>KEEP</c> clause, and cannot have a window with <c>ORDER BY</c>. Oracle rejects both
    /// (ORA-30482, ORA-30487). The builder refuses them when it is called, but a window can change after it is attached, and a
    /// property can be set directly, so the check runs again when the tree is printed.
    /// </summary>
    private static void CheckDistinctCall(FunctionCall call)
    {
        if (call.Keep is not null)
            throw new InvalidOperationException("A DISTINCT call has a KEEP clause, which Oracle rejects (ORA-30482). Remove the DISTINCT or the KEEP.");
        if (call.Over?.OrderBy is not null)
            throw new InvalidOperationException(
                "A DISTINCT call has a window with ORDER BY, which Oracle rejects (ORA-30487). Remove the ORDER BY from the window, or the DISTINCT.");
    }

    /// <summary>The required parts of each statement and query block, checked before the generic walk so the messages name them.</summary>
    private static void CheckStatementParts(SqlNode node)
    {
        switch (node)
        {
            case UpdateStatement { Set.Items.Count: 0 }:
                throw Incomplete("UPDATE has no SET items. Add one with Set.");
            case SetClause { Items.Count: 0 }:
                throw Incomplete("A SET clause has no items. Add one with Set.");
            case MergeStatement merge:
                if (Placeholders.IsMissing(merge.Source)) throw Incomplete("MERGE has no USING source. Set one with Using.");
                if (Placeholders.IsMissing(merge.On)) throw Incomplete("MERGE has no ON condition. Set one with On.");
                if (merge.Clauses is { Count: 0 }) throw Incomplete("MERGE has no WHEN MATCHED or WHEN NOT MATCHED clause. Add one.");
                break;
            case InsertStatement insert when !HasRows(insert):
                throw Incomplete("INSERT has neither VALUES nor a query. Add a row with Values, or a query with Query.");
            case QuerySpecification { SelectList.Count: 0 }:
                throw Incomplete("A SELECT list is empty.");
        }
    }

    /// <summary>True when an <c>INSERT</c> has a <c>VALUES</c> row, a <c>VALUES</c> record or a query.</summary>
    private static bool HasRows(InsertStatement insert) =>
        insert.Query is not null || insert.Values is { Record: not null } || insert.Values?.Rows is { Count: > 0 };

    /// <summary>
    /// When an <c>INSERT</c> has a column list and a query, the query's leftmost query block must select as many items as there
    /// are columns. A star item makes the count unknown, so the check is skipped for it.
    /// </summary>
    private static void CheckInsertWidth(InsertStatement insert)
    {
        if (insert.Columns is not { Count: > 0 } || insert.Query is null) return;
        var block = LeftmostBlock(insert.Query);
        if (block?.SelectList is null || block.SelectList.Any(item => item is StarSelectItem)) return;
        if (block.SelectList.Count != insert.Columns.Count)
            throw new InvalidOperationException(
                $"INSERT lists {insert.Columns.Count} column(s) but its query selects {block.SelectList.Count} item(s); they must match.");
    }

    /// <summary>The query block that a set operation or parenthesized query starts with, or null for a <c>VALUES</c> list.</summary>
    private static QuerySpecification? LeftmostBlock(SelectStatement? query) => query is null ? null : Leftmost(query.Body);

    private static QuerySpecification? Leftmost(QueryExpression? body) => body switch
    {
        QuerySpecification block => block,
        SetOperation op => Leftmost(op.Left),
        ParenthesizedQuery paren => LeftmostBlock(paren.Query),
        _ => null,
    };

    /// <summary>
    /// The newest Oracle version the core parser defines. A null target means "round-trip check only", so the SQL is parsed with the
    /// most permissive rules: a construct that any version accepts is accepted. The largest value is taken, so a new version in the
    /// core is picked up without a change here.
    /// </summary>
    internal static OracleVersion NewestVersion() =>
        (OracleVersion)Enum.GetValues<OracleVersion>().Max(v => (int)v);

    /// <summary>Throws when the printed text has parse errors. <paramref name="subject"/> names what was checked; null means the printed SQL.</summary>
    private static void ThrowIfErrors(IReadOnlyList<ParseError> errors, OracleVersion? target, string sql, string? subject)
    {
        if (errors.Count == 0) return;
        var messages = string.Join("; ", errors.Select(e => e.Message));
        string version = target is { } v ? $"Oracle {(int)v}" : $"the newest Oracle version the parser knows (Oracle {(int)NewestVersion()}), with no target given";
        throw new InvalidOperationException($"{subject ?? "The printed SQL"} is not valid for {version}: {messages}. SQL: {sql}");
    }

    /// <summary>
    /// Checks a lone table reference the only way it can be read back: as the only item of <c>SELECT * FROM</c>. The messages name the
    /// reference's own text and say it was checked inside that statement, so they do not read as a SELECT the caller printed.
    /// </summary>
    private static void CheckReferenceInSelect(TableReference table, string own, SqlScriptGeneratorOptions options, OracleVersion? target)
    {
        var wrapper = WrapInSelect(table);
        string wrapped = new SqlScriptGenerator(options).Generate(wrapper);
        var parse = new ParseOptions { OracleVersion = target ?? NewestVersion() };
        string subject = $"The table reference '{own}', checked inside SELECT * FROM,";
        Statement parsed;
        try
        {
            parsed = SqlParser.ParseStatement(wrapped, parse);
        }
        catch (ParseException ex)
        {
            // ParseStatement reports only its first diagnostic; Parse reports every one.
            var errors = SqlParser.Parse(wrapped, parse).Errors;
            ThrowIfErrors(errors.Count > 0 ? errors : ex.Errors, target, wrapped, subject);
            throw;
        }
        if (!SqlNodeComparer.StructurallyEqual(wrapper, parsed))
            throw new InvalidOperationException($"{subject} does not read back as the same tree: {wrapped}");
    }

    /// <summary>
    /// Refuses a query that cannot be a <c>FROM</c> subquery: one with <c>FOR UPDATE</c>, which Oracle rejects there (ORA-00907).
    /// <c>From(subquery, alias)</c>, <c>AsDerivedTable</c> and <see cref="CheckComplete"/> all apply it.
    /// </summary>
    internal static void CheckDerivedTableQuery(SelectStatement? query) => Throw(DerivedTableQueryError(query));

    /// <summary>The error <see cref="CheckDerivedTableQuery"/> throws, or null. Used by the guard checks, which report it without throwing.</summary>
    internal static InvalidOperationException? DerivedTableQueryError(SelectStatement? query)
    {
        if (query?.ForUpdate is not null)
            return new InvalidOperationException(
                "A FROM subquery cannot have FOR UPDATE: Oracle rejects it (ORA-00907). Remove the FOR UPDATE from the subquery.");
        return query is null ? null : NestedWithFunctionError(query);
    }

    /// <summary>
    /// Refuses a tree that holds a query with <c>WITH FUNCTION</c> or <c>WITH PROCEDURE</c> anywhere but the top level. Oracle rejects a
    /// nested declaration with ORA-32034, in a derived table, a subquery, an <c>IN</c> list or <c>EXISTS</c>, a common table expression, or
    /// a set operation's other query. A top-level <c>INSERT</c> or <c>MERGE</c> that holds one fails the same way without the
    /// <c>WITH_PLSQL</c> hint, which Fluent does not print. A plain common table expression is not a declaration, and is accepted.
    /// The root is checked too, so the caller passes the query it would attach.
    /// </summary>
    internal static InvalidOperationException? NestedWithFunctionError(SqlNode tree)
    {
        // A walk of its own, not Descendants(): the tree may contain a cycle (Sql.Exists accepts one, and the cycle is refused later), and
        // a node seen once is not walked again, so the walk ends.
        var seen = new HashSet<SqlNode>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<SqlNode>();
        stack.Push(tree);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!seen.Add(node)) continue;
            if (node is SelectStatement { With: { Declarations.Count: > 0 } })
                return new InvalidOperationException(
                    "A query with WITH FUNCTION or WITH PROCEDURE cannot be nested here: Oracle rejects a declaration outside the top-level " +
                    "statement (ORA-32034). A top-level INSERT or MERGE that holds one also needs the WITH_PLSQL hint, which Fluent does not " +
                    "print. Print the declaration as text instead.");
            foreach (var child in node.GetChildren())
                if (child is not null) stack.Push(child);
        }
        return null;
    }

    private static void CheckSameTree(SqlNode built, SqlNode parsed, string sql)
    {
        if (!SqlNodeComparer.StructurallyEqual(built, parsed))
            throw new InvalidOperationException($"The printed SQL does not read back as the same tree: {sql}");
    }

    private static InvalidOperationException Incomplete(string message) => new(message);
}
