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

This is milestone 2 (SELECT). The package is not yet published. DML (INSERT, UPDATE, DELETE, MERGE) comes in milestone 3.

## Installing

Once published:

```
dotnet add package SQLScriptDOM.Fluent --prerelease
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
| Remove `ORDER BY` unless there is a row limit | `RemoveOrderBy()`. It refuses OFFSET and WITH TIES, which need ORDER BY. |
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
    .FetchNext(10);
```

`Offset` needs an ORDER BY first, and `FetchNext` needs an `Offset`. In the example above the `OrderBy` comes before `Offset`, so it is accepted.

SQL Server also rejects an ORDER BY in a subquery, a derived table or a CTE unless the query has TOP or OFFSET. The builders refuse that
(`Subquery`, `In`, `Exists`, `AsDerivedTable` and `With`), so `RemoveOrderBy()` comes first in BrM's operation 6.

## Names and quoting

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

## Differences from OracleSqlParser.Fluent

Names match wherever the concept is the same. These differ, and each has a reason:

| Member | Oracle Fluent | This library | Reason |
|---|---|---|---|
| `Sql.Select(...)` with mixed items | `Select(params SqlNode[])` | `Select(params TSqlFragment[])` | No common base class in ScriptDom for an expression and a select element. |
| `Sql.Func` return | `FunctionCall` | `ScalarExpression` | COALESCE, NULLIF, LEFT and RIGHT are their own nodes in ScriptDom. |
| `Distinct`, `Over` on a call | receiver `FunctionCall` | receiver `ScalarExpression`, which throws on a non-call | Same reason as `Sql.Func`. DISTINCT and OVER together are refused, since SQL Server rejects them. |
| `Sql.Expr` | returns `Expression`, a condition or a scalar | returns `ScalarExpression` only | ScriptDom has separate scalar and condition types, and `ParseExpression` reads scalars only. Conditions are built with `Eq`, `And` and so on. |
| `Sql.Case` | `Case()` and `Case(operand)` | `Case()` only | Searched CASE only. A simple CASE is not in this milestone. |
| `Sql.Case` result | `CaseExpression` | `SearchedCaseExpression` | ScriptDom's node for a searched CASE. |
| `Sql.Window()` and `OVER` | `WindowSpec` | `OverClause` | ScriptDom's window node. |
| `OrderBy`, `OrderByDesc` | `NullsOrdering` overloads | none | T-SQL has no NULLS FIRST or LAST. |
| `Minus` | set difference on a statement | arithmetic `Minus` on an expression, and `Except` on a statement | T-SQL names the set operator `EXCEPT`. |
| `FetchFirst`, `FetchFirstPercent`, `WithTies` | `FetchFirst`, `FetchFirstPercent` | `Top`, `TopPercent`, `WithTies` and `FetchNext` | T-SQL has `TOP` and `FETCH NEXT`. |
| `Offset` | `Offset(long)`, `Offset(Expression)` | the same, and it needs ORDER BY | T-SQL needs ORDER BY before OFFSET, and refuses TOP with it. |
| `Expression.Not`, `And`, `Or` | on `Expression` | on `BooleanExpression` | Scalars and conditions are different types. |
| `Eq`, `Like`, `In`, `IsNull` and the others | return `Expression` | return `BooleanComparisonExpression` or `BooleanExpression` | ScriptDom's condition types. |
| `Sql.Lit(bool)` | yes | no | T-SQL has no boolean literal. |
| `Sql.Lit(string)` | a string | a string, and `Sql.LitN` for `N'...'` | Unicode literals are a T-SQL form. |
| `Sql.Lit(double)` | `RealLiteral` form | scientific notation, such as `1E-1` | T-SQL reads `0.1` as numeric. |
| `Sql.Table` | yes | yes | Added in this milestone. |
| `InsertInto` and the other DML factories | yes | not in this milestone | DML is milestone 3. |
| `Negate` | yes | yes | Added in this milestone. |
| `Concat` | yes | no | T-SQL concatenation is `+`, which is `Plus`. ScriptDom has no `\|\|` operator. |
| `AsDerivedTable(Identifier)`, `AsDerivedTable(string)`, `RemoveOrderBy()` | no | yes | New in both libraries. |
| `TSqlFragmentFluentExtensions` (the class with `ToSql` and `Validate`) | `SqlNodeFluentExtensions` | `TSqlFragmentFluentExtensions` | The name follows the node base type, `TSqlFragment`. The members match. |

## Not covered

- Milestone 3: INSERT, UPDATE, DELETE, MERGE and OUTPUT.
- Simple CASE, CAST, CONVERT, TRY_CAST, TRY_CONVERT, PARSE, TRY_PARSE and IIF. They have their own syntax. Use `Sql.Expr`, which
  the parser reads back.
- Table hints (`WITH (NOLOCK)`), locking hints and query hints.
- Schema-qualified function names, such as `dbo.fn(x)`.
- ORDER BY on a set operation (`UNION`), which the builders refuse. Set operations take their ORDER BY from the whole statement.
- Windows with frames, and window names.
- Azure SQL and SQL Server versions before 2019.
- Byte-identical output. The printed text is the generator's standard form.

## Versioning

The library is at 0.x. Until 1.0, a minor release may change a member's name or shape.
The public API is frozen with the analyzers: every public member is listed in `PublicAPI.Shipped.txt` or `PublicAPI.Unshipped.txt`.
