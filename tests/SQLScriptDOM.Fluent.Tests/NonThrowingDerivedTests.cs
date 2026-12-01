using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The Can* predicates for derived tables, FROM and WITH. Each predicate is checked against the method it guards: the same arguments, given to the
/// method on fresh copies, must give the same outcome, and the predicate must change neither the statement nor the query argument.
/// </summary>
public class NonThrowingDerivedTests
{
    /// <summary>A predicate with the arguments of one case filled in. The query argument is unused by overloads that take none.</summary>
    private delegate bool Can(SelectStatement statement, SelectStatement query, out string? reason);

    /// <summary>A method with the arguments of one case filled in.</summary>
    private delegate void Call(SelectStatement statement, SelectStatement query);

    /// <summary>
    /// One agreement case. <see cref="Build"/> makes a fresh receiver, <see cref="Query"/> a fresh query argument, and <see cref="Method"/> and
    /// <see cref="Predicate"/> each call their member with the same arguments. <see cref="Refusal"/> is the text the refusal must contain, or null
    /// when the call succeeds.
    /// </summary>
    private sealed record Case(string Name, Func<SelectStatement> Build, Func<SelectStatement> Query, Call Method, Can Predicate, string? Refusal);

    // ---- statements the cases build on ----

    private static SelectStatement Plain() => Sql.Select("a").From("t");

    private static SelectStatement NoFrom() => Sql.Select("a");

    private static SelectStatement SetOperation() => (SelectStatement)RoundTrip.ParseStatement("SELECT a FROM t UNION SELECT b FROM u");

    private static SelectStatement Parenthesized() => (SelectStatement)RoundTrip.ParseStatement("(SELECT a FROM t)");

    private static SelectStatement WithC() => Sql.Select("a").From("t").With("c", Sql.Select("x").From("u"));

    private static SelectStatement Sub() => Sql.Select("b").From("u");

    private static SelectStatement Parse(string sql) => (SelectStatement)RoundTrip.ParseStatement(sql);

    private static Identifier Raw(string? value, QuoteType quote = QuoteType.NotQuoted) => new() { Value = value!, QuoteType = quote };

    // ---- case factories: one per overload, so the method and the predicate get the same arguments ----

    private static Case AsDerivedName(string name, Func<SelectStatement> build, string alias, string? refusal) =>
        new(name, build, Sub, (s, _) => s.AsDerivedTable(alias), (SelectStatement s, SelectStatement _, out string? r) => s.CanAsDerivedTable(alias, out r), refusal);

    private static Case AsDerivedIdentifier(string name, Func<SelectStatement> build, Func<Identifier> alias, string? refusal) =>
        new(name, build, Sub, (s, _) => s.AsDerivedTable(alias()), (SelectStatement s, SelectStatement _, out string? r) => s.CanAsDerivedTable(alias(), out r), refusal);

    private static Case FromName(string name, Func<SelectStatement> build, string table, string? refusal) =>
        new(name, build, Sub, (s, _) => s.From(table), (SelectStatement s, SelectStatement _, out string? r) => s.CanFrom(table, out r), refusal);

    private static Case FromAliased(string name, Func<SelectStatement> build, string table, string alias, string? refusal) =>
        new(name, build, Sub, (s, _) => s.From(table, alias), (SelectStatement s, SelectStatement _, out string? r) => s.CanFrom(table, alias, out r), refusal);

    private static Case FromTable(string name, Func<SelectStatement> build, Func<TableReference> table, string? refusal) =>
        new(name, build, Sub, (s, _) => s.From(table()), (SelectStatement s, SelectStatement _, out string? r) => s.CanFrom(table(), out r), refusal);

    private static Case FromQuery(string name, Func<SelectStatement> build, Func<SelectStatement> query, string alias, string? refusal) =>
        new(name, build, query, (s, q) => s.From(q, alias), (SelectStatement s, SelectStatement q, out string? r) => s.CanFrom(q, alias, out r), refusal);

    private static Case WithQuery(string name, Func<SelectStatement> build, string cteName, Func<SelectStatement> query, string? refusal) =>
        new(name, build, query, (s, q) => s.With(cteName, q), (SelectStatement s, SelectStatement q, out string? r) => s.CanWith(cteName, q, out r), refusal);

