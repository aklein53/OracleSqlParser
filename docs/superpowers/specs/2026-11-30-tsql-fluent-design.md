# T-SQL Fluent: design

Status: approved by the user, 2026-11-30.

## Intent

BrM generates and rewrites SQL for two engines. `OracleTemplateBuilder` uses `OracleSqlParser.Fluent`, and
`TSqlTemplateBuilder` builds Microsoft ScriptDom trees by hand with object initializers. BrM reads the two builders side by
side to find dialect differences (BRM-9250), so a different style on each side costs them that.

The aim is a **twin library** for T-SQL on top of ScriptDom
(`Microsoft.SqlServer.TransactSql.ScriptDom`). With it, `TSqlTemplateBuilder` reads line for line like
`OracleTemplateBuilder`: the same factory and method names, the same guarantees and the same failure behaviour. Any difference
left is a real dialect difference.

Prior art: nothing like this exists. Xledger.Sql has ScriptDom helpers (a scope visitor, `ReplaceScalar`, an immutable DOM),
but no builders and no round-trip check. Everyone else builds ScriptDom trees by hand.

## What BrM's `TSqlTemplateBuilder` does today

This is the acceptance target for milestone 2. BrM shared the class (namespace `Serenity.Application.Providers.Ast`).

- **It edits parsed templates and never builds from scratch.** It parses with BrM's own `TSqlStatementParser` wrapper and
  prints with `Sql170ScriptGenerator` and `IncludeSemicolons = false`, with no checks. So BrM is already on ScriptDom 170.x,
  which sets the minimum ScriptDom version.
- **Edits only the outer `QuerySpecification`**, and only when the template is "editable". Each operation and its Fluent
  equivalent:

  | BrM operation | Fluent equivalent |
  |---|---|
  | Removes `ORDER BY` unless the template has a row limit (`TOP` / `OFFSET`) | `RemoveOrderBy()`. Oracle Fluent lacks it, so add it to both libraries (additive on the Oracle side, so it can land in Oracle 1.0). |
  | Qualifies bare single-part columns in the original select items (`x` becomes `q.x`, looking through parentheses) | BrM's own logic. Fluent needs only a supported way to do it. Check whether a `Qualify(qualifier)` edit belongs in both libraries during milestone 2; otherwise BrM keeps it. |
  | Appends `MAX(CASE WHEN a.b = 'v' THEN c.d END) AS alias`, with the quoting chosen per column | `AddColumn(Sql.Func("MAX", Sql.Case().When(Sql.Col(...).Eq(Sql.Lit(v)), Sql.Col(...))), Identifier alias)` |
  | Appends `a.b AS alias` | `AddColumn(Sql.Col(...), Identifier alias)` |
  | Left-joins a table to the last FROM item, `ON a.x = b.y`, with no alias | `LeftJoin(table, on)`. The semantics already match Oracle Fluent. |
  | Appends to `GROUP BY` (creating it if absent): `q.AssetID` plus selected original select expressions, reusing the same expression nodes | `GroupBy(params Expression[])`, which appends, as in Oracle Fluent. Nodes passed in are used as given, so sharing a node between the select list and GROUP BY must work, including in the comparer and the cycle check. |
  | Prints the query as a derived table `(...) "alias"`. Prints the whole statement as text instead when it has a WITH clause. | A way to print a query as a derived table with a quoted alias, through the checked path. Add to both libraries. `ToSql` on a fragment ScriptDom can't parse alone, such as a table reference, checks it by wrapping it in a host statement (`SELECT * FROM <fragment>`). |

- **Quoted aliases use double quotes (`QuoteType.DoubleQuote`), not brackets.** So the parser must run with
  QUOTED_IDENTIFIER on, and double-quoted names are first-class. They are not an afterthought next to `[...]`.
- **Expected end-to-end tests:** each operation above, applied to realistic parsed templates. Each one is printed with BrM's
  options and `target: null`, checked to read back, and run on SQL Server 2019 and 2022.

## Goals

- Builders and edit methods for SELECT first, then INSERT, UPDATE, DELETE and MERGE, matching the Oracle library's coverage.
- The same guarantee as the Oracle library. Every tree the builders produce is the tree ScriptDom's parser returns for the SQL
  they print. `ToSql` and `Validate` check this at run time by printing, reparsing and comparing structurally.
