using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// A table reference passed in with an alias that does not read back as an alias is refused with <see cref="ArgumentException"/>. The
/// read-back check parses the alias text, which can add a clause, so the parse must not be assumed to be a query block.
/// </summary>
public class AliasReadBackTests
{
    private static NamedTable TableWithAlias(Identifier alias) => new() { Name = [new Identifier { Value = "U", Text = "u" }], Alias = alias };

    /// <summary>An unquoted alias whose spelling adds a set operation when it is read back.</summary>
    private static Identifier UnquotedUnion() => new() { Value = "X", Text = "x UNION SELECT 1 FROM dual" };

    /// <summary>A quoted alias whose embedded double quote closes the name and adds a set operation, then a comment hides the rest.</summary>
    private static Identifier QuotedUnion() => new() { Value = "X\" UNION SELECT 1 FROM dual --", Quoted = true };

    private const string UnquotedMessage =
        "'x UNION SELECT 1 FROM dual' cannot be a table alias: Oracle would not read it back as the alias x UNION SELECT 1 FROM dual. (Parameter 'table')";

    private const string QuotedMessage =
        "'X\" UNION SELECT 1 FROM dual --' cannot be a table alias: Oracle would not read it back as the alias \"X\" UNION SELECT 1 FROM dual --\". (Parameter 'table')";

    private static SelectStatement Plain() => Sql.Select("a").From("t");

    private static readonly (string Label, Identifier Alias, string Message)[] Cases =
    [
        ("unquoted alias text", UnquotedUnion(), UnquotedMessage),
        ("quoted alias with an embedded double quote", QuotedUnion(), QuotedMessage),
    ];

    public static IEnumerable<object[]> AliasCases() =>
        Cases.Select(c => new object[] { c.Alias, c.Message });

    [Theory]
    [MemberData(nameof(AliasCases))]
    public void CanLeftJoinRefusesAnAliasThatDoesNotReadBack(Identifier alias, string message)
    {
        // Identifier is not a record, so each case builds a fresh alias instead of reusing the one in the table.
        var table = TableWithAlias(Rebuild(alias));
        bool ok = Plain().CanLeftJoin(table, Sql.Col("t.id").Eq(Sql.Col("u.id")), out string? reason);
        Assert.False(ok);
        Assert.Equal(message, reason);
    }

    [Theory]
    [MemberData(nameof(AliasCases))]
    public void LeftJoinThrowsArgumentExceptionForAnAliasThatDoesNotReadBack(Identifier alias, string message)
    {
        var table = TableWithAlias(Rebuild(alias));
        var thrown = Assert.Throws<ArgumentException>(() => Plain().LeftJoin(table, Sql.Col("t.id").Eq(Sql.Col("u.id"))));
        Assert.Equal(message, thrown.Message);
    }

    [Theory]
    [MemberData(nameof(AliasCases))]
    public void FromThrowsArgumentExceptionForAnAliasThatDoesNotReadBack(Identifier alias, string message)
    {
        var table = TableWithAlias(Rebuild(alias));
        var thrown = Assert.Throws<ArgumentException>(() => Sql.Select("a").From(table));
        Assert.Equal(message, thrown.Message);
    }

    [Theory]
    [MemberData(nameof(AliasCases))]
    public void OtherJoinsRefuseTheSameAlias(Identifier alias, string message)
    {
        var table = TableWithAlias(Rebuild(alias));
        var on = Sql.Col("t.id").Eq(Sql.Col("u.id"));
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => Plain().Join(table, on)).Message);
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => Plain().RightJoin(table, on)).Message);
        Assert.Equal(message, Assert.Throws<ArgumentException>(() => Plain().FullJoin(table, on)).Message);
        Assert.False(Plain().CanLeftJoin(table, on, out string? reason));
        Assert.Equal(message, reason);
    }

    /// <summary>A copy of an alias, so each test gets its own node.</summary>
    private static Identifier Rebuild(Identifier alias) => new() { Value = alias.Value, Quoted = alias.Quoted, Text = alias.Text };
}