    // ---- the agreement harness ----

    private static Exception? Thrown(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Checks one case: the predicate is false exactly when the method throws a non-null-argument exception, the reason is that exception's
    /// message, and neither the statement nor the query changes when the predicate runs. A method that throws must leave its statement unchanged.
    /// </summary>
    private static void AssertAgrees(Case c)
    {
        var statement = c.Build();
        var printedBefore = RoundTrip.Print(statement);
        var statementCopy = statement.DeepClone();
        var query = c.Query();
        var queryCopy = query.DeepClone();
        var predicate = c.Predicate(statement, query, out var reason);
        Assert.True(printedBefore == RoundTrip.Print(statement), $"{c.Name}: the predicate changed the statement");
        Assert.True(FragmentComparer.StructurallyEqual(statement, statementCopy), $"{c.Name}: the predicate changed the statement's tree");
        Assert.True(FragmentComparer.StructurallyEqual(query, queryCopy), $"{c.Name}: the predicate changed the query");

        var target = c.Build();
        var printedTarget = RoundTrip.Print(target);
        var thrown = Thrown(() => c.Method(target, c.Query()));
        if (thrown is not null)
        {
            Assert.True(
                thrown is InvalidOperationException || (thrown is ArgumentException && thrown is not ArgumentNullException),
                $"{c.Name}: the method threw {thrown.GetType().Name}, which is not a refusal: {thrown.Message}");
            Assert.True(printedTarget == RoundTrip.Print(target), $"{c.Name}: the method threw but changed the statement");
            Assert.Equal(thrown.Message, reason);
        }

        Assert.Equal(thrown is null, predicate);
        if (predicate) Assert.Null(reason);
        if (c.Refusal is null) Assert.Null(thrown);
        else Assert.NotNull(thrown);
        if (c.Refusal is not null) Assert.Contains(c.Refusal, reason ?? "");
    }

    private static void AssertAll(IEnumerable<Case> cases)
    {
        foreach (var c in cases) AssertAgrees(c);
    }

    // ---- CanAsDerivedTable ----

    private static IEnumerable<Case> AsDerivedNameCases() =>
    [
        AsDerivedName("valid alias", Plain, "d", null),
        AsDerivedName("quoted reserved alias", Plain, "[select]", null),
        AsDerivedName("unquoted reserved alias", Plain, "select", "is not a valid name"),
        AsDerivedName("two-part alias", Plain, "a.b", "has 2 parts"),
        AsDerivedName("empty alias", Plain, "", "A name is required."),
        AsDerivedName("set operation body is accepted", SetOperation, "d", null),
        AsDerivedName("parenthesized body is accepted", Parenthesized, "d", null),
        AsDerivedName("unnamed column", () => Parse("SELECT a + 1 FROM t"), "d", "Msg 8155"),
        AsDerivedName("duplicate column", () => Parse("SELECT a, a FROM t"), "d", "Msg 8156"),
        AsDerivedName("duplicate column, other case", () => Parse("SELECT a, A FROM t"), "d", "Msg 8156"),
        AsDerivedName("quoted column duplicates an unquoted one", () => Parse("SELECT c, [c] FROM t"), "d", "Msg 8156"),
        AsDerivedName("ORDER BY without TOP", () => Parse("SELECT a FROM t ORDER BY a"), "d", "Msg 1033"),
        AsDerivedName("ORDER BY with TOP is accepted", () => Parse("SELECT TOP 1 a FROM t ORDER BY a"), "d", null),
        AsDerivedName("ORDER BY with OFFSET is accepted", () => Parse("SELECT a FROM t ORDER BY a OFFSET 0 ROWS"), "d", null),
        AsDerivedName("WITH inside the query", () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "d", "its own WITH clause"),
        AsDerivedName("unnamed column in the first branch of a set operation", () => Parse("SELECT a + 1 FROM t UNION SELECT a FROM u"), "d", "Msg 8155"),
        AsDerivedName("only the first branch names the columns", () => Parse("SELECT a FROM t UNION SELECT 1"), "d", null),
        AsDerivedName("a star adds no name", () => Parse("SELECT *, a FROM t"), "d", null),
        // Two refusals at once: the alias is read before the body is checked, so the alias's message is the one reported.
        AsDerivedName("reserved alias on a WITH body", WithC, "select", "is not a valid name"),
    ];

    private static IEnumerable<Case> AsDerivedIdentifierCases() =>
    [
        AsDerivedIdentifier("valid identifier", Plain, () => Sql.Id("d"), null),
        AsDerivedIdentifier("unquoted reserved identifier", Plain, () => Raw("select"), "'select'"),
        AsDerivedIdentifier("quoted reserved identifier", Plain, () => Raw("select", QuoteType.SquareBracket), null),
        AsDerivedIdentifier("bracket inside a quoted identifier", Plain, () => Raw("a]b", QuoteType.SquareBracket), null),
        AsDerivedIdentifier("unquoted name with a dot is two parts", Plain, () => Raw("a.b"), "has 2 parts"),
        AsDerivedIdentifier("empty part", Plain, () => Raw(""), "A name part cannot be empty."),
        AsDerivedIdentifier("null value", Plain, () => Raw(null), "A name part has no value."),
        AsDerivedIdentifier("set operation body is accepted", SetOperation, () => Sql.Id("d"), null),
        AsDerivedIdentifier("unnamed column", () => Parse("SELECT a + 1 FROM t"), () => Sql.Id("d"), "Msg 8155"),
        AsDerivedIdentifier("duplicate column", () => Parse("SELECT a, A FROM t"), () => Sql.Id("d"), "Msg 8156"),
        AsDerivedIdentifier("ORDER BY without TOP", () => Parse("SELECT a FROM t ORDER BY a"), () => Sql.Id("d"), "Msg 1033"),
        AsDerivedIdentifier("WITH inside the query", () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), () => Sql.Id("d"), "its own WITH clause"),
        AsDerivedIdentifier("reserved identifier on a WITH body", WithC, () => Raw("select"), "'select'"),
    ];

