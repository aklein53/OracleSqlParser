# Changelog

All notable changes to the `OracleSqlParser` packages. Versions follow [Semantic Versioning](https://semver.org/); before
1.0 every minor version may contain breaking changes. `OracleSqlParser.Guard` is experimental and versioned separately.

Each release is a git tag `vX.Y.Z[-preview.N]`; the release workflow publishes the section for that version as the
GitHub release notes, so keep the headings in the form `## [X.Y.Z...]`. `OracleSqlParser.Fluent` is released on its own
with a tag `fluent-vX.Y.Z[-preview.N]` and a heading `## [Fluent X.Y.Z...]`.

## [Unreleased]

## [Fluent 1.0.1] - 2026-12-03

Bug fixes, released with `SQLScriptDOM.Fluent` 1.0.1. No API change.

### Fixed
- `OracleSqlParser.Fluent`: `AsDerivedTable` (both overloads) accepts a query with a plain common table expression (`WITH x AS (...)`), as `From(subquery, alias)` does. The printed SQL reads back as the same tree and runs on Oracle inside a `FROM` subquery; `CanAsDerivedTable` no longer reports that refusal. A query with `FOR UPDATE` is still refused, and so is a query whose `WITH` declares a function or procedure (see the next bullet).
- `OracleSqlParser.Fluent`: a query whose `WITH` clause declares `FUNCTION` or `PROCEDURE` is refused where it is nested, with `InvalidOperationException` citing ORA-32034: `AsDerivedTable`, `From(subquery, alias)`, `With`, `Sql.Exists`, `Sql.Subquery`, `In` and `NotIn` with a query, set operations, and the query of `INSERT` and `MERGE` (which also need the `WITH_PLSQL` hint that Fluent does not print). Oracle 23 rejects each of these forms; a top-level `SELECT` with a declaration, and a plain common table expression, are unchanged.
- `OracleSqlParser.Fluent`: a builder that attaches a caller's node to a statement (conditions, row limits, `ORDER BY`, `AddColumn`, `GroupBy`, join `ON` conditions and table references, set-operation queries, and the DML builders) refuses, at the call, a node that contains a cycle or the statement itself, with `InvalidOperationException` ("... contains itself ..."). A plain set operation's shared body counts too where the node goes inside that body, so `t.Union(s)` followed by `s.Where(Sql.Exists(t))` is refused; attached outside it (`ORDER BY`, row limits, another set operation), sharing is not a cycle and is accepted. Before, `ToSql` refused it later. The `Can*` predicates (`CanAddColumn`, `CanGroupBy`, `CanLeftJoin`) report the same refusal. A node shared between unrelated statements is still accepted.
- `OracleSqlParser.Fluent`: every public method checks its null arguments first, in declared parameter order, so a null argument is reported with `ArgumentNullException` before any refusal about another argument. For example, `From(subquery, alias)` with a null alias throws for the alias even when the subquery has `FOR UPDATE`, and `Join`, `LeftJoin`, `RightJoin` and `FullJoin` report a null condition before an invalid table name.
- `OracleSqlParser.Fluent`: a null or invalid table name is reported as the `table` parameter. `Sql.InsertInto`, `Update`, `DeleteFrom` and `MergeInto` with a null table reported `name`, and the string overloads of `From`, the joins, `CrossJoin` and `MERGE ... USING` reported an invalid name as `name`.

## [TSql 1.0.1] - 2026-12-03

Bug fixes, released with `OracleSqlParser.Fluent` 1.0.1. No API change.

### Fixed
- `SQLScriptDOM.Fluent`: the builders that make a query nested refuse `FOR BROWSE`, which SQL Server rejects in a subquery, derived table or CTE (Msg 176), and on either side of a set operation (Msg 198 on the right, Msg 156 on the left). The builders printed it and the server rejected the SQL. `AsDerivedTable` (both overloads), `From(subquery, alias)`, `With`, `Subquery`, `Exists`, `In`, `NotIn`, and `Union`, `UnionAll`, `Intersect` and `Except` now refuse it with `InvalidOperationException` or `ArgumentException`, as their other refusals do, and the `Can*` predicates of `AsDerivedTable`, `From` and `With` report it. `FOR XML` and `FOR JSON` in a subquery are still accepted.
- `SQLScriptDOM.Fluent`: a builder that attaches a condition, expression, query or table reference which contains the statement it is attached to, such as `s.Where(Sql.Exists(s))`, refuses it at the call with `InvalidOperationException` ("... contains itself ..."), not later at `ToSql`. This covers `Where`, `AndWhere`, `OrWhere`, `Having`, `AndHaving`, `OrHaving`, the expression overloads of `AddColumn` and `GroupBy`, `OrderBy`, `OrderByDesc`, `Top`, `TopPercent`, `Offset` and `FetchFirst`, the join conditions of `Join`, `LeftJoin`, `RightJoin` and `FullJoin`. `Union`, `UnionAll`, `Intersect` and `Except` refuse an other query that contains itself; an other query that shares the statement's query (`s.Union(s)`, or a subquery over `s`) is not a cycle and is still accepted. The `Can*` predicates that exist for these report the same refusal, and a refused statement is not changed.
- `SQLScriptDOM.Fluent`: every public method checks its null arguments first, in parameter order, before any other check. A bad table name or alias, or a table that contains the statement, no longer hides a null `on` condition in `Join`, `LeftJoin`, `RightJoin` and `FullJoin`: the call throws `ArgumentNullException` for `on`, as the other builders do.

## [Fluent 1.0.0] - 2026-12-01

First stable release, released with `SQLScriptDOM.Fluent` 1.0.0. The public API is the one of 1.0.0-rc.4, now frozen until 2.0.
One change since rc.4: a builder refuses a query part it would otherwise drop.

### Changed
- `OracleSqlParser.Fluent`: `Union`, `UnionAll`, `Intersect` and `Minus` refuse a right-side query with a PL/SQL label (`<<name>>`) where the set operation would drop it, instead of printing the query without the label. A labelled operand that is printed in parentheses (one with ORDER BY, OFFSET, FETCH, FOR UPDATE, WITH or a nested set operation) is refused by `ToSql`, as before.

## [TSql 1.0.0] - 2026-12-01

First stable release, released with `OracleSqlParser.Fluent` 1.0.0. The public API is the one of 1.0.0-rc.4, now frozen until 2.0.
One change since rc.4: the builders that take a query refuse statement-level clauses they would otherwise drop.

### Changed
- `SQLScriptDOM.Fluent`: the builders that take a query now refuse one whose statement-level clauses they would otherwise drop, instead of building SQL without them. The clauses are `WITH XMLNAMESPACES`, `WITH CHANGE_TRACKING_CONTEXT`, `OPTION (...)`, `COMPUTE` and `SELECT ... INTO` (with its `ON` filegroup). The builders are `AsDerivedTable` (both overloads), `From(subquery, alias)`, `With`, `Subquery`, `Exists`, `In`, `NotIn`, and the right side of `Union`, `UnionAll`, `Intersect` and `Except`. The `Can*` predicates of `AsDerivedTable`, `From` and `With` report the same refusal. A refused statement is not changed.

## [Fluent 1.0.0-rc.4] - 2026-11-30

Fourth release candidate, released with `SQLScriptDOM.Fluent` 1.0.0-rc.4. It adds `Can*` predicates for derived tables, `FROM`
and `WITH`, and refuses trees that contain themselves. A derived table with duplicate column names stays accepted: Oracle
rejects it (ORA-00918) only when the outer query reads a duplicated column.

### Added
- `OracleSqlParser.Fluent`: `CanAsDerivedTable` (both overloads), `CanFrom` (each of the four `From` overloads) and `CanWith`. Each returns `false` exactly when its method would throw `InvalidOperationException` or `ArgumentException`, with that message as `reason`, and never changes the statement or its arguments.

### Fixed
- `OracleSqlParser.Fluent`: `AsDerivedTable` (both overloads) and `From(subquery, alias)` refuse a query that contains itself, or a query that contains the statement it is attached to (`s.From(s, "x")`), with `InvalidOperationException` ("... contains itself ..."), instead of looping forever; their `Can*` predicates return `false` with the same message. `With`, `From(TableReference)` and the table-reference joins (`Join`, `LeftJoin`, `RightJoin`, `FullJoin`, `CrossJoin`, and `CanLeftJoin`) refuse the same cycles the same way; before, `With` accepted a query that contains the statement, and `ToSql` refused it later.

## [TSql 1.0.0-rc.4] - 2026-11-30

Fourth release candidate, released with `OracleSqlParser.Fluent` 1.0.0-rc.4. It adds `Can*` predicates for derived tables, `FROM`
and `WITH`, and refuses trees that contain themselves.

### Added
- `SQLScriptDOM.Fluent`: `CanAsDerivedTable` (two overloads), `CanFrom` (four overloads) and `CanWith` report, without throwing or changing the statement, whether `AsDerivedTable`, `From` or `With` would refuse: an unnamed or repeated column, ORDER BY without TOP or OFFSET, a WITH clause in the query, a bad alias or table name, or a duplicate CTE name. Null arguments still throw `ArgumentNullException`.

### Fixed
- `SQLScriptDOM.Fluent`: a statement placed inside its own tree (for example `s.Where(Sql.Exists(s))`) no longer overflows the stack in `AsDerivedTable`, `DeepClone`, `From` (with a subquery or a table reference), the joins that take a table reference, or `With`. Each refuses with `InvalidOperationException` ("The tree contains itself ..."), and the `Can*` predicates return false with that message, as they report every other refusal.

## [1.0.1] - 2026-11-30

The parser now reports SQL that Oracle rejects in three more places, each checked on live Oracle 18c, 21c and
23ai. No API change.

### Fixed
- `OracleSqlParser`: a bare `*` beside other select items (`SELECT *, x FROM t`, `SELECT x, * FROM t`, also in a subquery's select list) is reported as a version diagnostic below Oracle 23, since Oracle 18 and 21 reject it. The gate is Oracle 23 because the parser has no finer release; Oracle 23ai 23.26 or later accepts it. `t.*, x` and a lone `*` are not affected.
- `OracleSqlParser`: a double quotation mark inside a quoted identifier (`"A""B"`) is now a syntax error at every target. Oracle has no escape there (ORA-25716 on 23ai, ORA-03001 on 18c and 21c), but the parser accepted it and read the name as `A"B`.
- `OracleSqlParser`: an empty quoted identifier (`""`) and a NUL character inside a quoted identifier are now syntax errors at every target. Oracle refuses both (ORA-01741 and ORA-01740 on 23ai, 18c and 21c), but the parser accepted them.

## [Fluent 1.0.0-rc.3] - 2026-11-30

Third release candidate. From this release `OracleSqlParser.Fluent` and `SQLScriptDOM.Fluent` are released in lockstep, with
the same version number. It adds forms that never throw, for callers that edit SQL they do not control. Requires
`OracleSqlParser` 1.0.1.

### Added
- `OracleSqlParser.Fluent`: non-throwing forms. `TryToSql` and `TryValidate` return `false`, with the message, exactly when `ToSql` or
  `Validate` would throw `InvalidOperationException`. `CanAddColumn`, `CanAddColumns`, `CanLeftJoin` and `CanGroupBy` do the same for
  their methods' refusals, and never change the statement. Each rule is written once, in the method's check.
- `OracleSqlParser.Fluent`: `IsBareStar` and `MixesBareStar` (`SelectItemExtensions`) report the bare `*` rule: an unqualified `*`
  beside other select items, which Oracle 19c to 23ai reject.

### Fixed
- `OracleSqlParser.Fluent`: a tree with a required part that is not set is refused with `InvalidOperationException` by `ToSql` and
  `Validate` (and `false` from `TryToSql` and `TryValidate`). Every non-nullable child and list of the core AST is covered, including
  a null entry in a name, select or FROM list. It used to throw `NullReferenceException` or `ArgumentNullException`. Trees that
  were already refused by another check keep that check's message, except a null required list that used to be refused by the
  read-back check ("does not read back"): it now gets the missing-part message.
- `OracleSqlParser.Fluent`: a table reference passed with an alias whose text does not read back as an alias (for example one that
  adds a `UNION`) is refused with `ArgumentException` by `CanLeftJoin`, `LeftJoin`, the other joins and `From`. It used to throw
  `InvalidCastException`.

## [TSql 1.0.0-rc.3] - 2026-11-30

First release candidate, after 0.1.0-preview.1. `SQLScriptDOM.Fluent` now shares its version number with `OracleSqlParser.Fluent`,
and follows Semantic Versioning from 1.0: its public API is frozen in `PublicAPI.Shipped.txt`. INSERT, UPDATE, DELETE and MERGE
builders are planned for 1.x.

### Added
- `SQLScriptDOM.Fluent`: `CanAddColumn`, `CanAddColumns`, `CanLeftJoin` and `CanGroupBy` report, without throwing or changing the statement, whether the
  guarded method would succeed, and the reason when it would not. `TryToSql` and `TryValidate` do the same for printing and checking. `SelectItemExtensions.IsBareStar`
  and `MixesBareStar` report a bare star, which SQL Server accepts beside other select items.

### Changed
- `SQLScriptDOM.Fluent`: `GroupBy` with no columns or expressions now throws `ArgumentException` (`GROUP BY needs at least one expression.`) and leaves the statement unchanged. Before, it added an empty `GROUP BY`, and `ToSql` and `Validate` then refused the tree. This changes behaviour from 0.1.0-preview.1.

### Fixed
- `SQLScriptDOM.Fluent`: `ToSql`, `Validate`, `TryToSql` and `TryValidate` on a table reference whose printed text reads back as something other than one table (an alias that carries a `UNION`, say) now refuse with `InvalidOperationException`. They threw `InvalidCastException` before.
- `SQLScriptDOM.Fluent`: a tree the generator cannot print (a function call with no name, an out-of-range operator type) is refused with `InvalidOperationException`, with the generator's exception as the inner exception. Before, it threw `NullReferenceException` or `ArgumentOutOfRangeException` from the generator. A function call with no name and a string literal with no value now get a specific message from the completeness check.

## [Fluent 1.0.0-rc.2] - 2026-11-30

Second release candidate. It adds the two members that `SQLScriptDOM.Fluent`, the T-SQL twin, also has, and refuses one more
form Oracle rejects.

### Added
- `OracleSqlParser.Fluent`: `RemoveOrderBy()` removes the statement's `ORDER BY`. It refuses a statement with `OFFSET` or `FETCH`,
  since removing the ordering would change which rows the row limit returns. Only the outer `ORDER BY` is removed.
- `OracleSqlParser.Fluent`: `AsDerivedTable(alias)`, with a string or an `Identifier` alias, returns the `SubqueryTable` that
  `From(subquery, alias)` adds. It copies the query, the one exception to "nodes are used as given", so later edits to the original
  do not show in it. The string alias is trimmed of surrounding whitespace, as `From` trims it. It refuses a query with `FOR UPDATE`
  or `WITH`.

### Changed
- `OracleSqlParser.Fluent`: `ToSql` and `Validate` on a table reference reparse it as the only item of `SELECT * FROM`, compare the
  tree, and refuse a table name with more than two parts. A reference that does not read back (for example an alias that is a
  reserved word, set on the node directly) is refused. Reserved words inside a passed node are still not checked by name.

### Fixed
- `OracleSqlParser.Fluent`: `From(subquery, alias)`, `ToSql` and `Validate` refuse a `FROM` subquery with `FOR UPDATE`. Oracle rejects
  it (ORA-00907), and Fluent printed it before. Such a query now throws `InvalidOperationException` when it is added.

## [TSql 0.1.0-preview.1] - 2026-11-30

First preview of `SQLScriptDOM.Fluent`, a twin of `OracleSqlParser.Fluent` for T-SQL on Microsoft ScriptDom
(`Microsoft.SqlServer.TransactSql.ScriptDom` 170.191.0 or later). Its member names match the Oracle library wherever the concept is
the same, so builders for the two engines read side by side.

### Added
- `FragmentComparer.StructurallyEqual` / `FirstDifference` and `DeepClone` for ScriptDom trees. Keyword spelling (built-in type
  names, `NULL`, `DEFAULT`, `MAX`) is compared ignoring case; identifiers, quoting and string contents are compared exactly. They
  are proven on ScriptDom's own 492-script test corpus (parse, print four ways, reparse, compare) and by a mutation test.
- The `Sql` factory: `Col`, `Star`, `Id`, `Lit` (numbers, strings, `char`, dates; no `bool`), `LitN`, `Null`, `Bind` (`@name`),
  `Func` (including `dbo.fn`, and the specialised COALESCE, NULLIF, LEFT and RIGHT nodes), `Case()` and `Case(operand)`,
  `Subquery`, `Exists`, `Window`, `Table`, `Select`, `Script` and `Expr`.
- Expression operators (`Eq` ... `Ge`, `Like`, `Between`, `In`, `IsNull`, arithmetic, `And`/`Or`/`Not`, `As`), with the
  parentheses the printed SQL needs. Conditions and values are different types, so `a = b = c` does not compile.
- SELECT builders and edits: `From`, the joins (attached to the last FROM item), `Where`/`AndWhere`/`OrWhere`/`RemoveWhere`,
  `GroupBy`, the `Having` family, `OrderBy`/`OrderByDesc`/`RemoveOrderBy`, `AddColumn`/`AddColumns` (including an `Identifier`
  alias), `Distinct`, `Top`/`TopPercent`/`WithTies`, `Offset`/`FetchFirst`, `With`, `Union`/`UnionAll`/`Intersect`/`Except`, and
  `AsDerivedTable`.
- `ToSql` and `Validate` print, reparse with the target's parser and compare. The default target is SQL Server 2019 (`Sql150`);
  `target: null` checks the round trip only.
- Builders refuse what SQL Server 2019 rejects, each checked on SQL Server 2019 and 2022 with the error number it raises: OFFSET
  without ORDER BY, TOP with OFFSET, out-of-range TOP/OFFSET/FETCH values, ORDER BY in a subquery without TOP, unnamed or
  duplicate derived-table columns, duplicate CTE names, quoted unqualified function names, long bind names and unquoted reserved
  words. INTERSECT is parenthesized where SQL Server's precedence would otherwise change the result.
- Integration tests run every builder's output on SQL Server 2019 and 2022 and check the rows.

## [Fluent 1.0.0-rc.1] - 2026-11-30

Release candidate for 1.0. The public API is now frozen in `PublicAPI.Shipped.txt`. Several changes below break code written
against the previews.

### Breaking
- `ToSql` and `Validate` check against Oracle 19c by default (they used Oracle 23). Pass `target: OracleVersion.Oracle23` for
  SQL only 23ai accepts, such as `SELECT 1` without `FROM`, `TRUE`, or multi-row `VALUES`.
- `target` is now `OracleVersion?`. `target: null` checks only that the printed SQL reads back as the same tree, with no version
  check, for an application that does not know which Oracle version it is printing for. The reparse uses the newest version the
  core parser knows. Note that `target: default` is null.
- Optional alias parameters are replaced by overloads: `Sql.Table`, `Sql.InsertInto`, `Sql.Update`, `Sql.DeleteFrom`,
  `Sql.MergeInto`, `CrossJoin`, `AddColumn` and MERGE `Using(query)` each have a form without an alias and one with a
  non-null alias. `Join`, `LeftJoin`, `RightJoin` and `FullJoin` take `(table, on)` or `(table, alias, on)`, so
  `Join("u", null, on)` becomes `Join("u", on)`. A null alias throws `ArgumentNullException`. `As(null)` and
  `AddColumn(e, null)` no longer compile because of the new `Identifier` overloads.
- `Sql.Lit('Y')` prints `'Y'` (it printed `89`, binding to `Lit(int)`), and `Sql.Lit(0.1f)` prints `0.1` (it printed the
  widened double `0.10000000149011612`).
- Unquoted reserved words are refused as names wherever Oracle rejects them: aliases, CTE names, bind names (`:date`,
  `:uid`), table and schema names, `SET` and `INSERT` columns, MERGE targets, `FOR UPDATE OF`, `RETURNING` and `INTO`
  names. In expressions, `Sql.Col` refuses every reserved word except the pseudo-columns `ROWID`, `ROWNUM`, `SYSDATE`, `UID`,
  `USER` and `LEVEL` (and `ROWID` as the last part of a qualified name); `Sql.Star` and `Sql.Func` refuse them too. `EXCEPT` is
  refused although 19c accepts it, because 23ai does not. Quote a name (`"LEVEL"`) to use it.
- Fluent's operator methods refuse a condition as an operand: `a = b = c`, `a IS NULL IS NULL`, `(a = b) = c` and a condition
  inside `BETWEEN`, `LIKE`, `IN` or arithmetic. Oracle rejects all of them (ORA-00933). Use `Sql.Case()` for a 1/0 value.
- `Sql.Lit(double)` throws `ArgumentOutOfRangeException` for magnitudes of 1E126 or more, which Oracle rejects (ORA-01426).
- `Sql.Col("NULL")`, `"TRUE"` and `"FALSE"` throw and point to `Sql.Null` and `Sql.Lit(bool)`.
- `Expression.As` on a star throws `ArgumentException` (was `InvalidOperationException`).
- Every extension method throws `ArgumentNullException` for a null receiver, and null names inside an array name the method's
  own parameter.

### Added
- `Sql.Lit(char)` and `Sql.Lit(float)`.
- `AddColumn(expression, Identifier alias)` and `As(Identifier alias)`, so the quoting choice is explicit
  (`new Identifier { Value = "key_", Quoted = true }` prints `AS "key_"`).
- A `CaseBuilder` converts implicitly to an `Expression`: `Sql.Func("MAX", Sql.Case().When(c, v))` needs no `End()`. Each
  conversion builds an independent copy.
- `In(Sql.Subquery(q))` builds the same tree as `In(q)`.
- Oracle end-to-end tests: 18 application scenarios (paging, tenant filters, CTEs, aggregates, MERGE upserts, dates,
  locking, `RETURNING`) run on Oracle 23. All 25 statements they print also ran on Oracle XE 18 and 21.

### Changed
- `ToSql` and `Validate` check the `FOR UPDATE` rules again (DISTINCT, GROUP BY, HAVING, set operations, row limits and
  `ORDER BY` inside parentheses), so a later edit or a parsed statement cannot slip past them.
- `ToSql` and `Validate` refuse a tree that contains itself; before, they never returned.
- Nodes the caller passes in (expressions and `TableReference`s) are used as given. `ForUpdateOf(ColumnReference[])` is the
  one exception and checks its columns.
- The README documents printing through the core `SqlScriptGenerator` without checks as a supported path.

### Fixed
- `In(Sql.Subquery(q))` printed `IN ((SELECT ...))`, which did not read back as the same tree.
- MERGE `Using(query, alias)` accepted aliases such as `level` that make the statement unparseable.
- A quoted `Identifier` with a newline or NUL was accepted and failed later in `ToSql`; it is now refused at the call.

## [Fluent 0.3.0-preview.1] - 2026-11-30

### Added
- `OracleSqlParser.Fluent`: aggregate `DISTINCT` with `Sql.Func("COUNT", x).Distinct()`, and window functions with
  `Sql.Window()`, `PartitionBy`, `OrderBy` / `OrderByDesc` and `Over`, as in
  `ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC)`. `Distinct` refuses `*`, several arguments and `KEEP`, and a
  `DISTINCT` call cannot have a window with `ORDER BY`; `ToSql` and `Validate` check that again when printing.
- `OracleSqlParser.Fluent`: `Sql.Select` takes expressions and aliased items in one call (a new `params SqlNode[]` overload).
- `OracleSqlParser.Fluent`: `ForUpdateOf`, `NoWait`, `Wait(seconds)` and `SkipLocked`; `FetchFirstPercent` and `WithTies`;
  `AndHaving`, `OrHaving` and `RemoveHaving`, which work like the `WHERE` methods.
- Integration tests run what these builders print on Oracle 23, and check that Oracle rejects each combination Fluent refuses.
  The refusals were also checked on Oracle XE 18 and 21, which stand in for 19c.

### Changed
- `OracleSqlParser.Fluent`: `Having` now throws when the statement has `FOR UPDATE`, and `ForUpdate` throws when the query has
  `HAVING`. Oracle rejects that combination (ORA-01786), so code that built it produced SQL that failed when it ran.

### Fixed
- `OracleSqlParser.Fluent`: `ForUpdate` accepts a parenthesized query, `(SELECT ...) FOR UPDATE`, which Oracle allows. It checks
  the query inside the parentheses for `DISTINCT`, `GROUP BY`, set operations, `ORDER BY`, `OFFSET` and `FETCH`. The
  `DISTINCT` error message now names ORA-01786, the error Oracle raises.

## [Fluent 0.2.0-preview.1] - 2026-11-30

### Added
- `Sql.Lit` takes dates and times: `DateOnly` prints a `DATE '2024-03-15'` literal, `DateTime` a `TIMESTAMP` literal with
  fractional seconds when the value has them, and `DateTimeOffset` a `TIMESTAMP` literal with its offset
  (`TIMESTAMP '2024-03-15 14:30:00 +02:00'`). Formatting uses the invariant culture and the Gregorian calendar, whatever the
  current culture. The Oracle integration tests check that Oracle reads back the same values.
## [Fluent 0.1.0-preview.1] - 2026-11-21

First preview of `OracleSqlParser.Fluent`, released on its own. It depends on `OracleSqlParser` 1.0.0 or later.

### Added
- `OracleSqlParser.Fluent` 0.1.0-preview.1: a new package of fluent builders that create and edit SELECT, INSERT, UPDATE,
  DELETE and MERGE trees, and the expressions they need. A built tree is structurally equal to the parse of its printed SQL.
  `ToSql` and `Validate` check that the tree is complete and that the SQL parses for the target Oracle version (19c or 23ai).
  It is versioned on its own (0.x), like `OracleSqlParser.Guard`. See its README.
- Paging with bind variables (`Offset` and `FetchFirst` take an expression), `Set` replaces an existing assignment to the
  same column, and `Negate` builds a unary minus.
- The builders refuse combinations Oracle rejects: `FOR UPDATE` with `OFFSET`/`FETCH`, `DISTINCT`, `GROUP BY` or a set
  operation; `*` mixed with other select items; duplicate INSERT or SET columns; and a second `WHEN MATCHED` clause.

## [1.0.0] - 2026-11-20

First stable release. The public API of `OracleSqlParser` is frozen: it is the API of 1.0.0-rc.4, now recorded in
`PublicAPI.Shipped.txt`, and from here on a breaking change needs a new major version (see "Versioning and
compatibility" and "Guarantees" in the README). `OracleSqlParser.Guard` 0.11.1-preview.1 is released alongside it,
unchanged except that it depends on the stable 1.0.0 (Guard stays experimental and 0.x).

### Changed
- The packages are stable: install without `--prerelease`.
- Package and README links point to the renamed repository, `github.com/aklein53/OracleSqlParser`.

## [1.0.0-rc.4] - 2026-11-20

Fourth release candidate, and the last with breaking changes: 1.0.0 freezes the public API (see "Versioning and
compatibility" in the README). `OracleSqlParser.Guard` 0.11.0-preview.1 is released alongside it: Guard 0.10 uses
members renamed below and does not work with this version of the core library.

### Added
- README: a "Versioning and compatibility" section stating what counts as a breaking change from 1.0.0 on.
- README: a "Guarantees" section (spans, traversal, SourceEditor preservation, the canonical printer, identifier
  spelling and folding, and the keyword pseudo-columns). Each guarantee is checked by a test: `SpanInvariantTests`,
  `TraversalCompletenessTests` and `SourceEditorPreservationTests`, over the corpora and a deterministic fuzz run.

### Changed (breaking)
- Two names now denote different nodes. Code that still compiles, such as `Visit(ReturningClause)` or `OfType<SetClause>()`,
  changes meaning without an error: `ReturningClause` was the JSON/XML `RETURNING type` clause and is now the DML `RETURNING`
  clause (the JSON one is `ReturningTypeClause`); `SetClause` was one `col = expr` assignment and is now the whole `SET` clause
  (the assignment is `SetItem`). Search for both names when you upgrade.
- The DML `RETURNING` clause is a node that spans its keyword through its `INTO` target, as the other clauses do. The
  JSON and XML `RETURNING type` clause, which was also called `ReturningClause`, is renamed.

  | Property | Was | Is |
  |---|---|---|
  | `ReturningClause` (JSON/XML `RETURNING type`) | class `ReturningClause` | class `ReturningTypeClause` (same members) |
  | `DmlStatement.Returning` | `List<ReturningItem>` | `ReturningClause?` (`.Items`, and a required `.Into`, since Oracle needs the INTO after DML RETURNING) |
  | `DmlStatement.ReturningInto` | `IntoClause?` | removed; use `Returning.Into` |
  | `ExecuteImmediateStatement.ReturningInto` | `IntoClause?` | unchanged; documented as the `RETURNING INTO` of the dynamic SQL |
  | `FetchClause.Next` | `bool`, compared structurally | `bool`, marked spelling only: `FETCH NEXT n` and `FETCH FIRST n` compare equal |
  | `ExistsExpression.Subquery` | `SelectStatement` | `SelectStatement` as `.Query` |
  | `InExpression.Subquery` | `SelectStatement?` | `SelectStatement?` as `.Query` |
  | `InsertStatement.ValueRows` | `List<List<Expression>>` | removed; use `InsertStatement.Values.Rows[i].Values` |
  | `InsertStatement.RecordValue` | `Expression?` | removed; use `InsertStatement.Values.Record` |
  | `InsertStatement.Values` (new) | n/a | `ValuesClause?`; exactly one of `Values` and `Query` is set |
  | `InsertIntoClause.Values` | `List<Expression>` | `ValuesClause?` (one row) |
  | `ValuesQuery.Rows`, `ValuesTable.Rows` | `List<List<Expression>>` | `List<RowValue>` (`.Values`) |
  | `UpdateStatement.Set` | `List<SetClause>` | `SetClause` (required, spans `SET`; `.Items` holds the assignments) |
  | `SetClause` (one assignment, `col = expr`) | class `SetClause` | class `SetItem` (same members: `Columns`, `Value`, `Row`). The new `SetClause.Items` is required |
  | `WindowSpec.PartitionBy`, `FunctionCall.PartitionBy`, `MatchRecognizeTable.PartitionBy` | `List<Expression>` | `PartitionByClause?` (`.Items`, spanning `PARTITION BY`) |
  | `JoinTable.LeftPartitionBy`, `JoinTable.RightPartitionBy` | `List<Expression>` | `PartitionByClause?` (`.Items`, spanning `PARTITION BY (...)`) |

  | `InsertStatement.Columns`, `InsertIntoClause.Columns` | `List<Identifier>` | `List<ColumnReference>`, so `INSERT INTO t x (x.a)` keeps its qualifier (Oracle 23 accepts it; the parser does not reject it) |

  New nodes: `ValuesClause` (spans `VALUES` through its last row or record) and `RowValue` (spans one row's parentheses).

  `ModelClause.PartitionBy` stays a list of select items, since a model's partitioning takes aliased expressions.

- `FORALL` has one `Bounds` property, whose type says which form is written.

  | Property | Was | Is |
  |---|---|---|
  | `ForallStatement.Lower`, `ForallStatement.Upper` | `Expression?` | removed; `ForallRange` (`.Lower`, `.Upper`, both required) |
  | `ForallStatement.IndicesOf`, `BetweenLow`, `BetweenHigh` | `Expression?` | removed; `ForallIndicesOf` (`.Collection`, `.Low`, `.High`) |
  | `ForallStatement.ValuesOf` | `Expression?` | removed; `ForallValuesOf` (`.Collection`) |
  | `ForallStatement.Bounds` (new) | n/a | `required ForallBounds`, the base of the three forms |

- `CALL ... INTO` is an `IntoClause` with its one target, as the other INTO clauses are.

  | Property | Was | Is |
  |---|---|---|
  | `CallStatement.Into` | `Expression?` | `IntoClause?` (`.Targets`, one target; `BulkCollect` is always false) |

  `CALL f() BULK COLLECT INTO :a` and `CALL f() INTO :a, :b` are rejected, as Oracle rejects them (ORA-03049, ORA-03048).

- Renamed for the `...Clause` suffix that the other clause nodes use:

  | Property | Was | Is |
  |---|---|---|
  | `ErrorLogging` (class; `DmlStatement.ErrorLogging` keeps its name) | `ErrorLogging` | `ErrorLoggingClause` |
  | `PivotTable.InSubquery` | `SelectStatement?` | `SelectStatement?` as `.InQuery`, as `InExpression.Query` and `ExistsExpression.Query` are named |

- Pairs of flags that are one choice are enums:

  | Property | Was | Is |
  |---|---|---|
  | `FunctionCall.IgnoreNulls`, `FunctionCall.RespectNulls` | `bool`, `bool` | `NullTreatment?` (`enum NullTreatment { Ignore, Respect }`) |
  | `FunctionCall.FromLast` | `bool?` | `FirstOrLast?` `NthFrom` (`enum FirstOrLast { First, Last }`, shared with KEEP) |
  | `KeepClause.First` | `bool` | `FirstOrLast` `Position` (required: KEEP always writes FIRST or LAST) |
  | `ForUpdateClause.NoWait`, `ForUpdateClause.SkipLocked` | `bool`, `bool` | removed; `ForUpdateClause.Wait` is `LockWait?` (`enum LockWait { NoWait, Wait, SkipLocked }`) |
  | `ForUpdateClause.Wait` (seconds) | `Expression?` | `Expression?` as `WaitSeconds`, set with `LockWait.Wait` |
  | `LockTableStatement.NoWait` | `bool` | removed; `LockTableStatement.Wait` is `LockWait?` |
  | `LockTableStatement.Wait` (seconds) | `Expression?` | `Expression?` as `WaitSeconds`, set with `LockWait.Wait` |

  `CommitWrite.Wait` keeps its `WaitMode` (`Wait`, `NoWait`), which is unchanged.

- `ForUpdateClause.Wait` and `LockTableStatement.Wait` keep their names, but their type changed from `Expression?` to `LockWait?`.
  So `Wait != null` now also matches `NOWAIT` and, for `FOR UPDATE`, `SKIP LOCKED`. Code that tested for a wait must test for
  `LockWait.Wait`, and reads the seconds from `WaitSeconds`, which is set exactly when `Wait` is `LockWait.Wait`.

- Labels are names, and are typed as names:

  | Property | Was | Is |
  |---|---|---|
  | `Statement.Labels` | `List<string>` (upper-cased value) | `List<Identifier>`, so a label keeps its spelling and quoting (`Value`, `Text`, `Quoted`) |

  `BlockStatement.EndName` (the label after `END`, or the subprogram name of a subprogram body) and the package `EndName`s keep their names.

- Statement labels are `Identifier` nodes, so the visitor and rewriter visit them, and `SqlNodeComparer` compares them with
  their quoting: `<<a>>` and `<<"a">>` are different labels. A labelled statement's span starts at its first `<<`, as a labelled
  block's does, so `SourceEditor.Replace` on a labelled statement replaces the label with it; replacing with text that
  repeats the label duplicates it.
- Visitor and rewriter overloads follow the type changes: `MergeClause` is abstract, with `MergeMatchedClause` and
  `MergeNotMatchedClause` as its subclasses, and `ErrorLogging` is `ErrorLoggingClause`.
- `FunctionCall`'s children come out in source order: `PartitionBy` (of `APPROX_RANK`) comes before `OrderBy`, and `Over` last.
- `IGNORE NULLS` and `RESPECT NULLS` together on one call are rejected, as Oracle rejects them (ORA-30484):
  `LAG(x) IGNORE NULLS RESPECT NULLS OVER (...)` and `LAG(x RESPECT NULLS) IGNORE NULLS OVER (...)`. The parser used to accept
  them and the generator dropped one of the two.
- `SqlScriptGenerator` throws `InvalidOperationException` for an `InsertStatement` with neither or both of `Values` and `Query`
  set, instead of writing an empty or ambiguous INSERT.
- `KEEP (DENSE_RANK ...)` and `NTH_VALUE ... FROM FIRST|LAST` share one enum, `FirstOrLast`. `NullsOrdering` (`NULLS FIRST|LAST`)
  and `WaitMode` are unchanged.

- Anchored types take an enum:

  | Property | Was | Is |
  |---|---|---|
  | `DataType.Attribute` (`"TYPE"` or `"ROWTYPE"`) | `string?` | `TypeAnchor?` `Anchor` (`enum TypeAnchor { Type, RowType }`) |

  `ColumnReference.Attribute` and `FunctionCall.Attribute` stay strings, because cursor attributes (`%FOUND`, `%ROWCOUNT`,
  `%BULK_EXCEPTIONS`) are an open set. Their XML docs list the common values and say that `SQL%FOUND` parses as a
  `ColumnReference` with `Attribute` set. `SqlAnalysis.GetColumns` already leaves those out, so its output is unchanged.

- `MERGE` clauses are two node types, so each has only the members it uses. Each spans `WHEN` through the end of its action.

  | Property | Was | Is |
  |---|---|---|
  | `MergeClause` | one class for both kinds | abstract base with no members (it spans `WHEN` through the action); `MergeMatchedClause` and `MergeNotMatchedClause` derive from it |
  | `MergeClause.AndCondition` | `Expression?` | removed. Oracle has no condition after `MATCHED`: `WHEN MATCHED AND c` and `WHEN NOT MATCHED AND c` are rejected (ORA-02000); write the condition as the action's `WHERE` |
  | `MergeClause.Matched` | `bool` | removed; the type says it (`WHEN MATCHED` is `MergeMatchedClause`) |
  | `MergeClause.Set`, `UpdateWhere`, `DeleteWhere` | on `MergeClause` | `MergeMatchedClause.Set`, `.UpdateWhere`, `.DeleteWhere` |
  | `MergeClause.InsertColumns`, `InsertValues`, `InsertWhere` | on `MergeClause` | `MergeNotMatchedClause.Columns`, `.Values` (`ValuesClause`, one row), `.Where` |
  | `MergeMatchedClause.Set` | `List<SetClause>` | `SetClause` (required, `.Items`) |

- The parser rejects `WHEN MATCHED THEN INSERT`, `WHEN NOT MATCHED THEN UPDATE` and the `AND` condition form, which used to parse. Oracle rejects all three
  (ORA-02000). A `DELETE` action without `UPDATE` is still rejected.

### Fixed
- Span bug: a node that consumed no tokens had `End` before `Start` on the parse (for example the empty `DatafileSpec` of
  `CREATE TEMPORARY TABLESPACE tmp TEMPFILE DROP 't.dbf' SIZE 5M REUSE`, which parsed, and the empty `GrantPrivilege` of
  `GRANT TO PROCEDURE ...`, which failed). Such a node is now zero-width at the next token. The table under `PIVOT`,
  `UNPIVOT` or `MATCH_RECOGNIZE` had a `[0,0)` span, and hint arguments had offsets relative to the hint text. Both now
  have source offsets.
- `DBTIMEZONE` and `SESSIONTIMEZONE` are reported as `ColumnUseKind.PseudoColumn` by `SqlAnalysis.GetColumns`, as the other
  keyword pseudo-columns are. They were reported as `Column`.

## [1.0.0-rc.3] - 2026-11-18

Third release candidate. `OracleSqlParser.Guard` 0.10.0-preview.1 is released alongside it: Guard 0.9 reads the clause
properties changed below and does not work with this version of the core library.

### Changed (breaking)
- The remaining query and DML clauses are nodes that span their keyword, as ScriptDom's are: `OFFSET`, `WITHIN GROUP`,
  `WITH`, `INTO` and the grouping elements of `GROUP BY`. Each one is taken as written, or replaced, without a search for
  the keyword. Grouping is typed, so `ROLLUP`, `CUBE` and `GROUPING SETS` are no longer function calls.

  | Property | Was | Is |
  |---|---|---|
  | `SelectStatement.Offset` | `Expression?` | `OffsetClause?` (`.Offset`), spanning `OFFSET n ROW\|ROWS` |
  | `FunctionCall.WithinGroup` | `OrderByClause?` | `WithinGroupClause?` (`.OrderBy`), spanning `WITHIN GROUP (...)` |
  | `KeepClause.OrderBy` | `OrderByClause?` | `OrderByClause` (required: `KEEP` always has its `ORDER BY`) |
  | `MergeClause.UpdateWhere`, `MergeClause.DeleteWhere`, `MergeClause.InsertWhere` | `Expression?` | `WhereClause?` (`.Condition`) |
  | `GroupByClause.Items` | `List<Expression>` | `List<GroupingSpec>` (see the grouping kinds below) |
  | `SelectStatement.With` | `List<CommonTableExpression>` | `WithClause?` (`.Ctes`, `.Declarations`) |
  | `SelectStatement.WithDeclarations` | `List<Declaration>` | removed; use `With.Declarations` |
  | `QuerySpecification.Into`, `DmlStatement.ReturningInto`, `ExecuteImmediateStatement.Into`, `ExecuteImmediateStatement.ReturningInto` | `List<Expression>` | `IntoClause?` (`.Targets`, `.BulkCollect`) |
  | `QuerySpecification.IntoBulkCollect`, `DmlStatement.ReturningBulkCollect`, `ExecuteImmediateStatement.BulkCollect`, `ExecuteImmediateStatement.ReturningBulkCollect` | `bool` | removed; use `IntoClause.BulkCollect` |
  | `FetchStatement.Into` | `List<Expression>` | `IntoClause` (required: `FETCH` always has its `INTO`, and `.Targets` holds the variables) |
  | `FetchStatement.BulkCollect` | `bool` | removed; use `IntoClause.BulkCollect` |

- New nodes: `OffsetClause`, `WithinGroupClause`, `WithClause` and `IntoClause`, and the abstract `GroupingSpec` with its
  kinds. `GROUP BY` elements are written as:

  | Written | Was | Is |
  |---|---|---|
  | `a` | `Expression` | `ExpressionGrouping` (`.Expression`) |
  | `(a, b)` | `ExpressionList` | `CompositeGrouping` (`.Items`) |
  | `()` | `ExpressionList` | `GrandTotalGrouping` |
  | `ROLLUP(...)` | `FunctionCall` named `ROLLUP` | `RollupGrouping` (`.Items`) |
  | `CUBE(...)` | `FunctionCall` named `CUBE` | `CubeGrouping` (`.Items`) |
  | `GROUPING SETS(...)` | `FunctionCall` named `GROUPING SETS` | `GroupingSetsGrouping` (`.Sets`) |

- A single parenthesized expression, `(a)`, is an `ExpressionGrouping` holding its `ParenthesizedExpression`, as it is
  everywhere else in the tree.
- `SqlAnalysis.GetFunctions` no longer reports `ROLLUP`, `CUBE` or `GROUPING SETS`, and `OracleSqlParser.Guard`'s function
  allowlist no longer exempts them by name. `GROUPING()`, `GROUPING_ID()` and `GROUP_ID()` are still functions. `ROLLUP(ROLLUP(a))`
  still reports `ROLLUP` as a function, because Oracle reads it as a call to an unknown function.
- The parser rejects the grouping forms Oracle rejects at parse time: a composite holding a list, a composite holding a
  `ROLLUP`, `CUBE` or `GROUPING SETS` call, `()` inside a list, an empty `ROLLUP()`, `CUBE()` or `GROUPING SETS()`, a nested
  `GROUPING SETS`, and `ROLLUP(a) + 1`. A bare `WITH` followed by `SELECT` or `(` is also rejected, as Oracle rejects it.
  `EXECUTE IMMEDIATE ... INTO a INTO b` (a second `INTO`) is rejected too.
- Deliberate new rejections, each one Oracle also rejects at parse or compile time:
  - `OFFSET n` must be followed by `ROW` or `ROWS` (ORA-03047). `SELECT a FROM t OFFSET 5` used to parse.
  - `MERGE ... WHEN [NOT] MATCHED THEN DELETE [WHERE ...]` is rejected, since Oracle has no delete-only MERGE action (ORA-02000).
    `DeleteWhere` now means only the `DELETE WHERE` of an `UPDATE SET ... DELETE WHERE` action.
  - `EXECUTE IMMEDIATE` clauses must come in Oracle's order: `[BULK COLLECT] INTO`, then `USING`, then `RETURNING [BULK COLLECT] INTO`
    (PLS-00103 otherwise). `INTO` and `RETURNING INTO` cannot be used together (PLS-00429).
- The generated SQL is unchanged for the 915-file real-world corpus and for the test suite, with one exception: `ROLLUP`,
  `CUBE` and `GROUPING SETS` are printed in upper case, as Oracle keywords. A lower-case `GROUP BY rollup(a)` used to print
  as it was written, and now prints `GROUP BY ROLLUP(a)`. The JSON and shape output gain the clause level
  (`offset=(OffsetClause offset=5)`, `groupBy=(GroupByClause items=[(ExpressionGrouping expression=A)])`).
- `OracleSqlParser.Guard` reads these properties, so it is updated in this release and needs this version of the core library
  (as rc.2 noted for its own changes).

## [1.0.0-rc.2] - 2026-11-18

Second release candidate. `OracleSqlParser.Guard` 0.9.0-preview.1 is released alongside it: Guard 0.8 reads the clause
properties changed below and does not work with this version of the core library.

### Changed (breaking)
- Query and DML clauses are nodes, as in ScriptDom, so a clause spans its keyword instead of only its body. This is
  what lets a caller take a clause as written, or replace it, without scanning the token stream back for the keyword.

  | Property | Was | Is |
  |---|---|---|
  | `QuerySpecification.From`, `UpdateStatement.From`, `DeleteStatement.From` | `List<TableReference>` | `FromClause?` (`.Tables`) |
  | `QuerySpecification.Where`, `UpdateStatement.Where`, `DeleteStatement.Where` | `Expression?` | `WhereClause?` (`.Condition`) |
  | `QuerySpecification.StartWith` | `Expression?` | `StartWithClause?` (`.Condition`) |
  | `QuerySpecification.ConnectBy` | `Expression?` | `ConnectByClause?` (`.Condition`) |
  | `QuerySpecification.GroupBy` | `List<Expression>` | `GroupByClause?` (`.Items`) |
  | `QuerySpecification.Having` | `Expression?` | `HavingClause?` (`.Condition`) |
  | `SelectStatement.OrderBy` | `List<OrderByItem>` | `OrderByClause?` (`.Items`) |
  | `FunctionCall.OrderBy`, `FunctionCall.WithinGroup`, `KeepClause.OrderBy`, `WindowSpec.OrderBy`, `MatchRecognizeTable.OrderBy`, `ModelRule.OrderBy` | `List<OrderByItem>` | `OrderByClause?` (`.Items`) |

  An absent clause is null, so `.Count == 0` becomes `is null` and `SELECT 1` has a null `From`. The JSON and shape
  output gain the clause level (`where=(WhereClause condition=...)`).
- `QuerySpecification.NoCycle` moved to `ConnectByClause.NoCycle`, and `SelectStatement.OrderSiblings` to
  `OrderByClause.Siblings`: a modifier belongs to the clause it modifies, as `GroupByClause.All` does in ScriptDom.
- The condition inside a clause is required, so a rewriter that returns null for the condition of a `WHERE` now throws
  instead of silently dropping the clause. Return null for the `WhereClause` to remove the clause.
- The graph pattern `WHERE` (`GraphTable`, `GraphVertexPattern`, `GraphEdgePattern`) and `RefreshClause.StartWith` are
  unchanged: ScriptDom has no nested `WhereClause`, and a materialized view's `START WITH <date>` is not a clause of a
  query.

## [1.0.0-rc.1] - 2026-11-15

Release candidate for 1.0: the public API is frozen and will ship as 1.0.0 unless problems are found.
`OracleSqlParser.Guard` 0.8.0-preview.1 is released alongside it (it no longer uses the removed `SqlWriter`; Guard 0.7
does not work with this version of the core library).

### Changed (breaking)
- Public API reviewed and frozen with PublicApiAnalyzers (`PublicAPI.*.txt`); any public surface change now fails the build
  until the baseline is updated.
- Removed `SqlWriter` (use `SqlScriptGenerator`), the untyped `SqlVisitor` (use `SqlNodeVisitor`) and
  `SqlNode.Children()` (use `GetChildren()`).
- `Lexer` and `AstPrinter` are internal; `ParseResult` can no longer be constructed or mutated by callers.
- Renamed `Block` → `BlockStatement`, `SqlPlusCommand` → `SqlPlusCommandStatement`, `TablespaceType` →
  `TablespaceKind`, `DualityAnnotation` → `DualityAnnotationKind` (also changes the JSON `type` values).
- The `Operator` of `BinaryExpression`, `UnaryExpression` and `QuantifiedComparison` is an enum instead of a string:
  `BinaryOperator` (for example `Equals`, `NotEquals`, `And`, `MultisetUnionAll`) and `UnaryOperator` (`Plus`, `Minus`,
  `Not`, `Prior`, `ConnectByRoot`). `!=`, `^=` and `~=` are all `NotEquals`; the spelling written is kept in the new
  `OperatorSpelling` property, and `OperatorExtensions.ToSql()` gives the canonical SQL text. Shapes and JSON show the
  member name (for example `(Equals a 1)` and `"operator": "Equals"`).
- `MergeClause.InsertColumns` is a list of `ColumnReference` (was `Identifier`); `CastExpression.Type` is nullable
  (`XMLSERIALIZE(... NO INDENT)` has no type).
- `@file` / `@@file` take the rest of the line as one raw string argument.

### Added
- `ParseOptions.SqlPlusScript` (default off) for SQL*Plus script line rules: a line-end `-` continues a command or SQL
  statement, and a blank line ends an unterminated SQL statement (unless `SET SQLBLANKLINES ON`).
- SQL*Plus host commands `$ cmd` / `! cmd`; `&name`/`&&name` substitution variables as names (`CREATE USER &u`,
  `&&owner..pkg.f`).
- Under `ParseOptions.SqlPlusScript`, a `HOST` command continued with a line-end `-` is one `SqlPlusCommandStatement`
  whose arguments cover both lines (SQL*Plus drops the hyphen and joins the lines; so does the parser).
- Code-based access control: `GRANT role TO PACKAGE|FUNCTION|PROCEDURE [schema.]name` and the matching `REVOKE` (Oracle 12c+),
  with substitution names. The grantee carries `ProgramKind` and `ProgramSchema` (`Name` stays the unit name).
- Statement-level `PRAGMA INLINE (subprogram, 'YES'|'NO')` in an executable section (`InlinePragmaStatement`); the
  declaration form (`PragmaDeclaration`) is unchanged.
- A table function named in a query's FROM clause without `TABLE(...)` (Oracle 18c+): `FROM dbms_xplan.display()`,
  `FROM hr.pkg.f(1, 2) t`, `FROM (pkg.f(a)) m`. It is a `TableFunction` with the new `WithoutTableKeyword` flag set;
  `TABLE(...)` trees are unchanged.
- Conditional compilation around the clauses of a subprogram heading, between the RETURN type and IS/AS or `;` (for
  example `$IF $$rac_lt_11_2 $THEN $IF ... $THEN RESULT_CACHE RELIES_ON (...) $END $END`): `ProgramOptions.Conditionals`
  of `ConditionalProgramOptions`, with `$ELSIF`/`$ELSE` branches. Empty branches are accepted, as Oracle accepts them.
- `CREATE TYPE t;` (`TypeKind.Incomplete`), `TABLE OF REF t` (`DataType.Ref`), `APPROX_RANK(PARTITION BY ...)`
  (`FunctionCall.PartitionBy`), `(SELF AS t).m()` (`CastKind.GeneralizedInvocation`), `SET(nt)`, member access after
  `TREAT(...)` and method calls.
- `tools/RealWorldCorpus` (parse and round-trip whole repositories) and `tools/Fuzz` (contract fuzzer); a deterministic
  fuzz run is part of the unit suite.

### Fixed
- The SQL generator printed `CHARACTER VARYING(10)` (and the `NATIONAL CHARACTER`, `NCHAR` and `CHAR` forms) as
  `CHARACTER(10) VARYING`, which Oracle rejects.
- Found by parsing 915 files from open-source PL/SQL projects (utPLSQL, Logger, Oracle sample schemas and examples, and
  others; 97% of files now parse cleanly and all of them round-trip): a `/` line after `CREATE TYPE`, `DROP` and other
  statements without `;` now ends them instead of being read as division or swallowing the next statement; `/*` in an
  `@` path is no longer a comment; `FILE` is a valid PL/SQL variable name.
- Found by fuzzing (530,000 inputs): no stack overflow when printing, generating, cloning or analysing very deep trees or
  10,000-join chains; indented JSON stays linear for deep trees; `a IN (1) IN (2)` and similar chained comparisons,
  AUDIT options, column constraints after unrecognised words, and quoted statement labels round-trip.
- A quoted or dotted user-defined type name keeps its quoting in the generated SQL: `"ab"` no longer prints as `ab` (the
  type AB), and `hr."my type"` and `"a.b".t` no longer lose their quotes. The parts are in the new `DataType.NameParts`;
  `DataType.Name` is unchanged. A quoted type name is also accepted in a column definition and an external parameter.

### Changed
- `OracleSqlParser.Guard` is versioned independently of the core library and stays 0.x while experimental.
- Unit and Guard tests run on both net8.0 and net10.0 in CI.
- README code samples are compiled by a unit test.
- Tagged releases create a GitHub release with the CHANGELOG section as notes.
- The generator prints a user-defined type name as typed under `IdentifierCasing.Preserve`, like other identifiers (it was
  upper-cased). `IdentifierCasing.Uppercase` and `Lowercase` apply as they do to other identifiers.

## [0.7.0-preview.1] - 2026-11-14

### Added
- The library is marked `IsAotCompatible`: trim/Native AOT analyzers run on every build, and CI publishes and runs a
  Native AOT smoke app.
- The Oracle 23 Free integration suite runs in CI on every push; releases publish only when it passes.
- 59 expert-written stress tests (reporting, ETL and DBA-style SQL and PL/SQL), each checked for tree shape, generator
  round trip, and identical results from Oracle for the original and generated SQL.

### Fixed
- `NTH_VALUE(x, n) FROM FIRST|LAST` was read as a table named `FIRST`/`LAST`; it is now `FunctionCall.FromLast`.
- String literals may span lines (an unterminated literal still recovers on the next line).
- `SQL%BULK_EXCEPTIONS.COUNT` (a member after a `%` attribute) parses, e.g. as a FOR range bound.

### Changed
- `AstPrinter` and `AstJson` read node properties through generated code instead of reflection.

## [0.6.0-preview.1] - 2026-11-14

### Changed (breaking)
- Mandatory child properties of AST nodes are `required` (179 properties): building a node without them no longer
  compiles. `CreateDualityViewStatement.Query` is nullable (null for the GraphQL form).

### Added
- XML documentation on every public type and member, enforced by the build; reviewed against Oracle syntax.

## [0.5.0-preview.1] - 2026-11-14

### Added
- `ParseError.Code` (PSP0001–PSP0099), `Length`, `Expected`, `FormatWithCaret`; `ParseException.Errors`.
- `SqlParser.TryParse`, `ParseSelect`, `TryParseSelect`.
- `SqlAnalysis`: `GetTables`, `GetColumns`, `GetBinds`, `GetFunctions`.
- `OracleSqlParser.Cli`, a `dotnet tool` (`oraclesqlparser`).

## [0.4.0-preview.1] - 2026-11-14

### Added
- Typed nodes replacing token trees for application DDL: CREATE/ALTER USER, ROLE, PROFILE, TABLESPACE; DIRECTORY,
  DATABASE LINK, CONTEXT; AUDIT/NOAUDIT and AUDIT POLICY; ALTER INDEX/SEQUENCE/MATERIALIZED VIEW; COMPILE on program
  units; ALTER TRIGGER/VIEW; ALTER TABLE partition maintenance; ANALYZE; GRANT/REVOKE ON SCHEMA.
- Oracle 23ai: GRAPH_TABLE and CREATE PROPERTY GRAPH, CREATE/ALTER DOMAIN, JSON relational duality views, `JSON {}` /
  `JSON []` constructors, ANNOTATIONS — accepted and rejected exactly as Oracle 23 Free does.
- Syntax: `IS [NOT] TRUE/FALSE`, interval expressions, JSON dot-notation after array steps, RETURNING OLD/NEW, LOG
  ERRORS on MERGE, UPDATE/DELETE … FROM, partitioned outer join, VALUES in WITH, FETCH APPROX, PL/SQL 21c iteration
  controls, conditional compilation, qualified expressions, chained calls, `EXEC :x := 1`.
- `ParseOptions.OracleVersion` (19/21/23): newer syntax produces a diagnostic while the tree is still built.

### Changed (breaking)
- `ExecStatement.Body`, `DmlStatement.Returning` as `ReturningItem`s, FOR loops as `Iterands`/`Controls`, parameter
  lists as `ParameterItem`s, `CreateViewStatement.Columns` as `ViewColumn`s; `**` is rejected in SQL expressions.

### Fixed
- SQL generator printed constraint states in an order Oracle rejects (`DISABLE NOVALIDATE RELY`).

## [0.3.0-preview.1] - 2026-11-13

### Added
- Token stream with trivia (`ParseResult.Tokens`, `Token.LeadingTrivia`), `FirstTokenIndex`/`LastTokenIndex` on nodes.
- `SourceEditor` / `SourceEdits` for format-preserving edits.
- SQL*Plus `SET DEFINE` handling for `&` substitution variables.

## [0.2.0-preview.1] - 2026-11-13

### Added
- Typed visitor (`SqlNodeVisitor` with `Visit`/`ExplicitVisit`), `SqlNodeRewriter`, `DeepClone`,
  `SqlNodeComparer.StructurallyEqual`, all generated by `tools/AstGen`.

## [0.1.0-preview.2] - 2026-11-13

### Added
- `SqlScriptGenerator` for every statement type, with ScriptDom-style options.

### Fixed
- Robustness: no hangs, no stack overflows (nesting limit), `Parse` never throws; error recovery across `/`.

### Changed
- QueryGuard moved to a separate, experimental Guard package; its README no longer makes security claims.

## [0.1.0-preview.1] - 2026-11-13

- First preview: Oracle SQL and PL/SQL parser producing a typed AST.
