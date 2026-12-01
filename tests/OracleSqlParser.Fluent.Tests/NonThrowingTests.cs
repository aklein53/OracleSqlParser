using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// The non-throwing forms. Each <c>Can*</c> predicate must agree with the method it guards: it is false exactly when the method throws
/// <see cref="InvalidOperationException"/> or <see cref="ArgumentException"/>, its reason is that exception's message, and the statement is
/// not changed. <c>TryToSql</c> and <c>TryValidate</c> must agree with <c>ToSql</c> and <c>Validate</c>. Null arguments still throw
/// <see cref="ArgumentNullException"/>.
/// </summary>
public class NonThrowingTests
{
    private delegate bool Can(SelectStatement statement, out string? reason);

    /// <summary>One row of an agreement matrix: a fresh statement, the predicate, the method, and the outcome the row expects.</summary>
    private sealed record Case(string Label, Func<SelectStatement> Build, Can Can, Action<SelectStatement> Method, bool Ok);

    private static Case Accepted(string label, Func<SelectStatement> build, Can can, Action<SelectStatement> method) =>
        new(label, build, can, method, true);

    private static Case Refused(string label, Func<SelectStatement> build, Can can, Action<SelectStatement> method) =>
        new(label, build, can, method, false);

    private static void AssertAll(params Case[] cases)
    {
        foreach (var c in cases) AssertAgreement(c);
    }

    private static string PrintOrError(SqlNode node) =>
        node.TryToSql(out var sql, out var error, target: null) ? sql : "error: " + error;

    /// <summary>Runs the predicate on one fresh statement and the method on another built the same way, and checks all three properties.</summary>
    private static void AssertAgreement(Case c)
    {
        var statement = c.Build();
        var before = statement.DeepClone<SelectStatement>();
        string printedBefore = PrintOrError(statement);

        bool ok = c.Can(statement, out string? reason);

        Assert.True(SqlNodeComparer.StructurallyEqual(before, statement), $"{c.Label}: the predicate changed the statement");
        Assert.Equal(printedBefore, PrintOrError(statement));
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

    // ---- statement shapes the guards refuse, and the plain query they accept ----

    private static SelectStatement Plain() => Sql.Select("a").From("t");

    private static SelectStatement ForUpdated() => Sql.Select("a").From("t").ForUpdate();

    private static SelectStatement NoFrom() => Sql.Select("a");

    private static SelectStatement BareStarTemplate() => Sql.Select("*").From("t");

    private static SelectStatement SetOperation() => Sql.Select("a").From("t").Union(Sql.Select("b").From("u"));

    private static SelectStatement Parenthesized() => new() { Body = new ParenthesizedQuery { Query = Sql.Select("a").From("t") } };

    private static SelectStatement Values() => new() { Body = new ValuesQuery() };

    private static Identifier Named(string text) => new() { Value = text.ToUpperInvariant(), Text = text };

    /// <summary>An unquoted name that Oracle folds to upper case, so it does not read back as the same name.</summary>
    private static Identifier UnreadableAlias() => new() { Value = "SuperID", Text = "SuperID" };

    private static Identifier ReservedAlias() => new() { Value = "LEVEL", Text = "level" };

    private static Identifier QuotedAlias(string text) => new() { Value = text, Quoted = true };

    private static Expression On() => Sql.Col("t.id").Eq(Sql.Col("u.id"));

    // ---- Can predicates agree with their methods ----

    [Fact]
    public void CanAddColumnExpressionAgreesWithTheMethod() => AssertAll(
        Accepted("column", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Accepted("column on FOR UPDATE", ForUpdated, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Accepted("qualified star", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Star("t"), out r), s => s.AddColumn(Sql.Star("t"))),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Refused("parenthesized body", Parenthesized, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Refused("bare star in the template", BareStarTemplate, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), out r), s => s.AddColumn(Sql.Col("b"))),
        Refused("adding a bare star", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Star(), out r), s => s.AddColumn(Sql.Star())));