    [Fact]
    public void CanAsDerivedTableWithNameAgreesWithAsDerivedTable() => AssertAll(AsDerivedNameCases());

    [Fact]
    public void CanAsDerivedTableWithIdentifierAgreesWithAsDerivedTable() => AssertAll(AsDerivedIdentifierCases());

    // ---- CanFrom ----

    private static IEnumerable<Case> FromNameCases() =>
    [
        FromName("valid table", Plain, "dbo.U", null),
        FromName("statement without FROM", NoFrom, "dbo.U", null),
        FromName("statement that already has FROM is accepted", Plain, "dbo.U", null),
        FromName("five-part name", Plain, "a.b.c.d.e", "has 5 parts"),
        FromName("unquoted reserved part", Plain, "dbo.from", "is not a valid name"),
        FromName("quoted reserved part", Plain, "dbo.[from]", null),
        FromName("name with a comment", Plain, "a--b", "comment"),
        FromName("set operation body", SetOperation, "dbo.U", "requires a query specification"),
        FromName("parenthesized body", Parenthesized, "dbo.U", "requires a query specification"),
        // Two refusals at once: the name is read before the body is checked.
        FromName("bad name on a set operation", SetOperation, "a.b.c.d.e", "has 5 parts"),
    ];

    private static IEnumerable<Case> FromAliasedCases() =>
    [
        FromAliased("valid alias", Plain, "dbo.U", "u", null),
        FromAliased("unquoted reserved alias", Plain, "dbo.U", "from", "is not a valid name"),
        FromAliased("quoted reserved alias", Plain, "dbo.U", "[from]", null),
        FromAliased("empty alias", Plain, "dbo.U", "", "A name is required."),
        FromAliased("two-part alias", Plain, "dbo.U", "a.b", "has 2 parts"),
        FromAliased("five-part table name", Plain, "a.b.c.d.e", "u", "has 5 parts"),
        FromAliased("set operation body", SetOperation, "dbo.U", "u", "requires a query specification"),
        // Two refusals at once: the alias is read before the body is checked.
        FromAliased("reserved alias on a set operation", SetOperation, "dbo.U", "from", "is not a valid name"),
    ];

    private static IEnumerable<Case> FromTableCases() =>
    [
        FromTable("valid table reference", Plain, () => Sql.Table("dbo.U", "u"), null),
        FromTable("statement without FROM", NoFrom, () => Sql.Table("dbo.U"), null),
        FromTable("set operation body", SetOperation, () => Sql.Table("dbo.U"), "requires a query specification"),
    ];

