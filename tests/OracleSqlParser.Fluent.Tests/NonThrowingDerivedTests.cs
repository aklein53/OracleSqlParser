using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// The non-throwing forms of the derived-table and WITH builders: <c>CanAsDerivedTable</c>, <c>CanFrom</c> and <c>CanWith</c>. Each
/// predicate must agree with the method it guards: it is false exactly when the method throws <see cref="InvalidOperationException"/>
/// or <see cref="ArgumentException"/>, its reason is that exception's message, and neither the statement nor the node argument (the
/// subquery, the query or the table reference) is changed. Null arguments still throw <see cref="ArgumentNullException"/>.
/// </summary>
public class NonThrowingDerivedTests
{
    /// <summary>The receiver, and the node argument that the guard reads (null when the overload takes none).</summary>
    private sealed record Fixture(SelectStatement Statement, SqlNode? Argument = null);

    private delegate bool Can(Fixture fixture, out string? reason);

    /// <summary>One row of an agreement matrix: a fresh fixture, the predicate, the method, and the outcome the row expects.</summary>
    private sealed record Case(string Label, Func<Fixture> Build, Can Can, Action<Fixture> Method, bool Ok);

    private static Case Accepted(string label, Func<Fixture> build, Can can, Action<Fixture> method) =>
        new(label, build, can, method, true);

    private static Case Refused(string label, Func<Fixture> build, Can can, Action<Fixture> method) =>
        new(label, build, can, method, false);

    private static void AssertAll(params Case[] cases)
    {
        foreach (var c in cases) AssertAgreement(c);
    }

