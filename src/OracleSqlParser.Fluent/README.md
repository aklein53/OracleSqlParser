# OracleSqlParser.Fluent

Fluent builders that create and edit [OracleSqlParser](https://github.com/aklein53/OracleSqlParser) syntax trees. They are for
two jobs: generating and modifying DML in an application, and writing expected trees in test fixtures.

The builders return ordinary parser nodes (`SelectStatement`, `InsertStatement`, `ColumnReference`, ...), so the generator,
`SqlNodeComparer`, the visitor and the rewriter all work on them unchanged.

The guarantee: every tree the builders produce is the tree the parser returns for the SQL they print. Parentheses that the
printed text needs are inserted as `ParenthesizedExpression` nodes, and names are read by the parser's own identifier rules.
`ToSql` checks this at run time, so a tree that would print as different SQL is refused.

## Installing

```
dotnet add package OracleSqlParser.Fluent
```

The package depends on `OracleSqlParser`. It targets net8.0 and net10.0, is marked `IsAotCompatible`, and uses no reflection.

## Building from source

```
dotnet build OracleSqlParser.slnx -c Release -warnaserror
dotnet test tests/OracleSqlParser.Fluent.Tests -c Release
```

Add `-p:CI=true` to the test run to test net8.0 as well, when the .NET 8 runtime is installed.

### Several Oracle versions, or no target

An application that serves several Oracle versions may not know which one it is printing for. Pass `target: null` to check
the round trip only: the completeness checks run, the SQL is printed, and it is reparsed with the newest version the core parser
defines (the largest `OracleVersion`). The printed tree must still read back as the same tree, so a tree that would print as
different SQL is refused. Nothing checks the version, so SQL that Oracle 19c rejects, such as `SELECT 1` or `TRUE`, is printed.
The builders refuse the 19c-invalid forms they can detect when they are called, whatever the target. Others, such as `Sql.Lit(true)`,
a `SELECT` without `FROM`, or multi-row `VALUES`, are caught only when the SQL is printed with a 19c target. A null target does not
catch them, so it prints SQL that Oracle 19c rejects.

The printed text is the generator's canonical form. It is not byte-identical to a parsed template in general: keywords are
upper-cased, `LEFT JOIN` is written `LEFT OUTER JOIN`, and a semicolon is added unless `IncludeSemicolons` is off. The text reads
back as the same tree, which is the guarantee. Passing `target: default` is the same as `target: null`, since the default of a
nullable type is null.

```csharp
string any = query.ToSql(target: null);     // round-trip check only; no version check
string nineteen = query.ToSql();             // the default: Oracle 19c
string alsoAny = query.ToSql(target: default); // the same as target: null
```

## Printing without checks

Printing through the core `SqlScriptGenerator`, with no Fluent checks, is a supported path in 1.x for callers who must never throw
while printing. It does not check that the tree is complete, that the SQL parses, or that it reads back as the same tree, so an
incomplete tree prints as `SET ` with nothing after it. `ToSql` is the checked alternative, not its replacement: use it whenever the
SQL must be known to be complete and to read back.

```csharp
string plain = new SqlScriptGenerator().Generate(query); // never throws for a Fluent check; may print invalid SQL
string verified = query.ToSql(target: null);             // throws when the tree is incomplete or does not read back
```

## Quick start

```csharp
using OracleSqlParser;
using OracleSqlParser.Fluent;

var q = Sql.Select("e.name", "e.sal")
    .From("emp", "e")
    .LeftJoin("dept", "d", Sql.Col("e.dept_id").Eq(Sql.Col("d.id")))
    .Where(Sql.Col("e.sal").Gt(Sql.Bind("min")))
    .OrderByDesc("e.sal")
    .FetchFirst(10);
string sql = q.ToSql(target: OracleVersion.Oracle19);
// SELECT e.name, e.sal FROM emp e LEFT OUTER JOIN dept d ON e.dept_id = d.id WHERE e.sal > :min ORDER BY e.sal DESC FETCH FIRST 10 ROWS ONLY

var parsed = (SelectStatement)SqlParser.ParseStatement("SELECT * FROM orders o WHERE o.status = 'OPEN'");
parsed.AndWhere(Sql.Col("o.tenant_id").Eq(Sql.Bind("tenant")));
parsed.ToSql(); // SELECT * FROM orders o WHERE o.status = 'OPEN' AND o.tenant_id = :tenant

var update = Sql.Update("emp").Set("sal", Sql.Col("sal").Times(Sql.Lit(1.1m))).Where(Sql.Col("id").Eq(Sql.Bind("id")));
update.ToSql();
```

Test fixtures compare a built tree with a parsed one:

```csharp
var built = Sql.Select(Sql.Col("e.name")).From("emp", "e");
string expectedSql = "SELECT e.name FROM emp e";
Assert.True(SqlNodeComparer.StructurallyEqual(built, SqlParser.ParseStatement(expectedSql)));
```

## Names and literals

- A `string` parameter is a name, an alias, a bind name or a literal value. It is never SQL text. Only `Sql.Expr` parses SQL
  text. `Sql.Col("count(*)")` and `Select("a; drop table t")` throw `ArgumentException`.
- Names follow the parser's rules. Unquoted parts are compared upper-cased: in the tree, `"e.sal"` has the values `E` and
  `SAL`, so it matches `E.SAL`. They print as you wrote them (`e.sal`). Quoted parts keep their case:
  `Sql.Col("\"Order\".\"Id\"")`. Invalid names (`"a b"`, `""`, `"1abc"`) throw `ArgumentException`.
- `Sql.Lit("O'Brien")` stores the text unescaped, and the generator quotes it. `Sql.Lit((string)null!)` throws; use `Sql.Null`.
- `Sql.Lit('Y')` is the one-character string `'Y'`, and `Sql.Lit('\'')` prints `''''`. `Sql.Lit(decimal)` keeps its scale: `Sql.Lit(1.10m)`
  prints `1.10`. `Sql.Lit(float)` and the other numbers are formatted with the invariant culture.
- An alias is optional by overload, not by a `null` argument: `From("emp")` and `From("emp", "e")` are the two forms, and every
  alias overload throws `ArgumentNullException` for a null alias. The same holds for `Join`, `LeftJoin`, `RightJoin`, `FullJoin`,
  `CrossJoin`, `AddColumn`, `Using`, `Table`, `InsertInto`, `Update`, `DeleteFrom` and `MergeInto`.
- An unquoted reserved word (`level`, `date`, `except`, ...) is refused in the places Oracle rejects it: a `SET`, `INSERT`,
  `FOR UPDATE OF` or `MERGE` target, a CTE name, an alias, a bind name, and a `RETURNING` target. A `RETURNING` target may be a
  single `ROWID`, `SYSDATE`, `UID` or `USER`, or a qualified name ending in `ROWID` (`t.rowid`); other qualified names are refused.
  Quote the word (`"LEVEL"`) to use it.
- Names in expressions (`Sql.Col`, `Sql.Star`, `Sql.Func`, and the string names of `Select`, `OrderBy`, `GroupBy`, `AddColumn`,
  `PartitionBy`): a bare name may be a pseudo-column (`ROWID`, `ROWNUM`, `SYSDATE`, `UID`, `USER`, `LEVEL`), and any other unquoted
  reserved word is refused. A qualified name may not hold an unquoted reserved word, except `ROWID` as its last part. A star
  qualifier and a function name may not hold one at all.
- A table name given as a string (`From`, `Join`, `Sql.Table`, `InsertInto`, `Update`, `DeleteFrom`, `MergeInto`, `Using`) is
  checked for reserved words in every part. A `TableReference` node you pass in is used as given: `ToSql` checks that the SQL reads
  back as the tree, but it does not catch a reserved name inside the node, so `FROM level` built from a node prints and Oracle
  rejects it (ORA-00903). `ForUpdateOf(ColumnReference[])` is the one overload that checks the nodes it is given for reserved words.
- An alias can be an `Identifier` node instead of a string: `As(new Identifier { Value = "key_", Quoted = true })` prints `AS "key_"`.
  The quoting is `Identifier.Quoted`, and the same checks apply: an unquoted reserved word, an empty name or a null alias throws.
  A quoted value must read back as the same name, so a newline inside it throws at the call, and so does a NUL (Oracle rejects it,
  ORA-01740). CR and tab are accepted, and Oracle reads them.
- `Sql.Case()` builds a `CASE`. A `CaseBuilder` converts implicitly to `Expression` (it calls `End()`), so `Sql.Func("MAX", Sql.Case().When(c, v))`
  works. A builder with no `WHEN` throws at the conversion. Extension methods do not bind to a builder, so call `End()` before them.
- A bare unquoted `NULL`, `TRUE` or `FALSE` is a literal, so `Sql.Col("NULL")` throws. Use `Sql.Null` or `Sql.Lit(bool)`, or quote the
  name (`Sql.Col("\"NULL\"")`).
- `Sql.Lit(DateOnly)` prints a `DATE '2024-03-15'` literal. `Sql.Lit(DateTime)` prints a `TIMESTAMP '2024-03-15 14:30:00'`
  literal (a DATE literal cannot hold a time), with fractional seconds when the value has them; its `Kind` is ignored.
  `Sql.Lit(DateTimeOffset)` adds the offset: `TIMESTAMP '2024-03-15 14:30:00 +02:00'`. Comparing a `DATE` column with a
  `TIMESTAMP` literal makes Oracle convert the column, which can keep it from using an index on that column, so use
  `DateOnly` for `DATE` columns. To bind a date instead of writing it into the SQL, use `Sql.Bind`.
- Negative numbers are a unary minus over a literal, as the parser reads `-1`.
- `Sql.Func` refuses the names the parser reads as special forms (`CAST`, `TRIM`, `EXTRACT`, ...); use `Sql.Expr` for their
  syntax. It also refuses the unquoted pseudo-columns (`SYSDATE`, `ROWNUM`, `USER`, ...) for any argument count, since `SYSDATE()`
  is not valid Oracle. Use `Sql.Col("SYSDATE")` for them.

## Editing parsed SQL

Edits change the node you call them on, and return it.

- **In place.** A parsed statement is mutated. Spans, line and column numbers, and token indexes of the edited parts are stale
  afterwards. Do not use them with `SourceEditor` on an edited tree. Print the edited tree with `ToSql` (or
  `SqlScriptGenerator`), which regenerates the SQL and drops comments and original layout.
- **Keep the original.** If you still need the parsed tree, call `DeepClone<T>()` first and edit the copy:
  `var copy = parsed.DeepClone<SelectStatement>().AndWhere(...)`.
- **Do not reuse a node.** The builders insert nodes as they are passed in. Passing one expression to two places makes the
  tree share it, and an edit to one place changes both. Build a new node for each place, or clone it with `DeepClone<T>()`.
  A statement passed into its own tree (for example `q.Where(Sql.Col("x").In(q))`) is refused by `ToSql` and `Validate`
  with `InvalidOperationException`, since it has no finite printed form.
- **Set operations use the other query as given.** `Union`, `UnionAll`, `Intersect` and `Minus` do not copy the query on the
  right. If it has no `ORDER BY`, `OFFSET`, `FETCH`, `FOR UPDATE` or `WITH` when the call is made, its query block joins the set
  operation directly: later changes to that block (such as `Where`) show in the result, but later changes to its `ORDER BY`,
  `OFFSET`, `FETCH` or `WITH` do not. If it has one of those clauses, or is itself a set operation, the whole query is printed
  in parentheses, and later changes to it show.
- **Shape mismatch throws.** Clause methods on a `SELECT` act on its query block. On a `UNION`, a `VALUES` list or a
  parenthesized query, `Where`, `From`, `AddColumn` and the other query-block methods throw `InvalidOperationException` that
  names the body type. `OrderBy`, `Offset`, `FetchFirst` and `With` work on any body except a `VALUES` list. `ForUpdate` needs a
  query block.
- **`Where` replaces, `AndWhere` and `OrWhere` combine.** An existing `OR` condition is grouped:
  `a = 1 OR b = 2` with `AndWhere(c = 3)` becomes `(a = 1 OR b = 2) AND c = 3`.
- **A column is set once.** `Set` on a column the `UPDATE` already assigns replaces that value. `Columns` and
  `WhenMatchedUpdate` throw when a column is listed twice. Names compare by their folded last part, so `e.sal` and `sal` are
  one column. A column inside a row-value assignment `(a, b) = (...)`, or any `SET ROW`, makes `Set` throw.
- **`FOR UPDATE` and row limits.** `ForUpdate` throws when the statement has `OFFSET` or `FETCH`, and `Offset`, `FetchFirst`,
  `FetchFirstPercent` and `WithTies` throw when it has `FOR UPDATE`. In every case the statement is left unchanged. Oracle 19c rejects every such combination
  (ORA-02014). Oracle 23ai accepts the plain `FETCH FIRST n ROWS ONLY FOR UPDATE`, but Fluent still refuses it, for any target.
- **`FOR UPDATE` on a parenthesized query.** `(SELECT ...) FOR UPDATE` is allowed. The query inside the parentheses is checked
  like a plain one (no `DISTINCT`, `GROUP BY`, set operation, `OFFSET` or `FETCH`), and it cannot have an `ORDER BY` either;
  put the `ORDER BY` after the parentheses. `ToSql` and `Validate` check these rules again when the tree is printed, so a
  `DISTINCT`, `ORDER BY` or `FETCH` added to the inner query after `ForUpdate` is refused rather than printed.
- **A bare `*` is the whole select list.** `AddColumn` throws rather than print `SELECT *, x`, which Oracle 19c rejects
  (ORA-00923). Oracle 23.26 (26ai) accepts it; write `t.*, x` to have both.
- Fluent follows 19c wherever Oracle versions differ. These rules were checked by hand on Oracle XE 18 and 21, and the
  integration tests run each refused form on Oracle 23 Free.

## Printing and the target Oracle version

- `node.ToSql(options, target)` checks the node, prints it with `SqlScriptGenerator`, and checks the printed text. `Validate`
  does the same checks and returns the node.
- The check reparses the printed SQL with `ParseOptions { OracleVersion = target }`. Any diagnostic, including a version gate, is
  an `InvalidOperationException` that lists the messages. The reparsed tree must equal the node, or the call throws. The default
  target is Oracle 19c, so SQL printed without a target runs on 19c. Pass `OracleVersion.Oracle23` for SQL that needs 23ai, such
  as a `SELECT` without `FROM`, `TRUE` or `FALSE`, multi-row `VALUES`, or `FETCH APPROX`. For example,
  `Sql.Select(Sql.Lit(1)).ToSql()` throws (19c needs `FROM`), and `Sql.Select(Sql.Lit(1)).ToSql(target: OracleVersion.Oracle23)`
  returns `SELECT 1`. `Sql.InsertInto("t").Values(Sql.Lit(1)).Values(Sql.Lit(2)).ToSql()` also throws, because multi-row `VALUES`
  needs 23ai, and `Sql.Lit(true).ToSql()` throws on 19c.
- `Validate` and `ToSql` check completeness first: an `UPDATE` with no `Set`, a `MERGE` with no source, `ON` or clause, an
  `INSERT` with neither `VALUES` nor a query, an empty select list, and an `INSERT` column list whose count differs from its
  query's select list. A `MERGE` built with `Sql.MergeInto("t")` but never given a source throws.
- `Validate` and `ToSql` on a `SqlScript`, `Statement`, `Expression` or `TableReference` also check the reparse. A table reference
  is checked as the only item of `SELECT * FROM`, since no statement reads it alone. The check reparses that text and compares the
  tree, and checks the table name has at most two parts. Reserved words inside a node you pass in are not checked by name, as with
  `From(TableReference)`. `ToSql` returns the reference's own text, such as `(SELECT a FROM t) s`. For other nodes (a `WHERE` or `FROM` clause, a select item) `Validate` checks completeness only.
  `ToSql` passes them to `SqlScriptGenerator`, which throws `NotSupportedException` for a node it cannot print on its own. That
  exception is not caught.
- `SqlScriptGenerator.Generate` does not run these checks. On a half-built tree it prints `SET ` or `ON ` with nothing after
  them. Call `ToSql` for built SQL.
- The reparse checks what the parser checks for the target version, and nothing more. Fluent does not add its own checks on
  the content of expressions you pass in. For example, `Sql.Expr("t.x(+) = u.x")` in an ANSI `LEFT JOIN ... ON` is printed,
  and `ToSql` accepts it, although Oracle rejects an outer-join marker in an ANSI join.

### Paging on both targets

`OFFSET` and `FETCH` work on Oracle 19c and 23ai, with literals or bind variables:

```csharp
var page = Sql.Select("e.name").From("emp", "e").OrderBy("e.name").Offset(Sql.Bind("off")).FetchFirst(Sql.Bind("n"));
page.ToSql(target: OracleVersion.Oracle19); // SELECT e.name FROM emp e ORDER BY e.name OFFSET :off ROWS FETCH FIRST :n ROWS ONLY
page.ToSql(target: OracleVersion.Oracle23); // the same text
```

## Aggregate DISTINCT and window functions

`Distinct()` adds the `DISTINCT` keyword inside an aggregate. It takes one argument that is not `*`:

```csharp
Sql.Func("COUNT", Sql.Col("e.dept_id")).Distinct(); // COUNT(DISTINCT e.dept_id)
```

`Sql.Window()` starts a window specification, `PartitionBy` and `OrderBy` / `OrderByDesc` add to it, and `Over(window)`
attaches it to a call. `Over()` with no argument attaches `OVER ()`:

```csharp
var rank = Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("dept_id").OrderByDesc("sal"));
rank.ToSql(); // ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC)
Sql.Select("id").AddColumn(rank, "rn").From("emp").ToSql(); // SELECT id, ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal DESC) AS rn FROM emp
```

- A windowed call works as a select item, in `ORDER BY`, and inside arithmetic and `CASE` conditions.
- Oracle allows only `PARTITION BY` in the window of a `DISTINCT` call (ORA-30487). So `Distinct()` throws on a call whose
  window has `ORDER BY`, and `Over` throws when a `DISTINCT` call is given such a window. A window can change after it is
  attached, so `ToSql` and `Validate` also throw when a `DISTINCT` call's window has `ORDER BY`, however it got there.
- `Distinct()` refuses a call with no argument, more than one argument, `*`, or a `KEEP` clause (Oracle rejects `DISTINCT`
  with `KEEP`, ORA-30482, on 18 and 21). It does not check the function name. Oracle accepts `DISTINCT` in some aggregates
  only (it rejects `MEDIAN`, for example), and a user-defined aggregate may accept it, so Oracle reports a wrong name when
  the SQL runs.
- A window is used as given, not copied. `Over(window)` on two calls makes both calls share one window node, so a later
  `PartitionBy` or `OrderBy` on it shows in both. Build a separate window for each call, or clone one with `DeepClone`.
- `Over` does not check that the function is analytic, and that `ROW_NUMBER` and similar functions have an `ORDER BY`.
  Oracle rejects `ROW_NUMBER() OVER ()` (ORA-30485, on 18 and 21) and a window function in `WHERE` or `GROUP BY` (ORA-30483,
  on 21); Fluent prints both. A window belongs in the select list or in `ORDER BY`.
- Window frames (`ROWS` / `RANGE`) and named windows are not built. A named window refuses `PartitionBy` and `OrderBy`.

## Mixed select lists, locking, PERCENT and WITH TIES

`Sql.Select` takes expressions and aliased items in one call. A list of only expressions or only items works as before:

```csharp
var list = Sql.Select(Sql.Col("e.name"), Sql.Col("e.sal").Times(Sql.Lit(12)).As("annual")).From("emp", "e");
// SELECT e.name, e.sal * 12 AS annual FROM emp e
```

`FOR UPDATE` takes the options Oracle 19c accepts. Each one needs the clause to exist (`ForUpdate` or `ForUpdateOf` first),
and `NoWait`, `SkipLocked` and `Wait` replace each other:

```csharp
var locked = Sql.Select("e.sal").From("emp", "e").ForUpdateOf("e.sal").SkipLocked();
// SELECT e.sal FROM emp e FOR UPDATE OF e.sal SKIP LOCKED

var waiting = Sql.Select("e.sal").From("emp", "e").ForUpdate().Wait(5);
// SELECT e.sal FROM emp e FOR UPDATE WAIT 5
```

`FetchFirstPercent` prints `FETCH FIRST p PERCENT ROWS ONLY`, and `WithTies` adds `WITH TIES` to the existing `FETCH`:

```csharp
var top = Sql.Select("e.name").From("emp", "e").OrderByDesc("e.sal").FetchFirstPercent(10m).WithTies();
// SELECT e.name FROM emp e ORDER BY e.sal DESC FETCH FIRST 10 PERCENT ROWS WITH TIES
```

Ties exist only with an `ORDER BY`. Oracle accepts `WITH TIES` without one and raises no error, so Fluent allows it.
A percent above 100 is accepted, and Oracle returns every row.

`AndHaving`, `OrHaving` and `RemoveHaving` work like `AndWhere`, `OrWhere` and `RemoveWhere`: an existing `OR` condition is
grouped before `AND` is added. `HAVING` without `GROUP BY` is valid and treats the whole result as one group. Oracle does not
allow `FOR UPDATE` on such a query (ORA-01786), so `Having`, `AndHaving` and `OrHaving` throw when the statement has `FOR UPDATE`,
and `ForUpdate` and `ForUpdateOf` throw when the query block has a `HAVING` clause.

## Derived tables and removing ORDER BY

`AsDerivedTable` returns the table reference that `From(subquery, alias)` adds, as a `SubqueryTable`. It copies the query: this is
the one place a query passed in is copied, not used as given, so later edits to the original query do not show in the derived
table. It takes the alias as a string, which is trimmed of surrounding whitespace, or as an `Identifier`, which is not trimmed;
both get the same checks as `From(subquery, alias)`. A query with `FOR UPDATE` is refused, because Oracle rejects `FOR UPDATE` in
a `FROM` subquery (ORA-00907). A query with its own `WITH` clause is accepted, as `From(subquery, alias)` accepts it. `From(subquery,
alias)` refuses `FOR UPDATE` in the same way, and so does `ToSql` or `Validate` on any subquery table that has it. The result can
go to any `From` or join that takes a table reference:

```csharp
var derived = Sql.Select("id", "sal").From("emp").Where(Sql.Col("sal").Gt(Sql.Lit(150))).AsDerivedTable("s");
// (SELECT id, sal FROM emp WHERE sal > 150) s
var outer = Sql.Select("*").From(derived).ToSql();
// SELECT * FROM (SELECT id, sal FROM emp WHERE sal > 150) s
```

`RemoveOrderBy` removes the statement's `ORDER BY` and returns the statement. It removes only the outer `ORDER BY`: one inside a
parenthesized body belongs to the inner query and is kept. A statement with `OFFSET` or `FETCH` is refused with
`InvalidOperationException`, since removing the ordering would change which rows the row limit returns.

## Cycles and nested declarations are refused at the call

A builder that attaches a node you pass in to a statement refuses it when the node contains a cycle, or contains the statement
it is attached to. That covers conditions (`Where`, `AndWhere`, `OrWhere`, `Having`, and the `UPDATE`, `DELETE` and `MERGE`
conditions), row limits, `ORDER BY` and select items, `GROUP BY`, join tables and `ON` conditions, the other query of a set
operation, and the `INSERT`, `UPDATE`, `DELETE` and `MERGE` values, queries and sources. The refusal is an `InvalidOperationException`
whose message says the tree "contains itself", and the statement is not changed. The `Can*` predicates report the same message.

```csharp
var s = Sql.Select("a").From("t");
s.Where(Sql.Exists(s));   // throws: the tree contains itself
s.ToSql();                // SELECT a FROM t: the refused call changed nothing
```

A node may be shared between statements, as long as it does not lead back to the statement it is attached to. A plain set
operation shares the other query's body, so `t.Union(s)` followed by `s.Where(Sql.Exists(t))` is refused too, since `t` reaches
`s`.

A query with its own `WITH FUNCTION` or `WITH PROCEDURE` declaration is valid only as the top-level statement. Oracle rejects a
nested one with ORA-32034, so `AsDerivedTable`, `From(subquery, alias)`, `With`, `Sql.Exists`, `Sql.Subquery`, `In` and `NotIn`
with a query, set operations, and the query of an `INSERT` or `MERGE` refuse it. An `INSERT` or `MERGE` needs the `WITH_PLSQL`
hint for a declaration, which Fluent does not print. A plain common table expression is accepted everywhere.

## Using the builders without exceptions

A builder that throws leaves the statement unchanged, so an application can catch its exception and carry on with the same tree.
Some callers cannot take an exception at all, such as an editor that drops a column a template cannot take rather than failing the
request. For them the library has two sets of non-throwing forms, and the rules stay in the library:

- `Can*` predicates sit beside the methods they guard, with the same arguments and a trailing `out string? reason`. `CanAddColumn`,
  `CanAddColumns`, `CanLeftJoin` and `CanGroupBy` each return `false` exactly when the method would throw `InvalidOperationException`
  or `ArgumentException`, and `reason` is that exception's message. They never change the statement. `reason` is always the last
  parameter. The array forms take a plain array, such as `q.CanGroupBy([a, b], out var why)`.
- `CanAsDerivedTable` (both overloads), `CanFrom` (each of the four `From` overloads) and `CanWith` do the same for `AsDerivedTable`,
  `From` and `With`. They take the same arguments as their method and never copy the query: each check reads it as given.
- `TryToSql(out sql, out error, options, target)` and `TryValidate(out error, target)` return `false` exactly when `ToSql` or
  `Validate` would throw `InvalidOperationException`. On success `sql` is the text `ToSql` returns.

Null arguments still throw `ArgumentNullException`, from the predicates and the `Try` methods as from the methods, because a null is a
caller bug and not a property of the SQL.

```csharp
// A template the agency wrote. Add the requested columns, and drop the ones the template cannot take.
SelectStatement query = SqlParser.ParseSelect(template);
foreach (string column in requestedColumns)
{
    if (query.CanAddColumn(column, out string? reason)) query.AddColumn(column);
    else Log($"Dropped '{column}': {reason}");   // the statement is unchanged
}

if (query.TryToSql(out string? sql, out string? error)) Run(sql);
else Log(error);
```

`SelectItemExtensions.IsBareStar` and `MixesBareStar` report the bare-star rule the builders apply: an unqualified `*` beside other
select items. Oracle 19c to 23ai reject that shape. A qualified `t.*` is fine beside other items.

## Not covered in v1

- DDL, PL/SQL and SQL*Plus commands.
- Database links in table names (`hr.emp@remote`): `Sql.Table` throws.
- `MERGE ... RETURNING`: the parser rejects it, so there is no builder.
- Clauses the parser models but the builders do not: MODEL, MATCH_RECOGNIZE, PIVOT, flashback, sampling, hierarchical queries,
  error logging, hints. Build those nodes with object initializers and mix them with the fluent calls, since each is an ordinary
  node. The printed text is still checked by `ToSql`.
- Use `Sql.Expr` for these, which have no builder yet: window frames (`ROWS` / `RANGE BETWEEN ...`) and named windows,
  `WITHIN GROUP` (as in `LISTAGG`), `INSERT ALL`, row-value `SET (a, b) = (...)`, and `USING` / `NATURAL` joins.
- Comments and layout in edited trees. Edits regenerate through `SqlScriptGenerator`, which normalises them.

## Versioning

`OracleSqlParser.Fluent` and `SQLScriptDOM.Fluent` are twins and are released in lockstep: every release of one is a
release of both, with the same version number, even when one of them has no change. It follows
[Semantic Versioning](https://semver.org/) from 1.0. Its public
surface is listed in `PublicAPI.Shipped.txt`; removing or changing anything there needs a new major version. Minor versions
add members. A builder that starts refusing input it used to accept, because Oracle 19c or 23ai rejects the SQL it printed, is
treated as a bug fix and can ship in a minor or patch version; the CHANGELOG lists each one.

Printing without checks through the core `SqlScriptGenerator` is part of the core library's 1.x API and stays supported.