- SQL Server 2019 is the floor. Builders refuse SQL that SQL Server 2019 rejects, for every target, and `ToSql()` checks
  against 2019 by default. This is the twin of the Oracle library's "refuse 19c-invalid SQL" rule.
- `ToSql(options, target: null)` gives the round-trip check without a version check, as in Oracle Fluent. This is for
  BrM, which doesn't know which SQL Server version an agency runs.
- Printing through ScriptDom's own `SqlScriptGenerator`, without checks, stays a supported path.
- The same engineering standard as the Oracle library:
  - a frozen public API (PublicAPI analyzers);
  - builds with `-warnaserror`;
  - unit tests;
  - integration tests against a real SQL Server in Docker, which check that what the builders print runs and that what they
    refuse is rejected;
  - preview releases, then an RC, then 1.0.

## Non-goals

- A shared, dialect-neutral API over both libraries. BrM chose twins. Nothing in this library depends on OracleSqlParser.
- DDL, procedural T-SQL (procedures, control flow, variables beyond parameters) and hierarchical-query builders. Oracle Fluent
  has none of these either.
- Versions older than SQL Server 2019, and Azure SQL-specific syntax. Azure SQL is assumed not to be a target. If it becomes
  one, it is handled as a later target.
- Byte-identical output. Like Oracle Fluent, the printed text is the generator's standard form.

## Anti-goals (would make this a failure even if it works)

- **The names drift from the Oracle library** where the concept is the same. Then BrM's builders stop reading side by side.
  This is the reason the library exists.
- **The round-trip check gives false confidence.** If the comparer ignores a property that matters, the guarantee is hollow.
- **The library imitates Oracle semantics in T-SQL.** Example: pretending `FETCH` works without `ORDER BY`. Where T-SQL
  differs, the library follows T-SQL and refuses what SQL Server rejects.

## Constraints

- Lives in this repository (OracleSqlParser), decided. It is its own project and package, with no reference to the
  OracleSqlParser projects. It is released on its own tag (see Release).
- Depends on the ScriptDom NuGet package with a **minimum** version, not an exact pin, so BrM can upgrade ScriptDom on its own
  schedule. The minimum is 170.x, which BrM already uses (`Sql170ScriptGenerator`) and which has parsers up to
  `TSql170Parser`. The comparer is reflection-based, so new properties are compared automatically, and the full
  suite runs on every ScriptDom bump. It targets net8.0 and net10.0, like the Oracle libraries.
- ScriptDom's node types are not ours. Our public API takes and returns ScriptDom nodes (`SelectStatement`,
  `QuerySpecification`, `ScalarExpression`, ...), as Oracle Fluent does with core nodes. A ScriptDom upgrade that changes node
  shapes is a risk. The ScriptDom version is pinned, and upgrades are deliberate and run the full suite.
- Follows the user's policy for Fluent libraries: strings are names, never SQL (except an explicit `Sql.Expr`). A method that
  throws leaves the node unchanged. Edits happen in place. Nodes the caller passes in are used as given.

## Approaches considered

**Where it lives**
- **A. Its own repository:** a clean name and its own CI, but a second setup to maintain.
- **B. This repository, with its own tag (chosen):** reuses the CI, the release workflow and the conventions, and BrM's two
  libraries sit side by side. The cost is a repository named OracleSqlParser that holds a T-SQL library.

**Round-trip comparer.** ScriptDom has neither a comparer nor a deep clone.
- **1. Reflection-based (chosen):** compare every public readable property of every `TSqlFragment`, recursively, skipping
  position and token data. One general method covers about 1,000 node types, including types that future ScriptDom releases
  add.
- **2. Generated from ScriptDom's `Ast.xml`:** exact and fast, but adds a code-generation step tied to a ScriptDom version.
- **3. Compare printed text (print, reparse, print again):** cheapest, but it can't catch two trees that print the same,
  which is the bug class the guarantee exists to catch.

## Design decisions

### Foundation (built first, its own milestone)

- **`FragmentComparer.StructurallyEqual(TSqlFragment a, TSqlFragment b)`:**
  - Reflection over public instance properties.
  - Ignores `StartOffset`, `FragmentLength`, `StartLine`, `StartColumn`, `FirstTokenIndex`, `LastTokenIndex` and
    `ScriptTokenStream`, plus any other position or token property found.
  - Lists are compared element by element, and enums and strings by value.
  - The exclusion list is explicit and tested.
  - Per-type property lists are cached.
