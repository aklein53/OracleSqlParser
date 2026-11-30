# SQLScriptDOM.Fluent Milestone 1 (Foundation) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the project skeleton and the proven structural comparer and deep clone for ScriptDom trees that every later
SQLScriptDOM.Fluent builder relies on.

**Architecture:** A new library `src/SQLScriptDOM.Fluent` and test project `tests/SQLScriptDOM.Fluent.Tests` in this repo,
with no reference to any OracleSqlParser project. The comparer and clone are reflection-based over the public instance
properties of `TSqlFragment` subclasses. Per-type property lists are cached, and position and token properties are skipped.
They are proven against ScriptDom's own test-script corpus (parse, print, reparse, compare) and by a mutation test.

**Tech Stack:** C#, net8.0 and net10.0, Microsoft.SqlServer.TransactSql.ScriptDom 170.x, xUnit 2.9.3,
Microsoft.CodeAnalysis.PublicApiAnalyzers 4.14.0.

**Spec:** `docs/superpowers/specs/2026-11-30-tsql-fluent-design.md`, Foundation section.

## Global Constraints

- The package ID and root namespace are `SQLScriptDOM.Fluent`.
- The library has no reference to any `OracleSqlParser*` project.
- ScriptDom is a **minimum** version: `<PackageReference Include="Microsoft.SqlServer.TransactSql.ScriptDom" Version="170.x.y" />`.
  Use the latest stable 170.x on nuget.org and record it in the commit message. Do not use an exact `[...]` pin.
- Targets `net8.0;net10.0`. Nullable is enabled, `-warnaserror` is clean, and PublicAPI analyzers run with
  `PublicAPI.Shipped.txt` (just `#nullable enable`) and `PublicAPI.Unshipped.txt`.
- The comparer never skips a property just to make a script pass. The only skipped properties are the position and token
  properties listed in Task 2.
- Parsers are always created with `initialQuotedIdentifiers: true`, because BrM quotes aliases with double quotes.
- Agents work on branch `sqlscriptdom/m1-foundation`, make small commits ending
  `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`, and never push, tag or publish.
- Not in this milestone: builders, `ToSql`, packing, release workflow changes and integration tests.

## Review Focus

1. **A node shared by two parents** (BrM reuses one select expression in GROUP BY). Comparing and cloning such a tree must
   neither loop nor throw. The clone may duplicate the node. *(Task 3: `SharedNodeIsComparedAndCloned`.)*
2. **Null versus empty lists, and null child fragments** (for example `GroupByClause` null versus an empty clause). These are
   different trees, so they must compare unequal. *(Task 2: `NullClauseDiffersFromEmptyClause`.)*
3. **Identifier quoting.** `[a]`, `"a"` and `a` have different `QuoteType` values and must compare unequal. The same quoting
   with different case (`a` vs `A`) is also unequal, since values are compared ordinally. *(Task 2:
   `QuoteTypeAndCaseMatter`.)*
4. **A property type the comparer doesn't model**, such as a dictionary, an array of structs, or a non-fragment class. It must
   throw `NotSupportedException` naming the type and property, never silently skip. *(Task 2:
   `UnsupportedPropertyTypeThrows`, using a probe that walks every `TSqlFragment` subclass and asserts every property type is
   handled.)*
5. **A cloned parsed tree printed with the generator.** It has no `ScriptTokenStream`. It must print the same text as the
   original printed through the generator (not the original source text). *(Task 3: `ClonePrintsLikeOriginal`.)*

---

### Task 1: Project skeleton

**Files:**
- Create: `src/SQLScriptDOM.Fluent/SQLScriptDOM.Fluent.csproj`, `PublicAPI.Shipped.txt`, `PublicAPI.Unshipped.txt`
- Create: `tests/SQLScriptDOM.Fluent.Tests/SQLScriptDOM.Fluent.Tests.csproj`, `SmokeTests.cs`
- Modify: `OracleSqlParser.slnx` (add both under `/src/` and `/tests/`); `.github/workflows/build.yml` (add
  `dotnet test tests/SQLScriptDOM.Fluent.Tests --configuration Release --no-build` after the Fluent test line, around line 30)

**Interfaces:**
- Produces: the namespace `SQLScriptDOM.Fluent`; the test project referencing the library and xUnit.

Copy the property groups of `src/OracleSqlParser.Fluent/OracleSqlParser.Fluent.csproj`:
- package metadata, SourceLink, `IsAotCompatible`, the analyzers and `TreatWarningsAsErrors`;
- `<Version>0.1.0-preview.1</Version>`;
- the description "Fluent builders for Microsoft ScriptDom T-SQL syntax trees."

Copy the test csproj from `tests/OracleSqlParser.Fluent.Tests`, including its `CI=true` net8.0 handling.

