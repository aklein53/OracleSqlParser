using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The Can* predicates, TryToSql and TryValidate, and the bare-star checks. Each predicate is checked against the method it guards: the same
/// arguments, given to the method on a fresh copy of the statement, must give the same outcome, and the statement must print the same before and
/// after the predicate call. A method that throws must leave its statement unchanged.
/// </summary>
public class NonThrowingTests
{
    private static readonly SqlScriptGeneratorOptions NoSemicolons = new() { IncludeSemicolons = false };

    /// <summary>A Can* predicate, with the arguments of one case already filled in.</summary>
    private delegate bool Can(SelectStatement statement, out string? reason);

    /// <summary>
    /// One agreement case. <see cref="Build"/> makes a fresh statement, <see cref="Act"/> calls the method and <see cref="Predicate"/> calls the
    /// predicate, each with the same arguments. <see cref="Refusal"/> is the text the refusal must contain, or null when the call succeeds.
    /// </summary>
    private sealed record Case(string Name, Func<SelectStatement> Build, Action<SelectStatement> Act, Can Predicate, string? Refusal);

    // ---- statements the cases build on ----

    private static SelectStatement Plain() => Sql.Select("a").From("t");

    private static SelectStatement Joined() => Sql.Select("a.x").From("dbo.Assets", "a");

    private static SelectStatement NoFrom() => Sql.Select("a");

    private static SelectStatement StarPlusColumn() => Sql.Select("*").From("t");