    [Fact]
    public void CanAddColumnExpressionWithStringAliasAgreesWithTheMethod() => AssertAll(
        Accepted("alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), "bb", out r), s => s.AddColumn(Sql.Col("b"), "bb")),
        Refused("reserved-word alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), "level", out r), s => s.AddColumn(Sql.Col("b"), "level")),
        Refused("star with an alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Star(), "x", out r), s => s.AddColumn(Sql.Star(), "x")),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), "bb", out r), s => s.AddColumn(Sql.Col("b"), "bb")),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), "bb", out r), s => s.AddColumn(Sql.Col("b"), "bb")),
        Refused("bare star in the template", BareStarTemplate, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), "bb", out r), s => s.AddColumn(Sql.Col("b"), "bb")));

    [Fact]
    public void CanAddColumnExpressionWithIdentifierAliasAgreesWithTheMethod() => AssertAll(
        Accepted("quoted alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), QuotedAlias("bb"), out r), s => s.AddColumn(Sql.Col("b"), QuotedAlias("bb"))),
        Refused("alias that does not read back", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), UnreadableAlias(), out r), s => s.AddColumn(Sql.Col("b"), UnreadableAlias())),
        Refused("reserved-word alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), ReservedAlias(), out r), s => s.AddColumn(Sql.Col("b"), ReservedAlias())),
        Refused("star with an alias", Plain, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Star(), QuotedAlias("x"), out r), s => s.AddColumn(Sql.Star(), QuotedAlias("x"))),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanAddColumn(Sql.Col("b"), QuotedAlias("bb"), out r), s => s.AddColumn(Sql.Col("b"), QuotedAlias("bb"))));

    [Fact]
    public void CanAddColumnNameAgreesWithTheMethod() => AssertAll(
        Accepted("name", Plain, (SelectStatement s, out string? r) => s.CanAddColumn("b", out r), s => s.AddColumn("b")),
        Accepted("qualified star name", Plain, (SelectStatement s, out string? r) => s.CanAddColumn("t.*", out r), s => s.AddColumn("t.*")),
        Refused("bare star beside items", Plain, (SelectStatement s, out string? r) => s.CanAddColumn("*", out r), s => s.AddColumn("*")),
        Refused("name that is not a plain name", Plain, (SelectStatement s, out string? r) => s.CanAddColumn("a b", out r), s => s.AddColumn("a b")),
        Refused("reserved word in a qualified name", Plain, (SelectStatement s, out string? r) => s.CanAddColumn("a.level", out r), s => s.AddColumn("a.level")),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanAddColumn("b", out r), s => s.AddColumn("b")),
        Refused("bad name on a VALUES body, reported first", Values, (SelectStatement s, out string? r) => s.CanAddColumn("a b", out r), s => s.AddColumn("a b")),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanAddColumn("b", out r), s => s.AddColumn("b")));

    [Fact]
    public void CanAddColumnsAgreesWithTheMethod() => AssertAll(
        Accepted("names", Plain, (SelectStatement s, out string? r) => s.CanAddColumns(["b", "c"], out r), s => s.AddColumns("b", "c")),
        Accepted("no names", Plain, (SelectStatement s, out string? r) => s.CanAddColumns(Array.Empty<string>(), out r), s => s.AddColumns(Array.Empty<string>())),
        Refused("one bad name among several", Plain, (SelectStatement s, out string? r) => s.CanAddColumns(["b", "a b"], out r), s => s.AddColumns("b", "a b")),
        Refused("bare star beside items", Plain, (SelectStatement s, out string? r) => s.CanAddColumns(["*"], out r), s => s.AddColumns("*")),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanAddColumns(["b"], out r), s => s.AddColumns("b")),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanAddColumns(["b"], out r), s => s.AddColumns("b")));

    [Fact]
    public void CanLeftJoinNameAgreesWithTheMethod() => AssertAll(
        Accepted("table", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("u", On(), out r), s => s.LeftJoin("u", On())),
        Refused("no FROM item", NoFrom, (SelectStatement s, out string? r) => s.CanLeftJoin("u", On(), out r), s => s.LeftJoin("u", On())),
        Refused("three-part table name", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("a.b.c", On(), out r), s => s.LeftJoin("a.b.c", On())),
        Refused("reserved-word table name", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("level", On(), out r), s => s.LeftJoin("level", On())),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanLeftJoin("u", On(), out r), s => s.LeftJoin("u", On())),
        Refused("parenthesized body", Parenthesized, (SelectStatement s, out string? r) => s.CanLeftJoin("u", On(), out r), s => s.LeftJoin("u", On())),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanLeftJoin("u", On(), out r), s => s.LeftJoin("u", On())));

    [Fact]
    public void CanLeftJoinNameWithAliasAgreesWithTheMethod() => AssertAll(
        Accepted("aliased table", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("u", "x", On(), out r), s => s.LeftJoin("u", "x", On())),
        Refused("reserved-word alias", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("u", "level", On(), out r), s => s.LeftJoin("u", "level", On())),
        Refused("three-part table name", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin("a.b.c", "x", On(), out r), s => s.LeftJoin("a.b.c", "x", On())),
        Refused("no FROM item", NoFrom, (SelectStatement s, out string? r) => s.CanLeftJoin("u", "x", On(), out r), s => s.LeftJoin("u", "x", On())),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanLeftJoin("u", "x", On(), out r), s => s.LeftJoin("u", "x", On())));

    [Fact]
    public void CanLeftJoinTableReferenceAgreesWithTheMethod() => AssertAll(
        Accepted("table reference", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("u"), On(), out r), s => s.LeftJoin(Sql.Table("u"), On())),
        Refused("alias that does not read back", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin(AliasedTable(UnreadableAlias()), On(), out r), s => s.LeftJoin(AliasedTable(UnreadableAlias()), On())),
        Refused("three-part table reference", Plain, (SelectStatement s, out string? r) => s.CanLeftJoin(NamedPath("a", "b", "c"), On(), out r), s => s.LeftJoin(NamedPath("a", "b", "c"), On())),
        Refused("no FROM item", NoFrom, (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("u"), On(), out r), s => s.LeftJoin(Sql.Table("u"), On())),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanLeftJoin(Sql.Table("u"), On(), out r), s => s.LeftJoin(Sql.Table("u"), On())));

    private static NamedTable AliasedTable(Identifier alias) => new() { Name = [Named("u")], Alias = alias };

    private static NamedTable NamedPath(params string[] parts) => new() { Name = [.. parts.Select(Named)] };

    [Fact]
    public void CanGroupByExpressionsAgreesWithTheMethod() => AssertAll(
        Accepted("expressions", Plain, (SelectStatement s, out string? r) => s.CanGroupBy([Sql.Col("a")], out r), s => s.GroupBy(Sql.Col("a"))),
        Refused("empty list", Plain, (SelectStatement s, out string? r) => s.CanGroupBy(Array.Empty<Expression>(), out r), s => s.GroupBy(Array.Empty<Expression>())),
        Refused("FOR UPDATE", ForUpdated, (SelectStatement s, out string? r) => s.CanGroupBy([Sql.Col("a")], out r), s => s.GroupBy(Sql.Col("a"))),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanGroupBy([Sql.Col("a")], out r), s => s.GroupBy(Sql.Col("a"))),
        Refused("VALUES body", Values, (SelectStatement s, out string? r) => s.CanGroupBy([Sql.Col("a")], out r), s => s.GroupBy(Sql.Col("a"))));

    [Fact]
    public void CanGroupByNamesAgreesWithTheMethod() => AssertAll(
        Accepted("names", Plain, (SelectStatement s, out string? r) => s.CanGroupBy(["a"], out r), s => s.GroupBy("a")),
        Refused("empty list", Plain, (SelectStatement s, out string? r) => s.CanGroupBy(Array.Empty<string>(), out r), s => s.GroupBy(Array.Empty<string>())),
        Refused("FOR UPDATE", ForUpdated, (SelectStatement s, out string? r) => s.CanGroupBy(["a"], out r), s => s.GroupBy("a")),
        Refused("name that is not a plain name", Plain, (SelectStatement s, out string? r) => s.CanGroupBy(["a b"], out r), s => s.GroupBy("a b")),
        Refused("reserved word in a qualified name", Plain, (SelectStatement s, out string? r) => s.CanGroupBy(["a.level"], out r), s => s.GroupBy("a.level")),
        Refused("set operation body", SetOperation, (SelectStatement s, out string? r) => s.CanGroupBy(["a"], out r), s => s.GroupBy("a")));

    // ---- Try methods ----

    [Fact]
    public void TryToSqlReturnsTheTextToSqlReturns()
    {
        var statement = Plain();
        Assert.True(statement.TryToSql(out string? sql, out string? error));
        Assert.Null(error);
        Assert.Equal(statement.ToSql(), sql);
    }

    [Fact]
    public void TryToSqlHonoursOptions()
    {
        var options = new SqlScriptGeneratorOptions { IdentifierCasing = IdentifierCasing.Preserve };
        var statement = Sql.Select("a").From("emp");
        Assert.True(statement.TryToSql(out string? sql, out string? error, options));
        Assert.Null(error);
        Assert.Equal(statement.ToSql(options), sql);
    }

    [Fact]
    public void TryToSqlAndTryValidateAgreeWithToSqlAndValidate()
    {
        AssertPrintAgreement("valid select", Plain);
        AssertPrintAgreement("valid expression", () => Sql.Col("a").Eq(Sql.Lit(1)));
        AssertPrintAgreement("TRUE on Oracle 19", () => Sql.Lit(true));
        AssertPrintAgreement("UPDATE with no SET items", () => Sql.Update("t"));
        AssertPrintAgreement("set operation", SetOperation);
    }

    [Fact]
    public void TryToSqlAcceptsTheNullTarget()
    {
        Assert.True(Sql.Lit(true).TryToSql(out string? sql, out string? error, target: null));
        Assert.Null(error);
        Assert.Equal("TRUE", sql);
    }

    [Fact]
    public void TryValidateAcceptsTheNullTarget()
    {
        Assert.True(Sql.Lit(true).TryValidate(out string? error, target: null));
        Assert.Null(error);
    }

    [Fact]
    public void TryValidateRefusesALiteralOracle19Rejects()
    {
        Assert.False(Sql.Lit(true).TryValidate(out string? error));
        var thrown = Assert.Throws<InvalidOperationException>(() => Sql.Lit(true).Validate());
        Assert.Equal(thrown.Message, error);
    }

    [Fact]
    public void TryToSqlReportsAMissingPart()
    {
        Assert.False(Sql.Update("t").TryToSql(out string? sql, out string? error));
        Assert.Null(sql);
        var thrown = Assert.Throws<InvalidOperationException>(() => Sql.Update("t").ToSql());
        Assert.Equal(thrown.Message, error);
    }

    [Fact]
    public void TryValidateReportsAMissingPart()
    {
        Assert.False(Sql.Update("t").TryValidate(out string? error));
        var thrown = Assert.Throws<InvalidOperationException>(() => Sql.Update("t").Validate());
        Assert.Equal(thrown.Message, error);
    }

    private static void AssertPrintAgreement(string label, Func<SqlNode> build)
    {
        string? expectedSql = null;
        string? expectedError = null;
        try
        {
            expectedSql = build().ToSql();
        }
        catch (InvalidOperationException ex)
        {
            expectedError = ex.Message;
        }

        bool printed = build().TryToSql(out string? sql, out string? error);
        Assert.True(printed == (expectedError is null), $"{label}: TryToSql returned {printed}");
        Assert.Equal(expectedError, error);
        Assert.Equal(expectedSql, sql);

        string? expectedValidateError = null;
        try
        {
            build().Validate();
        }
        catch (InvalidOperationException ex)
        {
            expectedValidateError = ex.Message;
        }

        bool valid = build().TryValidate(out string? validateError);
        Assert.True(valid == (expectedValidateError is null), $"{label}: TryValidate returned {valid}");
        Assert.Equal(expectedValidateError, validateError);
    }

    // ---- bare star ----

    private static SelectItem FirstItem(SelectStatement statement) => ((QuerySpecification)statement.Body).SelectList[0];

    [Fact]
    public void IsBareStarIsTrueOnlyForTheUnqualifiedStar()
    {
        Assert.True(FirstItem(Sql.Select("*")).IsBareStar());
        Assert.False(FirstItem(Sql.Select("t.*")).IsBareStar());
        Assert.False(FirstItem(Sql.Select("a")).IsBareStar());
    }

    [Fact]
    public void MixesBareStarIsTrueOnlyForABareStarBesideAnotherItem()
    {
        var bare = FirstItem(Sql.Select("*"));
        var qualified = FirstItem(Sql.Select("t.*"));
        var column = FirstItem(Sql.Select("a"));

        Assert.True(new List<SelectItem> { bare, column }.MixesBareStar());
        Assert.True(new SelectItem[] { bare, qualified }.MixesBareStar());
        Assert.False(new List<SelectItem> { qualified, column }.MixesBareStar());
        Assert.False(new List<SelectItem> { bare }.MixesBareStar());
        Assert.False(new List<SelectItem>().MixesBareStar());
    }

    /// <summary>A sequence that counts how many times it is enumerated.</summary>
    private sealed class CountingItems(params SelectItem[] items) : IEnumerable<SelectItem>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<SelectItem> GetEnumerator()
        {
            Enumerations++;
            return ((IEnumerable<SelectItem>)items).GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void MixesBareStarAcceptsAnyCollectionAndEnumeratesItOnce()
    {
        var bare = FirstItem(Sql.Select("*"));
        var column = FirstItem(Sql.Select("a"));

        var mixed = new CountingItems(bare, column);
        Assert.True(mixed.MixesBareStar());
        Assert.Equal(1, mixed.Enumerations);

        var single = new CountingItems(bare);
        Assert.False(single.MixesBareStar());
        Assert.Equal(1, single.Enumerations);

        Assert.True(Enumerable.Range(0, 1).Select(_ => bare).Concat([column]).MixesBareStar());
        Assert.False(new HashSet<SelectItem> { column }.MixesBareStar());
    }

    // ---- null arguments still throw ArgumentNullException ----

    [Fact]
    public void NullArgumentsStillThrowArgumentNullException()
    {
        var s = Plain();
        Expression col = Sql.Col("b");
        var nullStatement = (SelectStatement)null!;
        var nullExpression = (Expression)null!;
        var nullNode = (SqlNode)null!;
        var nullItem = (SelectItem)null!;
        var nullItems = (IReadOnlyList<SelectItem>)null!;

        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanAddColumn(col, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumn(nullExpression, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumn(col, (string)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumn(col, (Identifier)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumn((string)null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumns((string[])null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanAddColumns(["b", null!], out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanLeftJoin("u", col, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanLeftJoin((string)null!, col, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanLeftJoin("u", nullExpression, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanLeftJoin("u", (string)null!, col, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanLeftJoin((TableReference)null!, col, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanGroupBy((Expression[])null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanGroupBy(new Expression[] { null! }, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanGroupBy((string[])null!, out _); });
        Assert.Throws<ArgumentNullException>(() => { s.CanGroupBy(["a", null!], out _); });
        Assert.Throws<ArgumentNullException>(() => { nullStatement.CanGroupBy(["a"], out _); });

        Assert.Throws<ArgumentNullException>(() => { nullNode.TryToSql(out _, out _); });
        Assert.Throws<ArgumentNullException>(() => { nullNode.TryValidate(out _); });
        Assert.Throws<ArgumentNullException>(() => { nullItem.IsBareStar(); });
        Assert.Throws<ArgumentNullException>(() => { nullItems.MixesBareStar(); });
    }
}