- [ ] **Step 1:** Write `SmokeTests.ParsesAndPrints`. Parse `SELECT a FROM t` with `new TSql170Parser(true)`, assert there are
  no errors, and print with `new Sql170ScriptGenerator()`. The output equals `SELECT a\nFROM   t;` exactly as the generator
  prints it: run it once and paste the real output into the assertion.
- [ ] **Step 2:** Run `dotnet build OracleSqlParser.slnx -c Release -warnaserror --no-incremental`, then
  `dotnet test tests/SQLScriptDOM.Fluent.Tests -c Release -f net10.0`. Expect 0 warnings and 1 test passed.
- [ ] **Step 3:** Commit: "Add the SQLScriptDOM.Fluent project skeleton".

### Task 2: Structural comparer

**Files:**
- Create: `src/SQLScriptDOM.Fluent/FragmentComparer.cs`, `src/SQLScriptDOM.Fluent/FragmentShape.cs` (internal)
- Test: `tests/SQLScriptDOM.Fluent.Tests/FragmentComparerTests.cs`

**Interfaces:**
- Produces:
  - `public static class FragmentComparer`
    - `public static bool StructurallyEqual(TSqlFragment? a, TSqlFragment? b)`
    - `public static string? FirstDifference(TSqlFragment? a, TSqlFragment? b)`: null when equal. Otherwise a path such as
      `SelectStatement.QueryExpression.SelectElements[1].Expression.MultiPartIdentifier.Identifiers[0].Value: 'a' vs 'b'`.
  - `internal static class FragmentShape`
    - `internal static IReadOnlyList<PropertyInfo> Properties(Type fragmentType)`: cached, sorted by name, excluding
      `IgnoredProperties`.
    - `internal static readonly IReadOnlySet<string> IgnoredProperties` = `StartOffset`, `FragmentLength`, `StartLine`,
      `StartColumn`, `FirstTokenIndex`, `LastTokenIndex`, `ScriptTokenStream`. Add others only if they are position or token
      data; name each one in the report.

Comparison rules:
- Both null: equal. Exactly one null: unequal.
- The runtime types must be identical.
- A `TSqlFragment` property: recurse.
- An `IList<T>` of fragments: same count, then element by element.
- `string`: ordinal.
- Enums, `bool` and numeric types: `Equals`.
- Anything else: throw `NotSupportedException($"{type.Name}.{prop.Name} of type {propType}")`.

- [ ] **Step 1:** Write the tests. Each parses two scripts with `TSql170Parser(true)` and compares the first statements.
  - `SameTextIsEqual`: `SELECT a, b FROM t WHERE x = 1` twice. True.
  - `FormattingDoesNotMatter`: `select a from t` vs `SELECT   a\nFROM t`. True.
  - `DifferentColumnIsUnequal`: `SELECT a FROM t` vs `SELECT b FROM t`. False, and `FirstDifference` ends with `'a' vs 'b'`.
  - `QuoteTypeAndCaseMatter`: `[a]`, `"a"`, `a` and `A`. Every pair is unequal.
  - `NullClauseDiffersFromEmptyClause`: a parsed `SELECT a FROM t GROUP BY a`. Set `GroupByClause` to a new empty
    `GroupByClause` on one copy and to `null` on another. The two are unequal.
  - `UnsupportedPropertyTypeThrows`: for every concrete `TSqlFragment` subclass in the ScriptDom assembly, call
    `FragmentShape.Properties` and check every property type falls into a handled category. Report the counts of types and
    properties. Make internals visible to the test project.
