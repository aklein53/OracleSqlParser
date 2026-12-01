# Non-throwing forms for the Fluent builders (both twins)

Approved: option A (user, 2026-11-30). Out parameters, not tuples (my call, user undecided: tuples lose `[NotNullWhen]` flow
analysis and cannot gain a field without a break).

## Why

A consumer edits agency-authored SELECT statements and cannot let an edit throw: a template that cannot be edited safely
must lose the spliced-in column, not fail the request. Today it pre-checks each rule itself (re-deriving the library's
rules) or does not call the method, and it prints with the unchecked generator because `ToSql` throws. Goal: the library
decides, the rules live in one place, and the round-trip guarantee is reachable without exceptions.

## API (identical shape in OracleSqlParser.Fluent and SQLScriptDOM.Fluent)

Oracle types shown; the T-SQL twin uses `TSqlFragment`, `SqlVersion` (default `Sql150`), `ScalarExpression` for values,
`BooleanExpression` for join conditions, and its own `SelectStatement`/`TableReference`/`Identifier`.

1. Printing (in the class that holds `ToSql`/`Validate`):
   - `bool TryToSql(this SqlNode node, [NotNullWhen(true)] out string? sql, [NotNullWhen(false)] out string? error, SqlScriptGeneratorOptions? options = null, OracleVersion? target = OracleVersion.Oracle19)`
   - `bool TryValidate(this SqlNode node, [NotNullWhen(false)] out string? error, OracleVersion? target = OracleVersion.Oracle19)`
   - Returns false exactly when `ToSql`/`Validate` with the same arguments would throw `InvalidOperationException`; `error` is
     that exception's message. A null `node` still throws `ArgumentNullException` (a caller bug, not a property of the SQL).
     Any other exception type is not caught.
2. Guard predicates, one beside each overload of the guarded methods, same parameters plus a trailing
   `[NotNullWhen(false)] out string? reason`, in the class that holds the method:
   - `CanAddColumn` (each `AddColumn` overload), `CanAddColumns` (`AddColumns`), `CanLeftJoin` (each `LeftJoin` overload),
     `CanGroupBy` (each `GroupBy` overload).
   - Returns false exactly when the method with the same arguments would throw `InvalidOperationException` or an
     `ArgumentException` that is not an `ArgumentNullException`; `reason` is that exception's message. Never changes the
     statement or any argument. Null arguments throw `ArgumentNullException` as the method does.
   - Single source of truth: refactor each guard into a private check that returns the exception it would throw (or null)
     without mutating; the method throws it, the predicate reports it. No rule is written twice.
3. Bare star, public, in a new `public static class SelectItemExtensions`:
   - `bool IsBareStar(this SelectItem item)`: an unqualified `*` (Oracle `StarSelectItem { Qualifier.Count: 0 }`; T-SQL
     `SelectStarExpression` with no qualifier).
   - `bool MixesBareStar(this IReadOnlyList<SelectItem> items)`: more than one item and one is a bare star. In Oracle this is
     a refusal (19c-23ai reject it); in T-SQL it is information only (SQL Server accepts `SELECT *, x`) and the docs say so.
   - The internal helpers delegate to these.
4. README: a section "Using the builders without exceptions": a builder that throws leaves the tree unchanged, so catching
   is safe; the `Can*` predicates; `TryToSql`/`TryValidate`; an example of dropping a column a template cannot take.

## Constraints

- Additive only. Shipped API (Oracle `PublicAPI.Shipped.txt`) unchanged; new lines in `PublicAPI.Unshipped.txt`.
- Behaviour of every existing member unchanged: same exceptions, same messages, same results. Existing tests unchanged.
- Both twins expose the same member names and parameter order.

## Round 2: derived tables and WITH (consumer feedback on 1.0.0-rc.3)

The consumer's templates sometimes select an unnamed column, so the T-SQL `AsDerivedTable`, `From(subquery, alias)` and `With`
refuse them (Msg 8155, 8156, 239), and with no predicate the consumer cannot call them. (Oracle accepts an unnamed column and does
not refuse it; the Oracle predicates exist for the twin shape and for the other refusals of those methods.) Add, in both twins, with the same rules as the first round (same parameters plus a trailing
`[NotNullWhen(false)] out string? reason`; false exactly when the method would throw `InvalidOperationException` or a
non-null `ArgumentException`; never mutates; one shared check per guard):

- `CanAsDerivedTable(this SelectStatement statement, string alias, out string? reason)` and the `Identifier alias` overload.
- `CanFrom`, one beside each of the four `From` overloads: `(string table)`, `(string table, string alias)`,
  `(TableReference table)`, `(SelectStatement subquery, string alias)`.
- `CanWith(this SelectStatement statement, string name, SelectStatement query, out string? reason)`.

These ship in both libraries at the same version (lockstep).

### Decided: Oracle does not refuse duplicate derived-table columns (user, 2026-11-30)

Live Oracle 21.3 and 23.26 raise ORA-00918 only when the outer query reads a duplicated column of an inline view or CTE (through
`*` or the name itself; names that differ only in case count as duplicates). Selecting other columns or `COUNT(*)` runs. The
Oracle library keeps accepting such derived tables and leaves ORA-00918 to the database, rather than refusing valid SQL or
resolving column names across query levels. SQL Server rejects the derived table itself (Msg 8156), so the T-SQL twin refuses it.

## Round 3: cycles

A statement placed inside itself (`s.Where(Sql.Exists(s))`, or Oracle `s.From(s, "x")`) makes `AsDerivedTable` overflow the stack
(T-SQL) or loop forever (Oracle), while `CanAsDerivedTable` says true. Both twins: every method that copies or walks a tree supplied
by the caller (`AsDerivedTable`, `From(subquery, alias)`, `With`, and in T-SQL `DeepClone`, `ToSql`, `Validate` and the Try forms)
first refuses a tree that contains a cycle, or that contains the receiver it is being attached to, with `InvalidOperationException`
("... contains itself ..."). The Can* predicates report it through the same shared check. Oracle's `ToSql` already refuses cycles
(Validation.CheckNoCycle); reuse that walk.