    /// <summary>Runs the predicate on one fresh fixture and the method on another built the same way, and checks all the properties.</summary>
    private static void AssertAgreement(Case c)
    {
        var fixture = c.Build();
        var statementBefore = fixture.Statement.DeepClone<SelectStatement>();
        var argumentBefore = fixture.Argument?.DeepClone();

        bool ok = c.Can(fixture, out string? reason);

        Assert.True(SqlNodeComparer.StructurallyEqual(statementBefore, fixture.Statement), $"{c.Label}: the predicate changed the statement");
        if (fixture.Argument is not null)
            Assert.True(SqlNodeComparer.StructurallyEqual(argumentBefore!, fixture.Argument), $"{c.Label}: the predicate changed the argument");
        Assert.True(ok == c.Ok, $"{c.Label}: expected {c.Ok}, the predicate returned {ok} with reason '{reason}'");

        Exception? thrown = null;
        try
        {
            c.Method(c.Build());
        }
        catch (ArgumentNullException)
        {
            throw;
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.True(thrown is null or InvalidOperationException or ArgumentException,
            $"{c.Label}: the method threw {thrown?.GetType().Name}, which is not a refusal");
        Assert.True(ok == (thrown is null), $"{c.Label}: predicate {ok}, method threw {thrown?.GetType().Name ?? "nothing"}");
        Assert.Equal(thrown?.Message, reason);
    }

    private static Func<Fixture> F(Func<SelectStatement> statement, Func<SqlNode>? argument = null) =>
        () => new Fixture(statement(), argument?.Invoke());

    // ---- receivers: the statements the guards look at ----

    private static SelectStatement Plain() => Sql.Select("a").From("t");

    private static SelectStatement NoFrom() => Sql.Select("a");

    private static SelectStatement ForUpdated() => Sql.Select("a").From("t").ForUpdate();

    private static SelectStatement SetOperation() => Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));

    private static SelectStatement Parenthesized() => new() { Body = new ParenthesizedQuery { Query = Sql.Select("a").From("t") } };

    private static SelectStatement Values() => new() { Body = new ValuesQuery() };

    /// <summary>A query that already has a WITH clause.</summary>
    private static SelectStatement WithQuery() => Plain().With("c", Sql.Select("a").From("t"));

    /// <summary>A query with WITH and FOR UPDATE, so the FOR UPDATE refusal applies to a query that also has a WITH.</summary>
    private static SelectStatement WithAndForUpdate() => Plain().With("c", Sql.Select("a").From("t")).ForUpdate();

    /// <summary>A query with a WITH clause named <paramref name="name"/>, for the duplicate-name rows.</summary>
    private static SelectStatement ExistingCte(string name) => Plain().With(name, Sql.Select("a").From("t"));

    /// <summary>A VALUES body that already has a WITH clause named c, for the order of the VALUES and duplicate checks.</summary>
    private static SelectStatement ValuesWithCte() => new()
    {
        Body = new ValuesQuery(),
        With = new WithClause { Ctes = [new CommonTableExpression { Name = Sql.Id("c"), Query = Sql.Select("a").From("t") }] },
    };

    // ---- node arguments: queries that the guards read as given ----

    private static SelectStatement Subquery() => Sql.Select("a").From("t");

    /// <summary>A parsed template with an unnamed expression column.</summary>
    private static SelectStatement Unnamed() => SqlParser.ParseSelect("SELECT a + 1 FROM t");

    /// <summary>A parsed template with two columns of the same name.</summary>
    private static SelectStatement Duplicate() => SqlParser.ParseSelect("SELECT a, a FROM t");

    /// <summary>A parsed template with two columns that differ only in case, which Oracle folds to one name.</summary>
    private static SelectStatement DuplicateCaseFolded() => SqlParser.ParseSelect("SELECT a, A FROM t");

    // ---- names, aliases and table references ----

    private static Identifier Named(string text) => new() { Value = text.ToUpperInvariant(), Text = text };

    /// <summary>An unquoted name that Oracle folds to upper case, so it does not read back as the same name.</summary>
    private static Identifier UnreadableAlias() => new() { Value = "SuperID", Text = "SuperID" };

    private static Identifier ReservedAlias() => new() { Value = "LEVEL", Text = "level" };

    private static Identifier QuotedAlias(string text) => new() { Value = text, Quoted = true };

    private static NamedTable AliasedTable(Identifier alias) => new() { Name = [Named("u")], Alias = alias };

    private static NamedTable NamedPath(params string[] parts) => new() { Name = [.. parts.Select(Named)] };

    private static JoinTable JoinReference() => new()
    {
        Left = Sql.Table("u"),
        Kind = JoinKind.Inner,
        Right = Sql.Table("v"),
        On = Sql.Col("u.id").Eq(Sql.Col("v.id")),
    };

    // ---- CanAsDerivedTable(string alias) ----

    [Fact]
    public void CanAsDerivedTableNameAgreesWithTheMethod() => AssertAll(
        Accepted("query", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("unnamed column (parsed)", F(Unnamed), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("duplicate column names (parsed)", F(Duplicate), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("duplicate names differing in case (parsed)", F(DuplicateCaseFolded), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("set-operation body", F(SetOperation), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("VALUES body", F(Values), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("query with no FROM", F(NoFrom), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("quoted alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("\"Mixed\"", out r), f => f.Statement.AsDerivedTable("\"Mixed\"")),
        Refused("FOR UPDATE", F(ForUpdated), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Accepted("WITH (From accepts it too)", F(WithQuery), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")),
        Refused("alias with a space", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("a b", out r), f => f.Statement.AsDerivedTable("a b")),
        Refused("alias with a dot", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("a.b", out r), f => f.Statement.AsDerivedTable("a.b")),
        Refused("reserved-word alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("level", out r), f => f.Statement.AsDerivedTable("level")),
        Refused("empty alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("", out r), f => f.Statement.AsDerivedTable("")),
        Refused("FOR UPDATE and a reserved alias: FOR UPDATE reported first", F(ForUpdated), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("level", out r), f => f.Statement.AsDerivedTable("level")),
        Refused("WITH and a reserved alias: the alias is refused", F(WithQuery), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("level", out r), f => f.Statement.AsDerivedTable("level")),
        Refused("FOR UPDATE and WITH: FOR UPDATE reported first", F(WithAndForUpdate), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable("s", out r), f => f.Statement.AsDerivedTable("s")));

    // ---- CanAsDerivedTable(Identifier alias) ----

    [Fact]
    public void CanAsDerivedTableIdentifierAgreesWithTheMethod() => AssertAll(
        Accepted("query", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Accepted("unnamed column (parsed)", F(Unnamed), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Accepted("duplicate column names (parsed)", F(Duplicate), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Accepted("set-operation body", F(SetOperation), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Accepted("quoted alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(QuotedAlias("Mixed"), out r), f => f.Statement.AsDerivedTable(QuotedAlias("Mixed"))),
        Refused("FOR UPDATE", F(ForUpdated), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Accepted("WITH (From accepts it too)", F(WithQuery), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))),
        Refused("alias that does not read back", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(UnreadableAlias(), out r), f => f.Statement.AsDerivedTable(UnreadableAlias())),
        Refused("reserved-word alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(ReservedAlias(), out r), f => f.Statement.AsDerivedTable(ReservedAlias())),
        Refused("empty quoted alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(QuotedAlias(""), out r), f => f.Statement.AsDerivedTable(QuotedAlias(""))),
        Refused("quoted alias with a double quote", F(Plain), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(QuotedAlias("a\"b"), out r), f => f.Statement.AsDerivedTable(QuotedAlias("a\"b"))),
        Refused("FOR UPDATE and a reserved alias: FOR UPDATE reported first", F(ForUpdated), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(ReservedAlias(), out r), f => f.Statement.AsDerivedTable(ReservedAlias())),
        Refused("WITH and an unreadable alias: the alias is refused", F(WithQuery), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(UnreadableAlias(), out r), f => f.Statement.AsDerivedTable(UnreadableAlias())),
        Refused("FOR UPDATE and WITH: FOR UPDATE reported first", F(WithAndForUpdate), (Fixture f, out string? r) => f.Statement.CanAsDerivedTable(Named("s"), out r), f => f.Statement.AsDerivedTable(Named("s"))));

    // ---- CanFrom(string table) ----

    [Fact]
    public void CanFromNameAgreesWithTheMethod() => AssertAll(
        Accepted("table added to a FROM", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("u", out r), f => f.Statement.From("u")),
        Accepted("table on a query with no FROM", F(NoFrom), (Fixture f, out string? r) => f.Statement.CanFrom("hr.emp", out r), f => f.Statement.From("hr.emp")),
        Accepted("quoted table name", F(NoFrom), (Fixture f, out string? r) => f.Statement.CanFrom("\"Emp\"", out r), f => f.Statement.From("\"Emp\"")),
        Accepted("FOR UPDATE", F(ForUpdated), (Fixture f, out string? r) => f.Statement.CanFrom("u", out r), f => f.Statement.From("u")),
        Refused("three-part name", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("a.b.c", out r), f => f.Statement.From("a.b.c")),
        Refused("reserved-word name", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("level", out r), f => f.Statement.From("level")),
        Refused("name that is not a plain name", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("a b", out r), f => f.Statement.From("a b")),
        Refused("empty name", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("", out r), f => f.Statement.From("")),
        Refused("set-operation body", F(SetOperation), (Fixture f, out string? r) => f.Statement.CanFrom("u", out r), f => f.Statement.From("u")),
        Refused("parenthesized body", F(Parenthesized), (Fixture f, out string? r) => f.Statement.CanFrom("u", out r), f => f.Statement.From("u")),
        Refused("VALUES body", F(Values), (Fixture f, out string? r) => f.Statement.CanFrom("u", out r), f => f.Statement.From("u")),
        Refused("three-part name on a VALUES body: name reported first", F(Values), (Fixture f, out string? r) => f.Statement.CanFrom("a.b.c", out r), f => f.Statement.From("a.b.c")));

    // ---- CanFrom(string table, string alias) ----

    [Fact]
    public void CanFromNameWithAliasAgreesWithTheMethod() => AssertAll(
        Accepted("aliased table", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("u", "x", out r), f => f.Statement.From("u", "x")),
        Accepted("aliased table on a query with no FROM", F(NoFrom), (Fixture f, out string? r) => f.Statement.CanFrom("hr.emp", "e", out r), f => f.Statement.From("hr.emp", "e")),
        Refused("reserved-word alias", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("u", "level", out r), f => f.Statement.From("u", "level")),
        Refused("alias with a space", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("u", "a b", out r), f => f.Statement.From("u", "a b")),
        Refused("three-part name", F(Plain), (Fixture f, out string? r) => f.Statement.CanFrom("a.b.c", "x", out r), f => f.Statement.From("a.b.c", "x")),
        Refused("set-operation body", F(SetOperation), (Fixture f, out string? r) => f.Statement.CanFrom("u", "x", out r), f => f.Statement.From("u", "x")),
        Refused("VALUES body", F(Values), (Fixture f, out string? r) => f.Statement.CanFrom("u", "x", out r), f => f.Statement.From("u", "x")),
        Refused("three-part name and reserved alias on a VALUES body: name reported first", F(Values), (Fixture f, out string? r) => f.Statement.CanFrom("a.b.c", "level", out r), f => f.Statement.From("a.b.c", "level")));

    // ---- CanFrom(TableReference table) ----

    [Fact]
    public void CanFromTableReferenceAgreesWithTheMethod() => AssertAll(
        Accepted("table reference", F(Plain, () => Sql.Table("u")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Accepted("aliased table reference", F(Plain, () => AliasedTable(Named("x"))), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Accepted("join reference, parenthesized on the way in", F(NoFrom, () => JoinReference()), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("alias that does not read back", F(Plain, () => AliasedTable(UnreadableAlias())), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("reserved-word alias", F(Plain, () => AliasedTable(ReservedAlias())), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("three-part name", F(Plain, () => NamedPath("a", "b", "c")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("no name parts", F(Plain, () => NamedPath()), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("set-operation body", F(SetOperation, () => Sql.Table("u")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("parenthesized body", F(Parenthesized, () => Sql.Table("u")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("VALUES body", F(Values, () => Sql.Table("u")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)),
        Refused("three-part name on a VALUES body: name reported first", F(Values, () => NamedPath("a", "b", "c")), (Fixture f, out string? r) => f.Statement.CanFrom((TableReference)f.Argument!, out r), f => f.Statement.From((TableReference)f.Argument!)));

    // ---- CanFrom(SelectStatement subquery, string alias) ----

    [Fact]
    public void CanFromSubqueryAgreesWithTheMethod() => AssertAll(
        Accepted("subquery", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Accepted("unnamed column (parsed)", F(Plain, Unnamed), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Accepted("duplicate column names (parsed)", F(Plain, Duplicate), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Accepted("WITH in the subquery (AsDerivedTable accepts it too)", F(Plain, () => WithQuery()), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Accepted("set-operation subquery", F(Plain, SetOperation), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Accepted("receiver with a FROM already (appends)", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("FOR UPDATE in the subquery", F(Plain, ForUpdated), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("reserved-word alias", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "level", out r), f => f.Statement.From((SelectStatement)f.Argument!, "level")),
        Refused("alias with a space", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "a b", out r), f => f.Statement.From((SelectStatement)f.Argument!, "a b")),
        Refused("empty alias", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "", out r), f => f.Statement.From((SelectStatement)f.Argument!, "")),
        Refused("set-operation body", F(SetOperation, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("parenthesized body", F(Parenthesized, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("VALUES body", F(Values, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("FOR UPDATE subquery and a reserved alias: FOR UPDATE reported first", F(Plain, ForUpdated), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "level", out r), f => f.Statement.From((SelectStatement)f.Argument!, "level")),
        Refused("FOR UPDATE subquery on a VALUES body: FOR UPDATE reported first", F(Values, ForUpdated), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "s", out r), f => f.Statement.From((SelectStatement)f.Argument!, "s")),
        Refused("reserved alias on a VALUES body: alias reported before the body", F(Values, Subquery), (Fixture f, out string? r) => f.Statement.CanFrom((SelectStatement)f.Argument!, "level", out r), f => f.Statement.From((SelectStatement)f.Argument!, "level")));

    // ---- CanWith(string name, SelectStatement query) ----

    [Fact]
    public void CanWithAgreesWithTheMethod() => AssertAll(
        Accepted("common table expression", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("unnamed column in the query (parsed)", F(Plain, Unnamed), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("duplicate column names in the query (parsed)", F(Plain, Duplicate), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("FOR UPDATE in the query (WITH does not refuse it)", F(Plain, ForUpdated), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("WITH in the query", F(Plain, WithQuery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("set-operation query", F(Plain, SetOperation), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("set-operation receiver", F(SetOperation, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Accepted("quoted lower-case name is not a duplicate of C", F(() => ExistingCte("C"), Subquery), (Fixture f, out string? r) => f.Statement.CanWith("\"c\"", (SelectStatement)f.Argument!, out r), f => f.Statement.With("\"c\"", (SelectStatement)f.Argument!)),
        Refused("duplicate name", F(() => ExistingCte("c"), Subquery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Refused("duplicate that differs in case, unquoted", F(() => ExistingCte("c"), Subquery), (Fixture f, out string? r) => f.Statement.CanWith("C", (SelectStatement)f.Argument!, out r), f => f.Statement.With("C", (SelectStatement)f.Argument!)),
        Refused("quoted name that folds to the same value", F(() => ExistingCte("c"), Subquery), (Fixture f, out string? r) => f.Statement.CanWith("\"C\"", (SelectStatement)f.Argument!, out r), f => f.Statement.With("\"C\"", (SelectStatement)f.Argument!)),
        Refused("name with a dot", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("a.b", (SelectStatement)f.Argument!, out r), f => f.Statement.With("a.b", (SelectStatement)f.Argument!)),
        Refused("reserved-word name", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("level", (SelectStatement)f.Argument!, out r), f => f.Statement.With("level", (SelectStatement)f.Argument!)),
        Refused("name with a space", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("a b", (SelectStatement)f.Argument!, out r), f => f.Statement.With("a b", (SelectStatement)f.Argument!)),
        Refused("empty name", F(Plain, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("", (SelectStatement)f.Argument!, out r), f => f.Statement.With("", (SelectStatement)f.Argument!)),
        Refused("VALUES body", F(Values, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)),
        Refused("bad name on a VALUES body: name reported first", F(Values, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("a b", (SelectStatement)f.Argument!, out r), f => f.Statement.With("a b", (SelectStatement)f.Argument!)),
        Refused("duplicate name on a VALUES body: VALUES reported first", F(ValuesWithCte, Subquery), (Fixture f, out string? r) => f.Statement.CanWith("c", (SelectStatement)f.Argument!, out r), f => f.Statement.With("c", (SelectStatement)f.Argument!)));

    // ---- null arguments still throw ArgumentNullException ----

    [Fact]
    public void NullArgumentsStillThrowArgumentNullException()
    {
        SelectStatement nullStatement = null!;
        var q = Plain();
        var sub = Subquery();

        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanAsDerivedTable("s", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanAsDerivedTable((string)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanAsDerivedTable(Named("s"), out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanAsDerivedTable((Identifier)null!, out _); });

        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanFrom("u", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom((string)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanFrom("u", "x", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom((string)null!, "x", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom("u", (string)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanFrom(Sql.Table("u"), out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom((TableReference)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanFrom(sub, "s", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom((SelectStatement)null!, "s", out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanFrom(sub, (string)null!, out _); });

        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanWith("c", sub, out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanWith((string)null!, sub, out _); });
        Assert.Throws<ArgumentNullException>(() => { q.CanWith("c", (SelectStatement)null!, out _); });
    }
}

/// <summary>
/// Cycles through the guarded builders: <c>AsDerivedTable</c> and <c>From(subquery, alias)</c>, and their predicates. A tree
/// that contains itself, or a query attached inside its own tree, is refused with <see cref="InvalidOperationException"/>, and the
/// predicate reports the same message. Every call runs under a timeout, so a regression fails instead of hanging the suite.
/// </summary>
public class CycleGuardTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private static Identifier Named(string text) => new() { Value = text.ToUpperInvariant(), Text = text };

    /// <summary>The value a call returned, or the exception it threw (the value is default when it threw).</summary>
    private sealed record Outcome<T>(T Value, Exception? Thrown);

    /// <summary>Runs the call on a worker and fails the test if it has not returned within the limit.</summary>
    private static Outcome<T> Within<T>(Func<T> call, string label)
    {
        Outcome<T>? outcome = null;
        var task = Task.Run(() =>
        {
            try
            {
                outcome = new Outcome<T>(call(), null);
            }
            catch (Exception ex)
            {
                outcome = new Outcome<T>(default!, ex);
            }
        });
        Assert.True(task.Wait(Limit), $"{label}: did not return within {Limit.TotalSeconds} seconds; the call loops on the cycle.");
        return outcome!;
    }

    /// <summary>
    /// Sets a WHERE condition on the node directly. The builders refuse a condition that contains the statement, so a cycle can only be
    /// made by a property set on the node, which is what these tests need to build the cycle they check.
    /// </summary>
    private static void SetWhere(SelectStatement statement, Expression condition) =>
        ((QuerySpecification)statement.Body).Where = new WhereClause { Condition = condition };

    /// <summary>A statement with <c>WHERE EXISTS (itself)</c>, so it contains itself.</summary>
    private static SelectStatement SelfWhere()
    {
        var s = Sql.Select("a").From("t");
        SetWhere(s, Sql.Exists(s));
        return s;
    }

    /// <summary>Two statements that contain each other: <c>a</c> holds <c>b</c>, which holds <c>a</c>.</summary>
    private static (SelectStatement A, SelectStatement B) MutualPair()
    {
        var a = Sql.Select("a").From("t");
        var b = Sql.Select("b").From("u");
        SetWhere(b, Sql.Exists(a));
        SetWhere(a, Sql.Exists(b));
        return (a, b);
    }

    /// <summary>An acyclic statement, and a query that contains it. Attaching the query to the statement would make a cycle.</summary>
    private static (SelectStatement Receiver, SelectStatement Outer) ContainingQuery()
    {
        var receiver = Sql.Select("a").From("t");
        var outer = Sql.Select("b").From("u");
        outer.Where(Sql.Exists(receiver));
        return (receiver, outer);
    }

    /// <summary>
    /// Asserts that the predicate refuses with a message that says the tree contains itself, and that the method throws
    /// <see cref="InvalidOperationException"/> with that same message. Both calls run under the timeout.
    /// </summary>
    private static void AssertRefused(string label, Func<(bool Ok, string? Reason)> can, Action method)
    {
        var predicate = Within(can, $"{label} (predicate)");
        Assert.Null(predicate.Thrown);
        Assert.False(predicate.Value.Ok, $"{label}: the predicate accepted a cycle");
        Assert.Contains("contains itself", predicate.Value.Reason!);

        var call = Within(() => { method(); return true; }, $"{label} (method)");
        var ex = Assert.IsType<InvalidOperationException>(call.Thrown);
        Assert.Equal(ex.Message, predicate.Value.Reason);
    }

    [Fact]
    public void AsDerivedTableRefusesAStatementThatContainsItself()
    {
        var s = SelfWhere();
        AssertRefused("AsDerivedTable(string)", () => { bool ok = s.CanAsDerivedTable("x", out var r); return (ok, r); }, () => s.AsDerivedTable("x"));
        AssertRefused("AsDerivedTable(Identifier)", () => { bool ok = s.CanAsDerivedTable(Named("x"), out var r); return (ok, r); }, () => s.AsDerivedTable(Named("x")));
    }

    [Fact]
    public void AsDerivedTableRefusesAMemberOfAMutualPair()
    {
        var (a, _) = MutualPair();
        AssertRefused("a.AsDerivedTable(string)", () => { bool ok = a.CanAsDerivedTable("x", out var r); return (ok, r); }, () => a.AsDerivedTable("x"));
        AssertRefused("a.AsDerivedTable(Identifier)", () => { bool ok = a.CanAsDerivedTable(Named("x"), out var r); return (ok, r); }, () => a.AsDerivedTable(Named("x")));
    }

    [Fact]
    public void FromSubqueryRefusesTheStatementItself()
    {
        var s = Sql.Select("a").From("t");
        AssertRefused("s.From(s, x)", () => { bool ok = s.CanFrom(s, "x", out var r); return (ok, r); }, () => s.From(s, "x"));
    }

    [Fact]
    public void FromSubqueryRefusesASelfContainingStatement()
    {
        var s = SelfWhere();
        AssertRefused("s.From(s, x) on a self-containing s", () => { bool ok = s.CanFrom(s, "x", out var r); return (ok, r); }, () => s.From(s, "x"));
    }

    [Fact]
    public void FromSubqueryRefusesAMutualPair()
    {
        var (a, b) = MutualPair();
        AssertRefused("a.From(b, x)", () => { bool ok = a.CanFrom(b, "x", out var r); return (ok, r); }, () => a.From(b, "x"));
        AssertRefused("b.From(a, x)", () => { bool ok = b.CanFrom(a, "x", out var r); return (ok, r); }, () => b.From(a, "x"));
    }

    [Fact]
    public void FromSubqueryRefusesAQueryThatContainsTheReceiver()
    {
        var (receiver, outer) = ContainingQuery();
        AssertRefused("receiver.From(outer, x)", () => { bool ok = receiver.CanFrom(outer, "x", out var r); return (ok, r); }, () => receiver.From(outer, "x"));
    }

    [Fact]
    public void WithRefusesTheStatementItself()
    {
        var s = Sql.Select("a").From("t");
        AssertRefused("s.With(c, s)", () => { bool ok = s.CanWith("c", s, out var r); return (ok, r); }, () => s.With("c", s));
    }

    [Fact]
    public void WithRefusesASelfContainingStatement()
    {
        var s = SelfWhere();
        AssertRefused("s.With(c, s) on a self-containing s", () => { bool ok = s.CanWith("c", s, out var r); return (ok, r); }, () => s.With("c", s));
    }

    [Fact]
    public void WithRefusesAMutualPair()
    {
        var (a, b) = MutualPair();
        AssertRefused("a.With(c, b)", () => { bool ok = a.CanWith("c", b, out var r); return (ok, r); }, () => a.With("c", b));
        AssertRefused("b.With(c, a)", () => { bool ok = b.CanWith("c", a, out var r); return (ok, r); }, () => b.With("c", a));
    }

    [Fact]
    public void WithRefusesAQueryThatContainsTheReceiver()
    {
        var (receiver, outer) = ContainingQuery();
        AssertRefused("receiver.With(c, outer)", () => { bool ok = receiver.CanWith("c", outer, out var r); return (ok, r); }, () => receiver.With("c", outer));
    }

    [Fact]
    public void FromTableReferenceRefusesASubqueryThatContainsTheReceiver()
    {
        var s = SelfWhere();
        TableReference table = new SubqueryTable { Query = s, Alias = Named("x") };
        AssertRefused("s.From(table of s)", () => { bool ok = s.CanFrom(table, out var r); return (ok, r); }, () => s.From(table));
    }

    [Fact]
    public void FromTableReferenceRefusesAMutualPairMember()
    {
        var (a, b) = MutualPair();
        TableReference table = new SubqueryTable { Query = b, Alias = Named("x") };
        AssertRefused("a.From(table of b)", () => { bool ok = a.CanFrom(table, out var r); return (ok, r); }, () => a.From(table));
    }

    [Fact]
    public void FromTableReferenceRefusesAQueryContainingTheReceiver()
    {
        var (receiver, outer) = ContainingQuery();
        TableReference table = new SubqueryTable { Query = outer, Alias = Named("x") };
        AssertRefused("receiver.From(table of outer)", () => { bool ok = receiver.CanFrom(table, out var r); return (ok, r); }, () => receiver.From(table));
    }

    [Fact]
    public void FromTableReferenceRefusesAJoinThatContainsTheReceiver()
    {
        var receiver = Sql.Select("a").From("t");
        TableReference table = new JoinTable
        {
            Left = Sql.Table("u"),
            Kind = JoinKind.Inner,
            Right = new SubqueryTable { Query = receiver, Alias = Named("x") },
            On = Sql.Lit(1).Eq(Sql.Lit(1)),
        };
        AssertRefused("receiver.From(join containing receiver)", () => { bool ok = receiver.CanFrom(table, out var r); return (ok, r); }, () => receiver.From(table));
    }

    [Fact]
    public void FromTableReferenceAcceptsAnAcyclicSubquery()
    {
        var s = Sql.Select("a").From("t");
        TableReference table = new SubqueryTable { Query = Sql.Select("x").From("u"), Alias = Named("x") };
        var check = Within(() => { bool ok = s.CanFrom(table, out var r); return (ok, r); }, "acyclic table reference");
        Assert.Null(check.Thrown);
        Assert.True(check.Value.ok, check.Value.r);
    }

    [Fact]
    public void LeftJoinRefusesATableThatContainsTheReceiver()
    {
        var s = SelfWhere();
        TableReference table = new SubqueryTable { Query = s, Alias = Named("x") };
        var on = Sql.Lit(1).Eq(Sql.Lit(1));
        AssertRefused("s.LeftJoin(table of s)", () => { bool ok = s.CanLeftJoin(table, on, out var r); return (ok, r); }, () => s.LeftJoin(table, on));
    }

    [Fact]
    public void LeftJoinRefusesAJoinThatContainsTheReceiver()
    {
        var (receiver, outer) = ContainingQuery();
        TableReference table = new JoinTable
        {
            Left = Sql.Table("u"),
            Kind = JoinKind.Inner,
            Right = new SubqueryTable { Query = outer, Alias = Named("x") },
            On = Sql.Lit(1).Eq(Sql.Lit(1)),
        };
        var on = Sql.Lit(1).Eq(Sql.Lit(1));
        AssertRefused("receiver.LeftJoin(join containing outer)", () => { bool ok = receiver.CanLeftJoin(table, on, out var r); return (ok, r); }, () => receiver.LeftJoin(table, on));
    }

    [Fact]
    public void LeftJoinRefusesAMemberOfAMutualPair()
    {
        var (a, b) = MutualPair();
        TableReference table = new SubqueryTable { Query = b, Alias = Named("x") };
        var on = Sql.Lit(1).Eq(Sql.Lit(1));
        AssertRefused("a.LeftJoin(table of b)", () => { bool ok = a.CanLeftJoin(table, on, out var r); return (ok, r); }, () => a.LeftJoin(table, on));
    }

    [Fact]
    public void CrossJoinRefusesATableThatContainsTheReceiver()
    {
        var s = SelfWhere();
        TableReference table = new SubqueryTable { Query = s, Alias = Named("x") };
        // CrossJoin has no Can* predicate, so the method alone is checked, under the same timeout.
        var call = Within(() => { s.CrossJoin(table); return true; }, "s.CrossJoin(table of s)");
        var ex = Assert.IsType<InvalidOperationException>(call.Thrown);
        Assert.Contains("contains itself", ex.Message);
    }

    [Fact]
    public void AcyclicSharedNodesAreNotRefused()
    {
        var one = Sql.Lit(1);
        var sub = Sql.Select("x").From("u").Where(one.Eq(one));
        var s = Sql.Select("a").From("t");
        var check = Within(() =>
        {
            bool fromOk = s.CanFrom(sub, "x", out var fromReason);
            bool withOk = s.CanWith("c", sub, out var withReason);
            bool derivedOk = sub.CanAsDerivedTable("y", out var derivedReason);
            return (fromOk, fromReason, withOk, withReason, derivedOk, derivedReason);
        }, "shared nodes");
        Assert.Null(check.Thrown);
        Assert.True(check.Value.fromOk && check.Value.withOk && check.Value.derivedOk,
            $"refused: {check.Value.fromReason} / {check.Value.withReason} / {check.Value.derivedReason}");
    }

    [Fact]
    public void PrintersRefuseCyclesWithoutHanging()
    {
        // A statement that contains itself, a mutual pair, and a cycle made by setting its WHERE clause directly (the builder refuses it).
        var self = SelfWhere();
        var (a, _) = MutualPair();
        var viaTable = Sql.Select("a").From("t");
        SetWhere(viaTable, Sql.Exists(viaTable));

        foreach (var (label, node) in new (string, SqlNode)[] { ("self-containing", self), ("mutual pair", a), ("via Where(Exists)", viaTable) })
        {
            var toSql = Within(() => node.ToSql(), $"{label}: ToSql");
            Assert.IsType<InvalidOperationException>(toSql.Thrown);

            var validate = Within(() => { node.Validate(); return true; }, $"{label}: Validate");
            Assert.IsType<InvalidOperationException>(validate.Thrown);

            var tryToSql = Within(() => { bool ok = node.TryToSql(out _, out var error); return (ok, error); }, $"{label}: TryToSql");
            Assert.Null(tryToSql.Thrown);
            Assert.False(tryToSql.Value.ok);
            Assert.Contains("contains itself", tryToSql.Value.error!);

            var tryValidate = Within(() => { bool ok = node.TryValidate(out var error); return (ok, error); }, $"{label}: TryValidate");
            Assert.Null(tryValidate.Thrown);
            Assert.False(tryValidate.Value.ok);
            Assert.Contains("contains itself", tryValidate.Value.error!);
        }
    }
}