- **`DeepClone<T>(T fragment)`:** reflection-based, the same skip list. A clone of a parsed tree has no token stream.
- **Proof of the comparer:**
  - Every script in ScriptDom's open-source test corpus (github.com/microsoft/SqlScriptDOM test scripts, checked in or fetched
    at test time) is parsed, printed with several generator option sets, reparsed and compared. The result must be equal.
  - A mutation test checks the comparer isn't blind. For a sample of trees, change one property on one node, and the comparer
    must report a difference. This must hold for every node type the corpus reaches.
  - If a property type is found that the comparer can't handle, the comparer fails loudly and does not skip it.
  - If a corpus script fails to round-trip because of ScriptDom's generator (not the comparer), it goes on a documented, tested
    exclusion list of scripts or constructs, with the reason recorded. The comparer is never loosened to make a script pass. If a
    builder could produce an excluded construct, it refuses that construct. Milestone 1 is done when every corpus script either
    round-trips or is on the list with a reason.

### Versions

- The target type is ScriptDom's own `SqlVersion` enum. This is the twin of `OracleVersion`.
  - The default target is `SqlVersion.Sql150` (SQL Server 2019).
  - `null` means round-trip check only, reparsing with the newest parser ScriptDom has.
  - Targets below `Sql150` are refused (`ArgumentOutOfRangeException`).
- The version check is done by reparsing with the matching `TSql{N}Parser`.
- Builders that would emit syntax newer than 2019 refuse it at the call, whatever the target. This covers only members of our
  own, such as an `IsDistinctFrom` builder (2022) if one is added. Integration tests prove each refusal against a real 2019
  server.
