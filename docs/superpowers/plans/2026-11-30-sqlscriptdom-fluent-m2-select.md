# SQLScriptDOM.Fluent Milestone 2 (SELECT) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** SELECT builders and edit methods, `ToSql`/`Validate`, and SQL Server integration tests. Together these cover
everything BrM's `TSqlTemplateBuilder` does, with names that match OracleSqlParser.Fluent. Oracle Fluent gains the two
members the twin needs.

**Architecture:**
- Extension methods on ScriptDom nodes, plus a static `Sql` factory in namespace `SQLScriptDOM.Fluent`, the same shape as
  `src/OracleSqlParser.Fluent`.
- Every builder returns ordinary ScriptDom nodes.
- `ToSql` checks a tree in three steps: completeness checks, then printing with `Sql170ScriptGenerator`, then reparsing with
  the target's `TSql{N}Parser(true)` and comparing with `FragmentComparer` (milestone 1).
- Oracle Fluent is the reference for every behaviour not stated here. Read its source and README before writing a member.

**Tech Stack:** C#, ScriptDom 170.191.0, xUnit, Testcontainers.MsSql, Microsoft.Data.SqlClient.

**Spec:** `docs/superpowers/specs/2026-11-30-tsql-fluent-design.md` (the API shape, BrM table, Versions and Names
sections). The builder rules are in the `FragmentComparer` XML remarks.

## Global Constraints

- **Names match Oracle Fluent.** Every member that exists in Oracle Fluent for the same concept uses the same name and
  overload pattern:
  - alias overloads rather than optional alias parameters;
  - `Identifier` alias overloads;
  - the same exception types;
  - a method that throws leaves the node unchanged.

  Check each against `src/OracleSqlParser.Fluent/PublicAPI.Shipped.txt`.
- **Strings are names, never SQL**, except `Sql.Expr(string)`. Nodes the caller passes in are used as given.
- **SQL Server 2019 is the floor.** Every builder refuses syntax that SQL Server 2019 rejects, for every target.
- **`ToSql` and `Validate` signatures:** `ToSql(this TSqlFragment fragment, SqlScriptGeneratorOptions? options = null,
  SqlVersion? target = SqlVersion.Sql150)` and `Validate<T>(this T fragment, SqlVersion? target = SqlVersion.Sql150)`.
  - `null` reparses with `TSql170Parser`.
  - A target below `Sql150` throws `ArgumentOutOfRangeException`.
- **Parsers:** always `initialQuotedIdentifiers: true`.
- **Follow the builder rules in the `FragmentComparer` remarks:**
  - built-in type names are emitted unquoted;
  - COALESCE, NULLIF, LEFT and RIGHT are built as `CoalesceExpression`, `NullIfExpression`, `LeftFunctionCall` and
    `RightFunctionCall`, never as `FunctionCall`;
  - CAST, CONVERT, TRY_CAST, TRY_CONVERT, PARSE, TRY_PARSE and IIF are refused by `Sql.Func`, which points to `Sql.Expr`
    (dedicated builders are a later milestone).
- **Agents:**
  - branch `sqlscriptdom/m2-<workstream>`, based on the current `main`;
  - commit trailer `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`;
  - never push, tag or publish;
  - public API changes go in `PublicAPI.Unshipped.txt`.
- **Builds:** `-warnaserror`. Existing tests must not change.

## Review Focus

1. **Identifier quoting.**
   - `Sql.Col("\"Name\"")`, `Sql.Col("[Name]")` and `Sql.Col("Name")` produce `QuoteType` `DoubleQuote`, `SquareBracket` and
     `NotQuoted`. Each prints and reads back as itself.
   - A `]` inside a bracketed name is escaped as `]]`.

   *(Task A2: `QuotedNamesKeepTheirQuoteType`.)*
