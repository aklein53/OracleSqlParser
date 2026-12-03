# SQLScriptDOM.Fluent

Fluent builders and edits for [Microsoft ScriptDom](https://github.com/microsoft/SqlScriptDOM) T-SQL syntax trees. It is the
T-SQL twin of `OracleSqlParser.Fluent`: the same member names, overload patterns and failure behaviour, so an application that keeps
an Oracle query builder and a T-SQL query builder can read them line for line.

The builders return ordinary ScriptDom nodes (`SelectStatement`, `QuerySpecification`, `ScalarExpression`, `BooleanExpression`, ...),
so the generator, the parser and `FragmentComparer` work on them unchanged.

The guarantee: every tree the builders produce is the tree ScriptDom's parser returns for the SQL they print. Parentheses that the
printed text needs are inserted as `ParenthesisExpression` or `BooleanParenthesisExpression` nodes, and names are read by ScriptDom's own
parser. `ToSql` and `Validate` check this at run time: they print the tree, parse the text with the target's parser, and compare the two
trees with `FragmentComparer`. A tree that would print as different SQL is refused.

Version 1.0 covers SELECT. DML (INSERT, UPDATE, DELETE, MERGE) is planned for a 1.x release.

## Installing

```
dotnet add package SQLScriptDOM.Fluent
```

The package depends on `Microsoft.SqlServer.TransactSql.ScriptDom` 170.x, at a minimum version, so a newer 170.x ScriptDom can be used
instead. It targets net8.0 and net10.0. It is not AOT-compatible: the comparer and the deep clone reflect over ScriptDom's fragment types.

## Building from source

```
dotnet build OracleSqlParser.slnx -c Release -warnaserror
dotnet test tests/SQLScriptDOM.Fluent.Tests -c Release
```

Add `-p:CI=true` to the test run to test net8.0 as well, when the .NET 8 runtime is installed.

## Quick start

Parse a template, then edit it the way BrM's `TSqlTemplateBuilder` does. The edits are made in place on the parsed tree:

```csharp
using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLScriptDOM.Fluent;

var tree = new TSql170Parser(true).Parse(
    new StringReader("SELECT a.AssetID, x FROM dbo.Assets a JOIN dbo.T t ON t.id = a.id ORDER BY x"), out _);
var statement = (SelectStatement)((TSqlScript)tree).Batches[0].Statements[0];

statement.RemoveOrderBy();
statement.LeftJoin("dbo.U", Sql.Col("u.id").Eq(Sql.Col("t.id")));
statement.AddColumn(
    Sql.Func("MAX", Sql.Case().When(Sql.Col("t.name").Eq(Sql.Lit("v")), Sql.Col("t.value"))),
    Sql.Id("Value"));

string sql = statement.ToSql(new SqlScriptGeneratorOptions { IncludeSemicolons = false });
```

`sql` is the checked text: the statement, with `MAX(CASE WHEN t.name = 'v' THEN t.value END) AS Value` added, the `ORDER BY` removed, and
the `LEFT OUTER JOIN` attached to the last FROM item.

The same edits, from BrM's table:

| BrM operation | Call |
|---|---|
| Remove `ORDER BY` unless there is a row limit | `RemoveOrderBy()`. It refuses any TOP (plain, PERCENT or WITH TIES) and OFFSET, because removing the order changes the rows a row limit returns. Check for TOP and OFFSET first, as the quick start does. |
| Append `MAX(CASE WHEN a.b = 'v' THEN c.d END) AS alias` | `AddColumn(Sql.Func("MAX", Sql.Case().When(...)), Sql.Id("alias"))` |
| Append `a.b AS alias` | `AddColumn(Sql.Col("a.b"), Sql.Id("alias"))` |
| Left-join a table to the last FROM item | `LeftJoin(table, on)` |
| Append to `GROUP BY`, reusing the select nodes | `GroupBy(params ScalarExpression[])`, with the same node in both places |
| Print the query as a derived table `(...) "alias"` | `AsDerivedTable("\"alias\"")`, then `From(...)` |

Qualifying bare columns (`x` becomes `q.x`) is BrM's own logic and is not part of this library.

## Building from scratch

```csharp
var select = Sql.Select("a.AssetID", "x")
    .From("dbo.Assets", "a")
    .Join("dbo.T", "t", Sql.Col("t.id").Eq(Sql.Col("a.id")))
    .Where(Sql.Col("a.status").Eq(Sql.Lit("open")))
    .OrderBy("x")
    .Offset(0)
    .FetchFirst(10);
```

`Offset` needs an ORDER BY first, and `FetchFirst` needs an `Offset`. ScriptDom prints the clause as `FETCH NEXT`, which reads back as the same tree. In the example above the `OrderBy` comes before `Offset`, so it is accepted.

SQL Server also rejects an ORDER BY in a subquery, a derived table or a CTE unless the query has TOP or OFFSET. The builders refuse that
(`Subquery`, `In`, `Exists`, `AsDerivedTable` and `With`), so `RemoveOrderBy()` comes first in BrM's operation 6.

SQL Server also rejects `FOR BROWSE` in a subquery, a derived table, a CTE and on either side of a set operation (Msg 176, and Msg 198 or 156 for a
set operation). The builders that make a query nested refuse it, and `FOR XML` and `FOR JSON` are still accepted in a subquery.

A condition, expression, query or table reference that contains the statement it is attached to, such as `s.Where(Sql.Exists(s))`, is refused by
the method at the call, with `InvalidOperationException`. It is not left for `ToSql` to refuse.

## Names and quoting

- A function name may be schema-qualified (`Sql.Func("dbo.fn", ...)`, printed `dbo.fn(...)`). A quoted name needs a schema: `[dbo].[fn]` is
  accepted, and `[MAX]` alone is refused (SQL Server Msg 102).
- A name is a string, never SQL, except `Sql.Expr`. Names are read with ScriptDom's own parser, so `Sql.Col("[Order Lines].Id")`
  and `Sql.Col("\"Name\"")` read as the parser reads them.
- Quoting is kept. `Sql.Col("Name")` is unquoted, `Sql.Col("[Name]")` is bracketed and `Sql.Col("\"Name\"")` is double-quoted. Each prints
  as it was given. A `]` inside brackets is doubled.
- An unquoted SQL Server reserved word is refused, for example `Sql.Col("select")`, `As("from")` and `Sql.Id("order")`. Quote it
  (`[select]`) to use it.
- `Sql.Bind("id")` prints `@id`. A name that is not a valid variable name, such as `1x` or `@@ROWCOUNT`, is refused.
- `Sql.Star()` is `*`, and `Sql.Star("t")` is `t.*`. Both are wildcards, not expressions, so they print inside `COUNT(*)` or as a select
  item.
- `Sql.Lit(string)` is a character literal, and `Sql.LitN(string)` is `N'...'`. A date, a time with an offset or a date and time is
  printed as an ISO string in a `CAST`, so it does not depend on language or DATEFORMAT settings.
- A decimal or integer that fits no int is a numeric literal, as the parser reads it. A negative number is a unary minus over a positive
  literal, which is how the parser reads it.
- A floating-point value is written in scientific notation (`0.1` is `1E-1`), because T-SQL reads `0.1` as a numeric literal.

## Versions and `target: null`

`ToSql` and `Validate` take a target. The default is SQL Server 2019 (`SqlVersion.Sql150`), and the SQL is parsed with the 2019 parser.
Targets 2022 (`Sql160`) and 2025 (`Sql170`) are accepted. Earlier versions throw `ArgumentOutOfRangeException`.

Pass `target: null` to check the round trip only. The SQL is parsed with the newest parser ScriptDom ships, and nothing checks a version.
The builders still refuse what SQL Server 2019 rejects, whatever the target.

Expressions that are plain function calls to ScriptDom are not refused, because no parser rejects them. `Sql.Expr("GREATEST(a, b)")` is
printed for a 2019 target. The check does not know that GREATEST is a 2022 function. The same is true of any other newer built-in.

## Printing without checks

`ToSql` is the checked path. The generator is still available, and it prints without any check:

```csharp
new Sql170ScriptGenerator(new SqlScriptGeneratorOptions { IncludeSemicolons = false }).GenerateScript(statement, out var sql);
```

## Using the builders without exceptions

A builder that throws leaves its statement unchanged: each method runs its checks before it makes any change. So catching the exception
is safe, and the statement can be edited again. The `SelectExtensions` documentation states this for each method that throws.

When a caller would rather not catch, the library decides with a predicate. Each guarded method has a `Can*` predicate that takes the
same arguments and a trailing `out string? reason`:

| Method | Predicate |
|---|---|
| `AddColumn` (four overloads) | `CanAddColumn` |
| `AddColumns` | `CanAddColumns` |
| `LeftJoin` (three overloads) | `CanLeftJoin` |
| `GroupBy` (two overloads) | `CanGroupBy` |
| `AsDerivedTable` (two overloads) | `CanAsDerivedTable` |
| `From` (four overloads) | `CanFrom` |
| `With` | `CanWith` |

A predicate returns false exactly when the method would throw `InvalidOperationException` or an `ArgumentException` other than
`ArgumentNullException`. `reason` is that exception's message, and the predicate changes nothing. A null argument still throws
`ArgumentNullException`, and every method checks its null arguments first, in parameter order, before any other check.
`ArgumentNullException`. `CanAddColumns` and the `CanGroupBy` overloads take an array rather than `params`, because a trailing `out`
parameter must come last.
`CanFrom(subquery, alias)` and `CanAsDerivedTable` report the refusals of a derived table, which name `AsDerivedTable`, as the
methods have always done.

`TryToSql` and `TryValidate` do the same for printing and checking. They return false, with the message in `error`, exactly when
`ToSql` or `Validate` would throw `InvalidOperationException`. A target before SQL Server 2019 still throws `ArgumentOutOfRangeException`,
since that is a caller bug and not a property of the SQL.

The example drops a column that a template cannot take, and checks the result without an exception:

```csharp
var skipped = new List<string>();

// A template whose body is a UNION has no single select list, so the column is not added and the reason says why.
if (statement.CanAddColumn(Sql.Col("t.AssetType"), "Type", out var reason))
    statement.AddColumn(Sql.Col("t.AssetType"), "Type");
else
    skipped.Add(reason);

if (statement.TryToSql(out var sql, out var error))
    Save(sql);        // the checked text, as ToSql returns it
else
    Reject(error);
```

A bare star is `*` with no qualifier. `SelectItemExtensions.IsBareStar` reports one, and `MixesBareStar` reports a bare star in a list with
other items. SQL Server accepts `SELECT *, x`, so this is information only: no builder refuses it.

## Differences from OracleSqlParser.Fluent

Names match wherever the concept is the same. These differ, and each has a reason:

| Member | Oracle Fluent | This library | Reason |
|---|---|---|---|
| `Sql.Select(...)` with mixed items | `Select(params SqlNode[])` | `Select(params TSqlFragment[])` | No common base class in ScriptDom for an expression and a select element. |
| `Sql.Func` return | `FunctionCall` | `ScalarExpression` | COALESCE, NULLIF, LEFT and RIGHT are their own nodes in ScriptDom. |
| `Distinct`, `Over` on a call | receiver `FunctionCall` | receiver `ScalarExpression`, which throws on a non-call | Same reason as `Sql.Func`. DISTINCT and OVER together are refused, since SQL Server rejects them. |
| `Sql.Expr` | returns `Expression`, a condition or a scalar | returns `ScalarExpression` only | ScriptDom has separate scalar and condition types, and `ParseExpression` reads scalars only. Conditions are built with `Eq`, `And` and so on. |
| `Sql.Case` result | `CaseExpression` | `SearchedCaseExpression` for `Case()`, `SimpleCaseExpression` for `Case(operand)` | ScriptDom's two CASE nodes. Both are `CaseExpression`. |
| `Sql.Window()` and `OVER` | `WindowSpec` | `OverClause` | ScriptDom's window node. |
| `OrderBy`, `OrderByDesc` | `NullsOrdering` overloads | none | T-SQL has no NULLS FIRST or LAST. |
| `Minus` | set difference on a statement | arithmetic `Minus` on an expression, and `Except` on a statement | T-SQL names the set operator `EXCEPT`. |
| `FetchFirstPercent` | `FetchFirstPercent(Expression)`, `FetchFirstPercent(decimal)` | `TopPercent(decimal)` and `TopPercent(ScalarExpression)` | SQL Server's percent form is `TOP n PERCENT`, and `TopPercent` refuses values outside 0 to 100. |
| `Top` | no counterpart | `Top(long)`, `Top(ScalarExpression)` | T-SQL's TOP row limit. A non-literal count prints in parentheses, as `TOP (@n)`. `WithTies` needs TOP and ORDER BY. |
| `Offset`, `FetchFirst` | `Offset(long)`, `Offset(Expression)`, `FetchFirst(long)`, `FetchFirst(Expression)` | the same names | OFFSET needs ORDER BY and refuses TOP. A literal row count is checked (Msg 10742, 10743, 10744 and 1060, as SQL Server raises them), and a column is refused (Msg 4115). |
| `Sql.Script` | `Script(params Statement[])`, returns `SqlScript` | `Script(params TSqlStatement[])`, returns `TSqlScript` | The statements print as one batch. |
| `Sql.Func("TRIM", a, b)` | Refused | Prints `TRIM(a FROM b)` | ScriptDom reads two-argument TRIM as the FROM form. The printed SQL reads back as the same tree. |
| `Expression.Not`, `And`, `Or` | on `Expression` | on `BooleanExpression` | Scalars and conditions are different types. |
| `Eq`, `Like`, `In`, `IsNull` and the others | return `Expression` | return `BooleanComparisonExpression` or `BooleanExpression` | ScriptDom's condition types. |
| `Sql.Lit(bool)` | yes | no | T-SQL has no boolean literal. |
| `Sql.Lit(string)` | a string | a string, and `Sql.LitN` for `N'...'` | Unicode literals are a T-SQL form. |
| `Sql.Lit(double)` | `RealLiteral` form | scientific notation, such as `1E-1` | T-SQL reads `0.1` as numeric. |
| `Sql.Table` | yes | yes | |
| `InsertInto` and the other DML factories | yes | not yet | DML is planned for a 1.x release. |
| `Negate` | yes | yes | |
| `Concat` | yes | no | T-SQL concatenation is `+`, which is `Plus`. ScriptDom has no `\|\|` operator. |
| `Case(operand)` | yes | yes | A simple CASE, with `When(value, result)`. |
| `AsDerivedTable(Identifier)`, `AsDerivedTable(string)`, `RemoveOrderBy()` | no | yes | New in both libraries. |
| `TSqlFragmentFluentExtensions` (the class with `ToSql` and `Validate`) | `SqlNodeFluentExtensions` | `TSqlFragmentFluentExtensions` | The name follows the node base type, `TSqlFragment`. The members match. |
| A star beside other select items | refused (Oracle rejects `SELECT *, x`) | accepted; `SelectItemExtensions.MixesBareStar` reports it | SQL Server accepts `SELECT *, x`, so no builder refuses it. |

## Set operations: INTERSECT binds tighter

On SQL Server, INTERSECT binds tighter than UNION and EXCEPT. ScriptDom's parser reads a chain of set operators from left to right and does not
model that, so the round-trip check cannot catch a difference in grouping. The builders therefore write the grouping with parentheses: a UNION
or EXCEPT on the left of INTERSECT is parenthesized, and any set operation on the right is parenthesized. `q.Union(q2.Intersect(q3))` prints as
`SELECT ... UNION (SELECT ... INTERSECT SELECT ...)`, and `q.Intersect(q2.Union(q3))` as `(SELECT ... UNION SELECT ...) INTERSECT SELECT ...`.

## Derived tables and CTEs

The columns of a derived table or CTE must each have a name, and the names must be unique, compared without case (SQL Server Msg 8155 and
Msg 8156). A name comes from an alias or a column, looked through parentheses. A CTE name must be unique in its WITH (Msg 239). These checks are
made when `AsDerivedTable`, `From(query, alias)` or `With` is called.

## Not covered

- INSERT, UPDATE, DELETE, MERGE and OUTPUT (planned for a 1.x release).
- CAST, CONVERT, TRY_CAST, TRY_CONVERT, PARSE, TRY_PARSE and IIF. They have their own syntax. Use `Sql.Expr`, which
  the parser reads back.
- Table hints (`WITH (NOLOCK)`), locking hints and query hints.
- ORDER BY on one side of a set operation. SQL Server rejects it (Msg 156); `OrderBy` on the set operation orders the whole
  result.
- Windows with frames, and window names.
- Azure SQL and SQL Server versions before 2019.
- Byte-identical output. The printed text is the generator's standard form.

## Versioning

`OracleSqlParser.Fluent` and `SQLScriptDOM.Fluent` are twins and are released in lockstep: every release of one is a
release of both, with the same version number, even when one of them has no change. It follows
[Semantic Versioning](https://semver.org/) from 1.0. Its public surface is listed in `PublicAPI.Shipped.txt`; removing or changing
anything there needs a new major version. Minor versions add members: INSERT, UPDATE, DELETE and MERGE builders are planned
for a 1.x release. A builder that starts refusing input it used to accept, because SQL Server 2019 rejects the SQL it printed,
is treated as a bug fix and can ship in a minor or patch version; the CHANGELOG lists each one.

Printing without checks through ScriptDom's own `SqlScriptGenerator` stays supported.