    private static IEnumerable<Case> FromQueryCases() =>
    [
        FromQuery("valid subquery", Plain, Sub, "s", null),
        FromQuery("subquery that is a set operation", Plain, () => Parse("SELECT a FROM t UNION SELECT b FROM u"), "s", null),
        FromQuery("subquery with a parenthesized body", Plain, () => Parse("(SELECT a FROM t)"), "s", null),
        FromQuery("subquery with ORDER BY and no TOP", Plain, () => Parse("SELECT a FROM u ORDER BY a"), "s", "Msg 1033"),
        FromQuery("subquery with ORDER BY and TOP", Plain, () => Parse("SELECT TOP 1 a FROM u ORDER BY a"), "s", null),
        FromQuery("subquery with its own WITH", Plain, () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "s", "its own WITH clause"),
        FromQuery("subquery with an unnamed column", Plain, () => Parse("SELECT a + 1 FROM u"), "s", "Msg 8155"),
        FromQuery("subquery with a duplicate column", Plain, () => Parse("SELECT a, A FROM u"), "s", "Msg 8156"),
        FromQuery("subquery with a quoted duplicate", Plain, () => Parse("SELECT c, [c] FROM u"), "s", "Msg 8156"),
        FromQuery("reserved alias", Plain, Sub, "select", "is not a valid name"),
        FromQuery("two-part alias", Plain, Sub, "a.b", "has 2 parts"),
        FromQuery("empty alias", Plain, Sub, "", "A name is required."),
        FromQuery("quoted alias", Plain, Sub, "[s]", null),
        FromQuery("quoted alias on an unnamed subquery", Plain, () => Parse("SELECT a + 1 FROM u"), "[s]", "Msg 8155"),
        FromQuery("set operation body", SetOperation, Sub, "s", "requires a query specification"),
        // Two refusals at once: the subquery's refusal comes before the body's, so a set operation with an unnamed subquery reports the subquery.
        FromQuery("unnamed subquery on a set operation", SetOperation, () => Parse("SELECT a + 1 FROM u"), "s", "Msg 8155"),
        FromQuery("WITH subquery on a set operation", SetOperation, () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "s", "its own WITH clause"),
    ];

    [Fact]
    public void CanFromWithNameAgreesWithFrom() => AssertAll(FromNameCases());

    [Fact]
    public void CanFromWithAliasAgreesWithFrom() => AssertAll(FromAliasedCases());

    [Fact]
    public void CanFromWithTableReferenceAgreesWithFrom() => AssertAll(FromTableCases());

    [Fact]
    public void CanFromWithSubqueryAgreesWithFrom() => AssertAll(FromQueryCases());

    // ---- CanWith ----

    private static IEnumerable<Case> WithCases() =>
    [
        WithQuery("valid name", Plain, "c", Sub, null),
        WithQuery("quoted reserved name", Plain, "[select]", Sub, null),
        WithQuery("unquoted reserved name", Plain, "select", Sub, "is not a valid name"),
        WithQuery("two-part name", Plain, "a.b", Sub, "has 2 parts"),
        WithQuery("empty name", Plain, "", Sub, "A name is required."),
        WithQuery("duplicate CTE name", WithC, "c", Sub, "Msg 239"),
        WithQuery("duplicate CTE name, other case", WithC, "C", Sub, "Msg 239"),
        WithQuery("different CTE name", WithC, "d", Sub, null),
        WithQuery("set operation receiver is accepted", SetOperation, "c", Sub, null),
        WithQuery("query with its own WITH", Plain, "c", () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "its own WITH clause"),
        WithQuery("query with ORDER BY and no TOP", Plain, "c", () => Parse("SELECT a FROM u ORDER BY a"), "Msg 1033"),
        WithQuery("query with ORDER BY and TOP", Plain, "c", () => Parse("SELECT TOP 1 a FROM u ORDER BY a"), null),
        WithQuery("query with an unnamed column", Plain, "c", () => Parse("SELECT a + 1 FROM u"), "Msg 8155"),
        WithQuery("query with a duplicate column", Plain, "c", () => Parse("SELECT a, a FROM u"), "Msg 8156"),
        WithQuery("query that is a set operation", Plain, "c", () => Parse("SELECT a FROM t UNION SELECT b FROM u"), null),
        // Two refusals at once: the name is read first, and the duplicate name is reported before the query's column rules.
        WithQuery("bad name with a WITH query", Plain, "a.b", () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "has 2 parts"),
        WithQuery("duplicate name before an unnamed column", WithC, "c", () => Parse("SELECT a + 1 FROM u"), "Msg 239"),
        WithQuery("query WITH before a duplicate name", WithC, "c", () => Parse("WITH x AS (SELECT a FROM t) SELECT a FROM x"), "its own WITH clause"),
    ];