2. **Reserved words.** `Sql.Col("select")`, `As("from")` and `Sql.Bind("1x")` are refused with `ArgumentException`.
   `Sql.Col("[select]")` works. *(Task A2: `ReservedAndInvalidNamesAreRefused`, using a reserved-word list taken from SQL
   Server's documentation, cross-checked by the integration tests.)*
3. **A shared node.** BrM reuses one expression in both the select list and GROUP BY.
   - `ToSql` neither throws nor loops on it.
   - Nodes reached twice are not treated as cycles. Only a real cycle is refused.

   *(Task B2: `SharedNodeInSelectAndGroupByPrints` and `TreeContainingItselfIsRefused`.)*
4. **Edits on a parsed template that already has the clause.**
   - `AndWhere` on an existing `WHERE a = 1 OR b = 2` wraps it in parentheses.
   - `GroupBy` appends to an existing `GROUP BY`.
   - `LeftJoin` attaches to the last FROM item, even when that item is already a join.

   *(Task B1: `EditsOnParsedTemplates`.)*
5. **Row limits.**
   - `OFFSET`/`FETCH` without `ORDER BY` is refused.
   - `RemoveOrderBy` on a query with `OFFSET` is refused.
   - `TOP` and `OFFSET` refuse each other.
   - `WithTies` without `ORDER BY` is refused.

   *(Task B1: `RowLimitRules`.)*

---

## Workstreams and order

- **A, B and C run in sequence in one agent**, since B and C use A's members.
- **D (integration infrastructure)** and **E (Oracle twin additions)** run in parallel with A to C, on their own branches.

### Task A1: Names and literals (`Sql.cs`, `Names.cs`, `ReservedWords.cs`, `Sql.Expressions.cs`)

**Interfaces, produced (all public, on `static class Sql`):**
- `Col(string name)` and `Col(params Identifier[] parts)`, returning `ColumnReferenceExpression`.
  - The name is 1 to 4 dotted parts.
  - Each part is unquoted, or quoted as `[...]` or `"..."`.
  - Parsing uses ScriptDom's own parser: parse `SELECT <name>` and check the result is one column reference.
- `Star()` and `Star(string qualifier)`.
- `Id(string name)` returns an `Identifier`.
- `Lit` overloads, mirroring Oracle Fluent except `bool`:

  | C# type | Prints |
  |---|---|
  | `int`, `long` | `IntegerLiteral`, or `NumericLiteral` when the value is outside int range, as the parser reads it |
  | `decimal` | `NumericLiteral` |
  | `double`, `float` | `RealLiteral` in invariant `R` format; NaN and infinity throw |
  | `string`, `char` | `StringLiteral` with `''` escaping. `IsNational` is false; a `LitN(string)` overload prints `N'...'` |
  | `DateOnly` | `CAST('yyyy-MM-dd' AS date)` |
  | `DateTime` | `CAST('yyyy-MM-ddTHH:mm:ss[.fffffff]' AS datetime2)` |
  | `DateTimeOffset` | the same, with `zzz`, `AS datetimeoffset` |

  Negative numbers are built as `UnaryExpression` with `Negative`, whichever form the parser produces. Check by round trip.
- `Null()` returns a `NullLiteral`.
- `Bind(string name)` returns a `VariableReference` `@name`.
- `Expr(string sql)` parses a scalar expression with `TSql170Parser.ParseExpression`. It throws `ArgumentException` on errors.

- [ ] Tests:
  - every overload round-trips through `RoundTrip.AssertExpression(expr, expectedSql)`. This is a test helper that prints with
    the default generator, reparses, and asserts `FragmentComparer` equality and the exact text.
  - Plus Review Focus 1 and 2.
- [ ] Implement, run, commit.

### Task A2: Expressions (`ExpressionExtensions.cs`, `Parens.cs`, `CaseBuilder.cs`, `FunctionExtensions.cs`)

**Interfaces, produced:**
- On `ScalarExpression`:
  - `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, returning `BooleanComparisonExpression`;
  - `Like`, `NotLike`, `Between`, `In(params ScalarExpression[])`, `In(SelectStatement)`, `NotIn`, `IsNull`, `IsNotNull`,
    returning `BooleanExpression`;
  - `Plus`, `Minus`, `Times`, `DividedBy`, returning `BinaryExpression`;
  - `As(string)` and `As(Identifier)`, returning `SelectScalarExpression`.
- On `BooleanExpression`: `And`, `Or`, `Not`.
- `Sql.Func(string name, params ScalarExpression[] args)`. COALESCE, NULLIF, LEFT and RIGHT map to their specialised nodes;
  the CAST family is refused (see Global Constraints).
- `Sql.Case()` returns a `CaseBuilder` with `When(BooleanExpression, ScalarExpression)`, `Else(ScalarExpression)`, `End()`
  (returning `SearchedCaseExpression`), and an implicit conversion to `ScalarExpression`. Each conversion builds an
  independent copy.
- `Sql.Subquery(SelectStatement)` returns a `ScalarSubquery`.
- `Sql.Exists(SelectStatement)`.
- `FunctionCall.Distinct()` and `Over(...)`, as in Oracle Fluent.

ScriptDom separates `BooleanExpression` from `ScalarExpression`, so `a = b = c` is a compile error here. No run-time
check is needed: write that down in the README.

Parentheses: insert `ParenthesisExpression` / `BooleanParenthesisExpression` exactly where the parser would need them to
read the tree back. Prove it by round trip for every pair of operators (precedence table tests).

- [ ] Tests: round trips for each operator, the precedence pairs, CASE, the specialised functions, and refused CAST.
- [ ] Implement, run, commit.

### Task B1: SELECT builders and edits (`Sql.Select.cs`, `SelectExtensions.cs`)

**Interfaces, produced.** Oracle Fluent's names apply unless noted. Receivers are `SelectStatement`; they edit its outer
`QuerySpecification` and throw `InvalidOperationException` when the body is not one.

- **Construction:**
  - `Sql.Select(params string[])`, `Sql.Select(params ScalarExpression[])`, `Sql.Select(params SelectElement[])`.
  - `From(string)`, `From(string, string alias)`, `From(TableReference)`, `From(SelectStatement, string alias)`.
- **Joins:** `Join`, `LeftJoin`, `RightJoin` and `FullJoin`, each with `(table, on)` and `(table, alias, on)`.
  `CrossJoin(table)` and `(table, alias)`. All of them attach to the last FROM item.
- **Conditions:**
  - `Where`, `AndWhere`, `OrWhere`, `RemoveWhere`.
  - `GroupBy(params string[])` and `GroupBy(params ScalarExpression[])`, which append.
  - `Having`, `AndHaving`, `OrHaving`, `RemoveHaving`.
- **Ordering:** `OrderBy` / `OrderByDesc`, with string and expression overloads. **`RemoveOrderBy()` is new to both
  libraries.**
- **Select list:**
  - `AddColumn(ScalarExpression)`, `(ScalarExpression, string alias)` and `(ScalarExpression, Identifier alias)`, which
    builds an `IdentifierOrValueExpression` with the `Identifier`.
  - `AddColumns(params string[])`.
  - `Distinct()`.
- **Row limits, T-SQL only:**
  - `Top(long n)`, `TopPercent(decimal n)`, `WithTies()`.
  - `Offset(long n)`, `FetchNext(long n)`.
  - The rules are in Review Focus 5. `Offset` and `FetchNext` also take a `ScalarExpression` overload.
- **CTEs and set operations:** `With(string name, SelectStatement query)`, `Union`, `UnionAll`, `Intersect`, `Except`.
- **Derived table, new to both libraries:** `AsDerivedTable(this SelectStatement query, Identifier alias)` and
  `AsDerivedTable(this SelectStatement query, string alias)`. They return a `QueryDerivedTable`.
  - The query must not have a WITH clause; if it does, throw `InvalidOperationException`, the case where BrM falls back to
    text.
  - The node is independent of the query: it holds a deep clone.

- [ ] Tests:
  - round trips for each member, plus Review Focus 4 and 5;
  - `BrmOperations`: each of the six BrM operations from the spec table, applied to a parsed template such as
    `SELECT a.AssetID, x, (y) FROM dbo.Assets a JOIN dbo.T t ON t.id = a.id ORDER BY x`, compared with the expected printed
    SQL under BrM's options (`IncludeSemicolons = false`).
- [ ] Implement, run, commit.

### Task B2: Printing and validation (`Printing.cs`, `Validation.cs`)

**Interfaces, produced:** `ToSql` and `Validate` as in Global Constraints.

- **Completeness checks.** There are only two:
  - a SELECT with neither select elements nor a body;
  - a tree that contains itself, detected by reference, using an on-path set as Oracle Fluent's `CheckNoCycle` does.
- **Fragments ScriptDom can't parse alone.** A `TableReference` such as `QueryDerivedTable` is checked by wrapping it in
  `SELECT * FROM <fragment>`. Expressions are checked with `ParseExpression`, and boolean expressions with
  `ParseBooleanExpression`.
- **Errors:**
  - reparse errors throw `InvalidOperationException` naming the target and the printed SQL;
  - a comparer difference throws with the `FirstDifference` path.

- [ ] Tests:
  - target null, `Sql150`, `Sql160` and `Sql170`;
  - `Sql140` throws;
  - 2022-only syntax passed through `Sql.Expr` (for example `GREATEST(a, b)`) is not refused, as decided;
  - Review Focus 3.
- [ ] Implement, run, commit.

### Task C: README for the T-SQL library

- **File:** `src/SQLScriptDOM.Fluent/README.md`.
- **Contents:**
  - install;
  - the guarantee;
  - a quick start that shows BrM's operations;
  - names and quoting;
  - versions and `target: null`;
  - printing without checks;
  - the differences from Oracle Fluent (a table);
  - not covered;
  - versioning (0.x).
- **Checks:** every snippet compiles. Prove it with a throwaway test, then delete the test.

### Task D: SQL Server integration tests (parallel)

**Files:**
- `tests/SQLScriptDOM.Fluent.IntegrationTests/` with `SqlServerFixture.cs`.
  - It uses Testcontainers.MsSql with `mcr.microsoft.com/mssql/server:2019-latest` and `2022-latest`, as two fixtures.
  - Skip and required behaviour copies `tests/OracleSqlParser.IntegrationTests/OracleFixture.cs`, which uses the
    `ORACLE_TESTS_REQUIRED` variable; here it is `SQLSERVER_TESTS_REQUIRED`.
- `.github/workflows/build.yml` gains a `sqlserver-integration` job. It pulls both images and runs this project with
  `SQLSERVER_TESTS_REQUIRED=true`.

- [ ] First commit: the fixture plus a smoke test (`SELECT 1` on each server).
- [ ] After B1 merges:
  - `FluentSelectSqlServerTests` runs each B1 round-trip statement on both servers against a small schema;
  - `BrmEndToEndSqlServerTests` runs the six BrM operations on realistic data and checks the results;
  - `RefusalsSqlServerTests` asserts SQL Server 2019 rejects each construct the builders refuse, for example OFFSET without
    ORDER BY and a reserved word unquoted, matching on SQL Server error numbers.

### Task E: Oracle twin additions (parallel, OracleSqlParser.Fluent)

- **Members:** `RemoveOrderBy()` and `AsDerivedTable(string alias)` / `AsDerivedTable(Identifier alias)` in
  `src/OracleSqlParser.Fluent`, with the same semantics as in B1.
  - `RemoveOrderBy` refuses when the query has OFFSET or FETCH, matching the T-SQL rule.
  - `AsDerivedTable` returns a `SubqueryTable` (or whichever core node a FROM subquery uses) with a deep-cloned query.
- **Checks:**
  - the new members are additive, so they go into `PublicAPI.Unshipped.txt` and the CHANGELOG `[Unreleased]` section;
  - tests mirror B1's;
  - Oracle integration: the derived table runs on Oracle 23.