    private static SelectStatement SetOperation() => Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));

    private static SelectStatement Parenthesized() => (SelectStatement)RoundTrip.ParseStatement("(SELECT a FROM t)");

    private static BooleanExpression On() => Sql.Col("u.id").Eq(Sql.Col("a.id"));

    private static Identifier Raw(string value, QuoteType quote = QuoteType.NotQuoted) => new() { Value = value, QuoteType = quote };

    private static SelectElement FirstItem(SelectStatement statement) => ((QuerySpecification)statement.QueryExpression!).SelectElements[0];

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
    /// Checks one case: the predicate and the method agree, the reason is the method's message, the predicate does not change the statement, and a
    /// method that throws leaves its statement unchanged.
    /// </summary>
    private static void AssertAgrees(Case c)
    {
        var statement = c.Build();
        var printedBefore = RoundTrip.Print(statement);
        var copy = statement.DeepClone();
        var predicate = c.Predicate(statement, out var reason);
        Assert.True(printedBefore == RoundTrip.Print(statement), $"{c.Name}: the predicate changed the statement");
        Assert.True(FragmentComparer.StructurallyEqual(statement, copy), $"{c.Name}: the predicate changed the tree");

        var target = c.Build();
        var printedTarget = RoundTrip.Print(target);
        var thrown = Thrown(() => c.Act(target));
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

    // ---- CanAddColumn ----

    private static IEnumerable<Case> AddColumnCases() =>
    [
        new("valid column", Plain, s => s.AddColumn(Sql.Col("b.x")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), out r), null),
        new("set operation body", SetOperation, s => s.AddColumn(Sql.Col("b.x")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), out r), "requires a query specification"),
        new("parenthesized body", Parenthesized, s => s.AddColumn(Sql.Col("b.x")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), out r), "requires a query specification"),
        new("SELECT * plus a column", StarPlusColumn, s => s.AddColumn(Sql.Col("x")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("x"), out r), null),
    ];

    private static IEnumerable<Case> AddColumnAliasCases() =>
    [
        new("valid alias", Plain, s => s.AddColumn(Sql.Col("b.x"), "total"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "total", out r), null),
        new("unquoted reserved alias", Plain, s => s.AddColumn(Sql.Col("b.x"), "select"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "select", out r), "is not a valid name"),
        new("quoted reserved alias", Plain, s => s.AddColumn(Sql.Col("b.x"), "[select]"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "[select]", out r), null),
        new("two-part alias", Plain, s => s.AddColumn(Sql.Col("b.x"), "a.b"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "a.b", out r), "has 2 parts"),
        new("empty alias", Plain, s => s.AddColumn(Sql.Col("b.x"), ""), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "", out r), "A name is required."),
        new("set operation body", SetOperation, s => s.AddColumn(Sql.Col("b.x"), "total"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "total", out r), "requires a query specification"),
        // Two refusals at once: the alias is read before the body is checked, so the alias's message is the one reported.
        new("reserved alias on a set operation", SetOperation, s => s.AddColumn(Sql.Col("b.x"), "select"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), "select", out r), "is not a valid name"),
        new("SELECT * plus an alias", StarPlusColumn, s => s.AddColumn(Sql.Col("x"), "total"), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("x"), "total", out r), null),
    ];

    private static IEnumerable<Case> AddColumnIdentifierCases() =>
    [
        new("valid identifier", Plain, s => s.AddColumn(Sql.Col("b.x"), Sql.Id("total")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), Sql.Id("total"), out r), null),
        new("unquoted reserved identifier", Plain, s => s.AddColumn(Sql.Col("b.x"), Raw("select")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), Raw("select"), out r), "'select'"),
        new("quoted reserved identifier", Plain, s => s.AddColumn(Sql.Col("b.x"), Raw("select", QuoteType.SquareBracket)), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), Raw("select", QuoteType.SquareBracket), out r), null),
        new("set operation body", SetOperation, s => s.AddColumn(Sql.Col("b.x"), Sql.Id("total")), (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b.x"), Sql.Id("total"), out r), "requires a query specification"),
    ];

    private static IEnumerable<Case> AddColumnNameCases() =>
    [
        new("valid name", Plain, s => s.AddColumn("b.x"), (SelectStatement s, out string? r) => s.CanAddColumn("b.x", out r), null),
        new("star", Plain, s => s.AddColumn("*"), (SelectStatement s, out string? r) => s.CanAddColumn("*", out r), null),
        new("qualified star", Plain, s => s.AddColumn("t.*"), (SelectStatement s, out string? r) => s.CanAddColumn("t.*", out r), null),
        new("unquoted reserved name", Plain, s => s.AddColumn("select"), (SelectStatement s, out string? r) => s.CanAddColumn("select", out r), "is not a valid name"),
        new("five-part name", Plain, s => s.AddColumn("a.b.c.d.e"), (SelectStatement s, out string? r) => s.CanAddColumn("a.b.c.d.e", out r), "has 5 parts"),
        new("name with a comment", Plain, s => s.AddColumn("a--b"), (SelectStatement s, out string? r) => s.CanAddColumn("a--b", out r), "comment"),
        new("set operation body", SetOperation, s => s.AddColumn("b"), (SelectStatement s, out string? r) => s.CanAddColumn("b", out r), "requires a query specification"),
        new("SELECT * plus a column", StarPlusColumn, s => s.AddColumn("x"), (SelectStatement s, out string? r) => s.CanAddColumn("x", out r), null),
    ];

    [Fact]
    public void CanAddColumnAgreesWithAddColumn() => AssertAll(AddColumnCases());

    [Fact]
    public void CanAddColumnWithAliasAgreesWithAddColumn() => AssertAll(AddColumnAliasCases());

    [Fact]
    public void CanAddColumnWithIdentifierAgreesWithAddColumn() => AssertAll(AddColumnIdentifierCases());

    [Fact]
    public void CanAddColumnWithNameAgreesWithAddColumn() => AssertAll(AddColumnNameCases());

    // ---- CanAddColumns ----

    private static IEnumerable<Case> AddColumnsCases() =>
    [
        new("valid names", Plain, s => s.AddColumns("b", "c"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "b", "c" }, out r), null),
        new("empty list", Plain, s => s.AddColumns(), (SelectStatement s, out string? r) => s.CanAddColumns(Array.Empty<string>(), out r), null),
        new("reserved name in the list", Plain, s => s.AddColumns("b", "select"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "b", "select" }, out r), "is not a valid name"),
        new("first bad name is reported", Plain, s => s.AddColumns("bad name!", "select"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "bad name!", "select" }, out r), "bad name!"),
        new("set operation body", SetOperation, s => s.AddColumns("b"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "b" }, out r), "requires a query specification"),
        // Two refusals at once: every name is read before the body is checked, so the name's message is the one reported.
        new("bad name on a set operation", SetOperation, s => s.AddColumns("select"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "select" }, out r), "is not a valid name"),
        new("SELECT * plus columns", StarPlusColumn, s => s.AddColumns("x", "y"), (SelectStatement s, out string? r) => s.CanAddColumns(new[] { "x", "y" }, out r), null),
    ];

    [Fact]
    public void CanAddColumnsAgreesWithAddColumns() => AssertAll(AddColumnsCases());

    // ---- CanLeftJoin ----

    private static IEnumerable<Case> LeftJoinTableCases() =>
    [
        new("valid table reference", Joined, s => s.LeftJoin(Sql.Table("dbo.U", "u"), On()), (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("dbo.U", "u"), On(), out r), null),
        new("no FROM item", NoFrom, s => s.LeftJoin(Sql.Table("dbo.U"), On()), (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("dbo.U"), On(), out r), "needs a FROM item"),
        new("set operation body", SetOperation, s => s.LeftJoin(Sql.Table("dbo.U"), On()), (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("dbo.U"), On(), out r), "requires a query specification"),
        new("parenthesized body", Parenthesized, s => s.LeftJoin(Sql.Table("dbo.U"), On()), (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("dbo.U"), On(), out r), "requires a query specification"),
    ];

    private static IEnumerable<Case> LeftJoinNameCases() =>
    [
        new("valid name", Joined, s => s.LeftJoin("dbo.U", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", On(), out r), null),
        new("five-part table name", Joined, s => s.LeftJoin("a.b.c.d.e", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("a.b.c.d.e", On(), out r), "has 5 parts"),
        new("unquoted reserved table part", Joined, s => s.LeftJoin("dbo.from", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.from", On(), out r), "is not a valid name"),
        new("quoted reserved table part", Joined, s => s.LeftJoin("dbo.[from]", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.[from]", On(), out r), null),
        // Two refusals at once: the table name is read before the body is checked.
        new("bad table name on a set operation", SetOperation, s => s.LeftJoin("a.b.c.d.e", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("a.b.c.d.e", On(), out r), "has 5 parts"),
        new("no FROM item", NoFrom, s => s.LeftJoin("dbo.U", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", On(), out r), "needs a FROM item"),
        new("set operation body", SetOperation, s => s.LeftJoin("dbo.U", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", On(), out r), "requires a query specification"),
    ];

    private static IEnumerable<Case> LeftJoinAliasedCases() =>
    [
        new("valid alias", Joined, s => s.LeftJoin("dbo.U", "u", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "u", On(), out r), null),
        new("unquoted reserved alias", Joined, s => s.LeftJoin("dbo.U", "from", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "from", On(), out r), "is not a valid name"),
        new("quoted reserved alias", Joined, s => s.LeftJoin("dbo.U", "[from]", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "[from]", On(), out r), null),
        new("empty alias", Joined, s => s.LeftJoin("dbo.U", "", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "", On(), out r), "A name is required."),
        new("two-part alias", Joined, s => s.LeftJoin("dbo.U", "a.b", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "a.b", On(), out r), "has 2 parts"),
        new("no FROM item", NoFrom, s => s.LeftJoin("dbo.U", "u", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "u", On(), out r), "needs a FROM item"),
        new("set operation body", SetOperation, s => s.LeftJoin("dbo.U", "u", On()), (SelectStatement s, out string? r) => s.CanLeftJoin("dbo.U", "u", On(), out r), "requires a query specification"),
    ];

    [Fact]
    public void CanLeftJoinWithTableReferenceAgreesWithLeftJoin() => AssertAll(LeftJoinTableCases());

    [Fact]
    public void CanLeftJoinWithNameAgreesWithLeftJoin() => AssertAll(LeftJoinNameCases());

    [Fact]
    public void CanLeftJoinWithAliasAgreesWithLeftJoin() => AssertAll(LeftJoinAliasedCases());

    // ---- CanGroupBy ----

    private static IEnumerable<Case> GroupByNameCases() =>
    [
        new("valid column", Plain, s => s.GroupBy("a"), (SelectStatement s, out string? r) => s.CanGroupBy(new[] { "a" }, out r), null),
        new("unquoted reserved column", Plain, s => s.GroupBy("select"), (SelectStatement s, out string? r) => s.CanGroupBy(new[] { "select" }, out r), "is not a valid name"),
        new("name with a comment", Plain, s => s.GroupBy("a", "b--c"), (SelectStatement s, out string? r) => s.CanGroupBy(new[] { "a", "b--c" }, out r), "comment"),
        new("empty list", Plain, s => s.GroupBy(Array.Empty<string>()), (SelectStatement s, out string? r) => s.CanGroupBy(Array.Empty<string>(), out r), "GROUP BY needs at least one expression."),
        new("set operation body", SetOperation, s => s.GroupBy("a"), (SelectStatement s, out string? r) => s.CanGroupBy(new[] { "a" }, out r), "requires a query specification"),
        new("SELECT * plus a group column", StarPlusColumn, s => s.GroupBy("x"), (SelectStatement s, out string? r) => s.CanGroupBy(new[] { "x" }, out r), null),
    ];

    private static IEnumerable<Case> GroupByExpressionCases() =>
    [
        new("valid expression", Plain, s => s.GroupBy(Sql.Col("a")), (SelectStatement s, out string? r) => s.CanGroupBy(new ScalarExpression[] { Sql.Col("a") }, out r), null),
        new("empty list", Plain, s => s.GroupBy(Array.Empty<ScalarExpression>()), (SelectStatement s, out string? r) => s.CanGroupBy(Array.Empty<ScalarExpression>(), out r), "GROUP BY needs at least one expression."),
        new("set operation body", SetOperation, s => s.GroupBy(Sql.Col("a")), (SelectStatement s, out string? r) => s.CanGroupBy(new ScalarExpression[] { Sql.Col("a") }, out r), "requires a query specification"),
        new("SELECT * plus a group expression", StarPlusColumn, s => s.GroupBy(Sql.Col("x")), (SelectStatement s, out string? r) => s.CanGroupBy(new ScalarExpression[] { Sql.Col("x") }, out r), null),
    ];

    [Fact]
    public void CanGroupByWithNamesAgreesWithGroupBy() => AssertAll(GroupByNameCases());

    [Fact]
    public void CanGroupByWithExpressionsAgreesWithGroupBy() => AssertAll(GroupByExpressionCases());

    [Fact]
    public void EmptyGroupByByNameIsRefusedAndLeavesTheStatementAlone()
    {
        var statement = Plain();
        var printed = RoundTrip.Print(statement);
        var refusal = Assert.Throws<ArgumentException>(() => statement.GroupBy(Array.Empty<string>()));
        Assert.Equal("columns", refusal.ParamName);
        Assert.Equal("GROUP BY needs at least one expression.", refusal.Message.Split(" (Parameter")[0]);
        Assert.Equal(printed, RoundTrip.Print(statement));
        Assert.False(statement.CanGroupBy(Array.Empty<string>(), out var reason));
        Assert.Equal(refusal.Message, reason);
        Assert.DoesNotContain("GROUP BY", statement.ToSql());
    }

    [Fact]
    public void EmptyGroupByByExpressionIsRefusedAndLeavesTheStatementAlone()
    {
        var statement = Plain();
        var printed = RoundTrip.Print(statement);
        var refusal = Assert.Throws<ArgumentException>(() => statement.GroupBy(Array.Empty<ScalarExpression>()));
        Assert.Equal("expressions", refusal.ParamName);
        Assert.Equal(printed, RoundTrip.Print(statement));
        Assert.False(statement.CanGroupBy(Array.Empty<ScalarExpression>(), out var reason));
        Assert.Equal(refusal.Message, reason);
    }

    [Fact]
    public void EmptyGroupByIsRefusedBeforeTheBodyIsChecked()
    {
        // The empty list is checked before the body, so a set operation reports the empty list, not the body.
        var refusal = Assert.Throws<ArgumentException>(() => SetOperation().GroupBy(Array.Empty<string>()));
        Assert.Contains("GROUP BY needs at least one expression.", refusal.Message);
        Assert.Throws<ArgumentException>(() => SetOperation().GroupBy(Array.Empty<ScalarExpression>()));
    }

    [Fact]
    public void ParenthesizedBodyIsAQueryParenthesis() =>
        Assert.IsType<QueryParenthesisExpression>(Parenthesized().QueryExpression);

    // ---- null arguments throw ArgumentNullException, as the method does ----

    private static SelectStatement NullStatement() => null!;

    private static void AssertNullArgument(string paramName, Action predicate, Action method)
    {
        Assert.Equal(paramName, Assert.Throws<ArgumentNullException>(predicate).ParamName);
        Assert.Equal(paramName, Assert.Throws<ArgumentNullException>(method).ParamName);
    }

    [Fact]
    public void NullStatementIsReportedByEveryPredicate()
    {
        AssertNullArgument("statement", () => NullStatement().CanAddColumn(Sql.Col("x"), out _), () => NullStatement().AddColumn(Sql.Col("x")));
        AssertNullArgument("statement", () => NullStatement().CanAddColumn("x", out _), () => NullStatement().AddColumn("x"));
        AssertNullArgument("statement", () => NullStatement().CanAddColumns(new[] { "x" }, out _), () => NullStatement().AddColumns("x"));
        AssertNullArgument("statement", () => NullStatement().CanLeftJoin("dbo.U", On(), out _), () => NullStatement().LeftJoin("dbo.U", On()));
        AssertNullArgument("statement", () => NullStatement().CanGroupBy(new[] { "a" }, out _), () => NullStatement().GroupBy("a"));
    }

    [Fact]
    public void NullArgumentsAreReportedByTheirParameter()
    {
        AssertNullArgument("expression", () => Plain().CanAddColumn((ScalarExpression)null!, out _), () => Plain().AddColumn((ScalarExpression)null!));
        AssertNullArgument("alias", () => Plain().CanAddColumn(Sql.Col("x"), (string)null!, out _), () => Plain().AddColumn(Sql.Col("x"), (string)null!));
        AssertNullArgument("alias", () => Plain().CanAddColumn(Sql.Col("x"), (Identifier)null!, out _), () => Plain().AddColumn(Sql.Col("x"), (Identifier)null!));
        AssertNullArgument("column", () => Plain().CanAddColumn((string)null!, out _), () => Plain().AddColumn((string)null!));
        AssertNullArgument("columns", () => Plain().CanAddColumns((string[])null!, out _), () => Plain().AddColumns((string[])null!));
        AssertNullArgument("columns", () => Plain().CanAddColumns(new string[] { "a", null! }, out _), () => Plain().AddColumns(new string[] { "a", null! }));
        AssertNullArgument("table", () => Joined().CanLeftJoin((TableReference)null!, On(), out _), () => Joined().LeftJoin((TableReference)null!, On()));
        AssertNullArgument("on", () => Joined().CanLeftJoin(Sql.Table("dbo.U"), (BooleanExpression)null!, out _), () => Joined().LeftJoin(Sql.Table("dbo.U"), (BooleanExpression)null!));
        AssertNullArgument("table", () => Joined().CanLeftJoin((string)null!, On(), out _), () => Joined().LeftJoin((string)null!, On()));
        AssertNullArgument("on", () => Joined().CanLeftJoin("dbo.U", (BooleanExpression)null!, out _), () => Joined().LeftJoin("dbo.U", (BooleanExpression)null!));
        AssertNullArgument("alias", () => Joined().CanLeftJoin("dbo.U", (string)null!, On(), out _), () => Joined().LeftJoin("dbo.U", (string)null!, On()));
        AssertNullArgument("on", () => Joined().CanLeftJoin("dbo.U", "u", (BooleanExpression)null!, out _), () => Joined().LeftJoin("dbo.U", "u", (BooleanExpression)null!));
        AssertNullArgument("columns", () => Plain().CanGroupBy((string[])null!, out _), () => Plain().GroupBy((string[])null!));
        AssertNullArgument("columns", () => Plain().CanGroupBy(new string[] { "a", null! }, out _), () => Plain().GroupBy(new string[] { "a", null! }));
        AssertNullArgument("expressions", () => Plain().CanGroupBy((ScalarExpression[])null!, out _), () => Plain().GroupBy((ScalarExpression[])null!));
        AssertNullArgument("expressions", () => Plain().CanGroupBy(new ScalarExpression[] { null! }, out _), () => Plain().GroupBy(new ScalarExpression[] { null! }));
    }

    /// <summary>
    /// A bad table name is read before the condition is checked, as the method reads it. So a null condition with a bad name is the name's
    /// ArgumentException, and the predicate returns false rather than throwing ArgumentNullException.
    /// </summary>
    [Fact]
    public void BadNameIsReportedBeforeANullConditionAsTheMethodDoes()
    {
        var statement = Joined();
        Assert.False(statement.CanLeftJoin("bad name!", (BooleanExpression)null!, out var reason));
        var thrown = Assert.Throws<ArgumentException>(() => Joined().LeftJoin("bad name!", (BooleanExpression)null!));
        Assert.IsNotType<ArgumentNullException>(thrown);
        Assert.Equal(thrown.Message, reason);
        Assert.False(statement.CanLeftJoin("bad name!", "u", (BooleanExpression)null!, out reason));
        Assert.Equal(Assert.Throws<ArgumentException>(() => Joined().LeftJoin("bad name!", "u", (BooleanExpression)null!)).Message, reason);
    }

    [Fact]
    public void NullSelectItemOrElementIsAnArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Plain().CanAddColumns(new string[] { null! }, out _));
        Assert.Throws<ArgumentNullException>(() => ((SelectElement)null!).IsBareStar());
        Assert.Throws<ArgumentNullException>(() => ((IEnumerable<SelectElement>)null!).MixesBareStar());
    }

    // ---- TryToSql and TryValidate ----

    [Fact]
    public void TryToSqlOnAValidTreeReturnsWhatToSqlReturns()
    {
        var statement = Sql.Select("a.x", "b").From("dbo.Assets", "a").Where(Sql.Col("a.x").Eq(Sql.Lit(1)));
        Assert.True(statement.TryToSql(out var sql, out var error));
        Assert.Null(error);
        Assert.Equal(statement.ToSql(), sql);
        Assert.True(statement.TryToSql(out var plain, out _, NoSemicolons));
        Assert.Equal(statement.ToSql(NoSemicolons), plain);
    }

    [Fact]
    public void TryToSqlRefusesWhatTheDefaultTargetRefusesAndAcceptsItWithNullTarget()
    {
        // IS DISTINCT FROM is SQL Server 2022 syntax. The 2019 target refuses it; the null target checks only the round trip.
        var statement = (SelectStatement)RoundTrip.ParseStatement("SELECT a FROM t WHERE a IS DISTINCT FROM b");
        var refusal = Assert.Throws<InvalidOperationException>(() => statement.ToSql());
        Assert.False(statement.TryToSql(out var sql, out var error));
        Assert.Null(sql);
        Assert.Equal(refusal.Message, error);
        Assert.True(statement.TryToSql(out var nullTargetSql, out var nullTargetError, target: null));
        Assert.Null(nullTargetError);
        Assert.Equal(statement.ToSql(target: null), nullTargetSql);
    }

    [Fact]
    public void TryToSqlRefusesAnIncompleteTreeWithTheMessageOfToSql()
    {
        var incomplete = new SelectStatement();
        var refusal = Assert.Throws<InvalidOperationException>(() => incomplete.ToSql());
        Assert.False(incomplete.TryToSql(out _, out var error));
        Assert.Equal(refusal.Message, error);
        Assert.False(incomplete.TryValidate(out var validateError));
        Assert.Equal(refusal.Message, validateError);
    }

    [Fact]
    public void TryToSqlRefusesAFragmentThatCannotBeCheckedAlone()
    {
        Assert.False(new SelectStarExpression().TryToSql(out _, out var error));
        Assert.Contains("cannot be checked on its own", error);
    }

    [Fact]
    public void TryToSqlAndTryValidateLeaveOlderTargetsToThrow()
    {
        // A target before 2019 is a caller bug, not a property of the SQL, so it is not caught.
        Assert.Throws<ArgumentOutOfRangeException>(() => Plain().TryToSql(out _, out _, target: SqlVersion.Sql130));
        Assert.Throws<ArgumentOutOfRangeException>(() => Plain().TryValidate(out _, SqlVersion.Sql130));
    }

    [Fact]
    public void TryValidateAgreesWithValidate()
    {
        Assert.True(Plain().TryValidate(out var error));
        Assert.Null(error);
        Plain().Validate();

        var refused = (SelectStatement)RoundTrip.ParseStatement("SELECT a FROM t WHERE a IS DISTINCT FROM b");
        var refusal = Assert.Throws<InvalidOperationException>(() => refused.Validate());
        Assert.False(refused.TryValidate(out var refusedError));
        Assert.Equal(refusal.Message, refusedError);
        Assert.True(refused.TryValidate(out _, target: null));
    }

    [Fact]
    public void TryToSqlAndTryValidateRejectANullFragment()
    {
        TSqlFragment? none = null;
        Assert.Equal("fragment", Assert.Throws<ArgumentNullException>(() => none!.TryToSql(out _, out _)).ParamName);
        Assert.Equal("fragment", Assert.Throws<ArgumentNullException>(() => none!.TryValidate(out _)).ParamName);
    }

    // ---- bare stars ----

    private static MultiPartIdentifier Qualifier(params string[] parts)
    {
        var qualifier = new MultiPartIdentifier();
        foreach (var part in parts) qualifier.Identifiers.Add(Raw(part));
        return qualifier;
    }

    [Fact]
    public void IsBareStarIsTrueOnlyForAStarWithNoQualifier()
    {
        Assert.True(FirstItem(Sql.Select(Sql.Star()).From("t")).IsBareStar());
        Assert.True(FirstItem(Sql.Select("*").From("t")).IsBareStar());
        Assert.True(new SelectStarExpression().IsBareStar());
        Assert.True(new SelectStarExpression { Qualifier = new MultiPartIdentifier() }.IsBareStar());

        Assert.False(FirstItem(Sql.Select(Sql.Star("t")).From("t")).IsBareStar());
        Assert.False(new SelectStarExpression { Qualifier = Qualifier("t") }.IsBareStar());
        Assert.False(FirstItem(Sql.Select("a").From("t")).IsBareStar());
    }

    [Fact]
    public void MixesBareStarNeedsAStarBesideAnotherItem()
    {
        var bare = new SelectStarExpression();
        var qualified = new SelectStarExpression { Qualifier = Qualifier("t") };
        var scalar = new SelectScalarExpression { Expression = Sql.Col("x") };

        Assert.False(new List<SelectElement> { bare }.MixesBareStar());
        Assert.True(new List<SelectElement> { bare, scalar }.MixesBareStar());
        Assert.True(new List<SelectElement> { scalar, bare }.MixesBareStar());
        Assert.False(new List<SelectElement> { qualified, scalar }.MixesBareStar());
        Assert.True(new List<SelectElement> { qualified, bare }.MixesBareStar());
        Assert.False(new List<SelectElement> { scalar, scalar }.MixesBareStar());
        Assert.False(new List<SelectElement>().MixesBareStar());
    }

    [Fact]
    public void MixesBareStarReadsTheSelectListOfAParsedStatement()
    {
        // SQL Server accepts SELECT *, x, so the check reports it and no builder refuses it.
        var mixed = (SelectStatement)RoundTrip.ParseStatement("SELECT *, x FROM t");
        Assert.True(((QuerySpecification)mixed.QueryExpression!).SelectElements.MixesBareStar());
        var qualified = (SelectStatement)RoundTrip.ParseStatement("SELECT t.*, x FROM t");
        Assert.False(((QuerySpecification)qualified.QueryExpression!).SelectElements.MixesBareStar());
        Assert.True(Sql.Select("*", "x").From("t").QueryExpression is QuerySpecification { SelectElements.Count: 2 });
    }
}