    [Fact]
    public void CanWithAgreesWithWith() => AssertAll(WithCases());

    // ---- null arguments throw ArgumentNullException, as the method does ----

    private static void AssertNullArgument(string paramName, Action predicate, Action method)
    {
        Assert.Equal(paramName, Assert.Throws<ArgumentNullException>(predicate).ParamName);
        Assert.Equal(paramName, Assert.Throws<ArgumentNullException>(method).ParamName);
    }

    [Fact]
    public void NullArgumentsOfTheDerivedTableAndWithPredicatesAreReportedByTheirParameter()
    {
        SelectStatement none = null!;
        Identifier noIdentifier = null!;
        TableReference noTable = null!;
        SelectStatement noQuery = null!;

        AssertNullArgument("statement", () => none.CanAsDerivedTable("d", out _), () => none.AsDerivedTable("d"));
        AssertNullArgument("alias", () => Plain().CanAsDerivedTable((string)null!, out _), () => Plain().AsDerivedTable((string)null!));
        AssertNullArgument("statement", () => none.CanAsDerivedTable(Sql.Id("d"), out _), () => none.AsDerivedTable(Sql.Id("d")));
        AssertNullArgument("alias", () => Plain().CanAsDerivedTable(noIdentifier, out _), () => Plain().AsDerivedTable(noIdentifier));

        AssertNullArgument("statement", () => none.CanFrom("t", out _), () => none.From("t"));
        AssertNullArgument("table", () => Plain().CanFrom((string)null!, out _), () => Plain().From((string)null!));
        AssertNullArgument("statement", () => none.CanFrom("t", "u", out _), () => none.From("t", "u"));
        AssertNullArgument("table", () => Plain().CanFrom((string)null!, "u", out _), () => Plain().From((string)null!, "u"));
        AssertNullArgument("alias", () => Plain().CanFrom("t", (string)null!, out _), () => Plain().From("t", (string)null!));
        AssertNullArgument("statement", () => none.CanFrom(noTable, out _), () => none.From(noTable));
        AssertNullArgument("table", () => Plain().CanFrom(noTable, out _), () => Plain().From(noTable));
        AssertNullArgument("statement", () => none.CanFrom(Sub(), "s", out _), () => none.From(Sub(), "s"));
        AssertNullArgument("subquery", () => Plain().CanFrom(noQuery, "s", out _), () => Plain().From(noQuery, "s"));
        AssertNullArgument("alias", () => Plain().CanFrom(Sub(), (string)null!, out _), () => Plain().From(Sub(), (string)null!));

        AssertNullArgument("statement", () => none.CanWith("c", Sub(), out _), () => none.With("c", Sub()));
        AssertNullArgument("name", () => Plain().CanWith((string)null!, Sub(), out _), () => Plain().With((string)null!, Sub()));
        AssertNullArgument("query", () => Plain().CanWith("c", noQuery, out _), () => Plain().With("c", noQuery));
    }

    [Fact]
    public void CanFromSubqueryReportsTheSubqueryRefusalForAQuotedAlias()
    {
        // A quoted alias is valid, so only the subquery's unnamed column refuses. The reason is the method's message.
        var statement = Plain();
        Assert.False(statement.CanFrom(Parse("SELECT a + 1 FROM u"), "[s]", out var reason));
        Assert.Equal(
            Assert.Throws<InvalidOperationException>(() => Plain().From(Parse("SELECT a + 1 FROM u"), "[s]")).Message,
            reason);
    }
}