- No deny-list of functions (decided, following the Oracle library's rule). `Sql.Func("GREATEST", ...)` and `Sql.Expr` content
  are not inspected, because ScriptDom parses newer built-ins as ordinary calls, so no parser rejects them. The README says so.

### API shape: mirror Oracle Fluent

Every name and overload pattern that exists in Oracle Fluent is used here for the same concept. Where the two match, they
match exactly:

- the same overload style;
- the same alias overloads (no optional alias parameters);
- the same `Identifier` alias overloads;
- the same exception types and "throws leaves the node unchanged" rule;
- the same `ToSql`/`Validate` signatures, with `SqlVersion?` in place of `OracleVersion?`.

**Same names as Oracle Fluent**

| Area | Members |
|---|---|
| Factory | `Sql.Select`, `Sql.Col`, `Sql.Star`, `Sql.Lit` (int, long, decimal, double, float, char, string, DateOnly, DateTime, DateTimeOffset; no bool, since T-SQL has no boolean literal, and on the Oracle side `TRUE` is 23ai-only and refused for 19c anyway), `Sql.Null`, `Sql.Bind`, `Sql.Func`, `Sql.Case().When(...).Else(...)` (implicit conversion to an expression and `End()`), `Sql.Subquery`, `Sql.Exists`, `Sql.Window()`, `Sql.Table`, `Sql.InsertInto`, `Sql.Update`, `Sql.DeleteFrom`, `Sql.MergeInto`, `Sql.Expr` |
| Expressions | `Eq`/`Ne`/`Lt`/`Le`/`Gt`/`Ge`, `And`/`Or`/`Not`, `Like`/`NotLike`, `Between`, `In`/`NotIn`, `IsNull`/`IsNotNull`, arithmetic, `As(string)`, `As(Identifier)`, `Distinct()`, `Over(...)` |
| SELECT | `From`, `Join`/`LeftJoin`/`RightJoin`/`FullJoin`/`CrossJoin` (Oracle Fluent's semantics: joins attach to the last FROM item), `Where`/`AndWhere`/`OrWhere`/`RemoveWhere`, `GroupBy`, `Having`/`AndHaving`/`OrHaving`/`RemoveHaving`, `OrderBy`/`OrderByDesc`, `AddColumn`/`AddColumns`, `With`, `Union`/`UnionAll`/`Intersect` |
| DML | `Columns`, `Values`, `Query`, `Set`, `Using`, `On`, `WhenMatchedUpdate`, `WhenNotMatchedInsert` |
| Printing | `ToSql`, `Validate` |

**T-SQL only.** Each refuses what SQL Server rejects.

| Member | Notes |
|---|---|
| `Top(n)`, `TopPercent(n)`, `WithTies()` | `TOP` and `OFFSET`/`FETCH` refuse each other. |
| `Offset(n)` / `FetchNext(n)` | Refused without `ORDER BY`. This is T-SQL's rule; Oracle has no such rule. |
| `Except` | T-SQL's name for Oracle's `MINUS`. No `Minus` member. |
| `Output(...)` | T-SQL's counterpart of `RETURNING`. Covers DML `OUTPUT inserted.x` / `deleted.x`. |
| Table hints, e.g. `WithNoLock()` | Not in v1. BrM's builder uses none. |
| Locking | Oracle's `ForUpdate*` has no direct T-SQL equivalent and is not mirrored. |
| `@param` binds | `Sql.Bind("x")` prints `@x`. |

**Names and literals**
- `Sql.Col("a.b")` takes a name, never SQL.
- Bracket quoting is `[name]`. Double-quoted identifiers are also accepted when they read back (QUOTED_IDENTIFIER ON).
- SQL Server reserved words are refused unquoted wherever SQL Server rejects them, checked against a 2019 server the way the
  Oracle library checked against Oracle.
- Identifiers keep their case. T-SQL doesn't fold case.
- String literals print `N'...'` only through an explicit Unicode overload or option. The exact API is left to the builder,
  but it must be decided before 1.0.
- Date literals print as ISO strings (`'2024-03-15'`, `'2024-03-15T14:30:00.1234567'`) inside a `CAST(... AS date / datetime2 /
  datetimeoffset)`. That keeps them independent of language and DATEFORMAT settings.

### Project layout

| Path | Contents |
|---|---|
| `src/SQLScriptDOM.Fluent/` | The library. Package ID and namespace `SQLScriptDOM.Fluent`. |
| `tests/SQLScriptDOM.Fluent.Tests/` | Unit tests: round trips, refusals, "a throw leaves the node unchanged", and a null-receiver reflection test, as in Oracle Fluent. |
| `tests/SQLScriptDOM.Fluent.IntegrationTests/` | Testcontainers integration tests with `mcr.microsoft.com/mssql/server:2019-latest` as the floor and `2022-latest` as the newer target. A separate project, so the Oracle integration job is untouched. |
| `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` | The frozen public API, as in the Oracle library. |
| AOT | `IsAotCompatible` only if reflection over ScriptDom types survives trimming, for example through `DynamicallyAccessedMembers` or a rooted descriptor. Otherwise the package is documented as not AOT-compatible. The builder decides, after checking. |

### Release

- Tag `tsql-v*`, with CHANGELOG headings `## [TSql X.Y.Z]`. Note that `tsql-v1.0` does not match the existing `fluent-v*` or
  `v*` triggers.
- The existing release workflow gets a third case. The core `v*` release stops pushing `artifacts/*.nupkg` blindly and lists
  its packages explicitly (core, CLI and Guard, as today; Fluent has its own tag).
- Each tag's publish waits on its own integration job: `v*` and `fluent-v*` on Oracle, `tsql-v*` on SQL Server. The SQL Server
  integration job runs on every push.
- The first release is `0.1.0-preview.1` after the SELECT milestone. Agents never push, tag or publish, and every release
  needs the user's confirmation.

### Milestones (each one gets reviewed rounds, as Oracle Fluent did)

1. **Foundation:** the comparer, deep clone, the corpus proof and the mutation test. Nothing else is built until the comparer
   is proven.
2. **SELECT:** the factory, expressions, SELECT builders and edits, `ToSql`/`Validate`, SQL Server 2019 and 2022 integration
   tests, and BrM's `TSqlTemplateBuilder` patterns as end-to-end tests. Then `0.1.0-preview.1`.
3. **DML:** INSERT, UPDATE, DELETE, MERGE and OUTPUT.
4. **Hardening:** a reserved-word sweep, an API review against Oracle Fluent for naming parity, then an RC and 1.0.

## Left to the builder

- Internal structure, file layout inside the project, and the caching strategy for reflection.
- Exact error messages, which follow Oracle Fluent's style.
- How parentheses are inserted (the twin of Oracle Fluent's `Parens`), as long as the round trip holds.
- Which ScriptDom node types back each builder, when several would read back the same.

## Decided names

- Package ID and root namespace: `SQLScriptDOM.Fluent` (user's decision).