- [ ] **Step 2:** Run `dotnet test tests/SQLScriptDOM.Fluent.Tests -c Release -f net10.0 --filter FragmentComparerTests`. Expect a
  compile failure (the comparer doesn't exist yet).
- [ ] **Step 3:** Implement `FragmentComparer` and `FragmentShape`.
- [ ] **Step 4:** Run the tests again. All pass.
- [ ] **Step 5:** Add the two public members to `PublicAPI.Unshipped.txt`, build with `-warnaserror`, and commit: "Add a
  structural comparer for ScriptDom fragments".

### Task 3: Deep clone

**Files:**
- Create: `src/SQLScriptDOM.Fluent/FragmentExtensions.cs`
- Test: `tests/SQLScriptDOM.Fluent.Tests/DeepCloneTests.cs`

**Interfaces:**
- Consumes: `FragmentShape.Properties`, `FragmentComparer.StructurallyEqual`.
- Produces: `public static class FragmentExtensions`, with
  `public static T DeepClone<T>(this T fragment) where T : TSqlFragment`. It throws `ArgumentNullException` for null. It
  creates a new instance of the runtime type through its public parameterless constructor and copies every non-ignored
  property:
  - Fragments are cloned recursively.
  - Lists are cleared, then filled with clones. ScriptDom list properties are get-only, so add to the existing list.
  - Values are copied.

- [ ] **Step 1:** Write the tests.
  - `CloneIsEqualAndIndependent`: parse a statement with a join, a `GROUP BY` and a `CASE`. The clone is `StructurallyEqual`.
    Changing an identifier in the clone leaves the original unchanged, and no fragment instance is shared (walk both trees).
  - `ClonePrintsLikeOriginal`: printing the clone and the original with `Sql170ScriptGenerator` gives the same string.
  - `SharedNodeIsComparedAndCloned`: build a tree where one `ScalarExpression` instance is both a select element's expression
    and a `GROUP BY` item. Comparing it with its parsed twin returns true, and cloning it doesn't throw.
- [ ] **Step 2:** Run the tests. Expect a compile failure.
- [ ] **Step 3:** Implement `DeepClone`.
- [ ] **Step 4:** Run the tests. All pass.
- [ ] **Step 5:** Update `PublicAPI.Unshipped.txt` and commit: "Add DeepClone for ScriptDom fragments".

### Task 4: Corpus proof and mutation test

**Files:**
- Create: `tests/SQLScriptDOM.Fluent.Tests/Corpus/`
  - The `.sql` test scripts from github.com/microsoft/SqlScriptDOM, at one pinned commit, taken from its `Test/SqlDom`
    test-scripts folder. Find the exact path in the repo.
  - `LICENSE` (MIT, copied from that repo).
  - `SOURCE.md` (the repo URL, commit SHA and date).
  - `CorpusExclusions.txt`: one line per excluded script, `<file name> | <reason>`.
- Modify: the test csproj, to copy `Corpus/**` to the output directory.
- Test: `tests/SQLScriptDOM.Fluent.Tests/CorpusRoundTripTests.cs`, `MutationTests.cs`

**Interfaces:**
- Consumes: `FragmentComparer`, `FragmentExtensions.DeepClone`.

Corpus rules:
- Parse each script with `TSql170Parser(true)`.
- A script that has parse errors under 170 is counted as "not parseable". It is neither a failure nor an exclusion. Many
  corpus scripts test old or erroneous syntax.
- For each parseable script and each generator option set, print with `Sql170ScriptGenerator(options)`, reparse with
  `TSql170Parser(true)` and compare the whole `TSqlScript`. The option sets are:
  - the defaults;
  - `IncludeSemicolons = false` (BrM's set);
  - `KeywordCasing = KeywordCasing.Lowercase`;
  - `AlignClauseBodies = false, NewLineBeforeFromClause = false`.
- A failure caused by the generator goes in `CorpusExclusions.txt` with a reason that says what the generator gets wrong.
  Diagnose each failure before excluding it: if the comparer is wrong, fix the comparer instead.

- [ ] **Step 1:** Vendor the corpus. Commit: "Vendor the SqlScriptDOM test-script corpus (MIT) for round-trip tests".
- [ ] **Step 2:** Write the corpus tests.
  - `EveryParseableScriptRoundTrips`: a theory over the scripts and option sets. Excluded scripts are skipped.
  - `ExclusionsStillFail`: each excluded script still fails to round-trip, so the list can't go stale. A script that now
    passes must be removed from the list.
  - `CorpusSummary`: write the counts to the test output: scripts, parseable, round-tripped, excluded, and distinct
    `TSqlFragment` types reached.
- [ ] **Step 3:** Run `dotnet test tests/SQLScriptDOM.Fluent.Tests -c Release -f net10.0 --filter CorpusRoundTripTests`. For each
  failure, diagnose it and either fix the comparer or add an exclusion with its reason. Repeat until everything is green.
- [ ] **Step 4:** Write `MutationTests.EveryReachedPropertyIsCompared`. For every parseable corpus tree (or a seeded sample of
  at least 300 trees, if the full run takes more than 60 s), walk every node and every non-ignored property. Apply one
  mutation to a `DeepClone` at that position:
  - `string`: append "x".
  - `bool`: negate.
  - Enum: the next defined value.
  - Numbers: +1.
  - A fragment: set it to null, or if it is already null, skip it.
  - A list: remove the last element if it isn't empty.

  `StructurallyEqual(original, mutated)` must be false. Report the number of mutations tried and the number of distinct
  (type, property) pairs covered. A pair the comparer misses fails the test with its path.
- [ ] **Step 5:** Run the mutation test, then the full test project and the solution build with `-warnaserror`. Expect all
  green.
- [ ] **Step 6:** Commit: "Prove the comparer on the ScriptDom corpus and with a mutation test".

## Definition of done

- The build has 0 warnings.
- All `SQLScriptDOM.Fluent.Tests` pass on net10.0.
- Every parseable corpus script round-trips under all 4 option sets, or is excluded with a diagnosed reason.
- The mutation test finds no blind spot.
- The report gives:
  - the counts: scripts, parseable, excluded, fragment types reached out of all types, and mutations;
  - the ScriptDom version used;
  - every extra ignored property;
  - every exclusion with its reason.
