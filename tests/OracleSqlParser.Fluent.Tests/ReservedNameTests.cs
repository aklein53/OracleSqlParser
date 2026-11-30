using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Unquoted reserved words are refused as aliases and bind names; quoted ones and pseudo-columns in expressions are not.</summary>
public class ReservedNameTests
{
    [Theory]
    [InlineData("level")]
    [InlineData("LEVEL")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    [InlineData("user")]
    [InlineData("uid")]
    [InlineData("rowid")]
    [InlineData("mode")]
    [InlineData("size")]
    [InlineData("date")]
    [InlineData("select")]
    [InlineData("with")]
    [InlineData("file")]
    [InlineData("except")]
    public void UnquotedReservedWordIsRefusedAsColumnAlias(string alias)
    {
        Assert.Throws<ArgumentException>(() => Sql.Col("x").As(alias));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x").As(alias)));
    }

    [Fact]
    public void ExceptIsRefusedInEveryNamePosition()
    {
        Assert.Throws<ArgumentException>(() => Sql.Update("t").Set("except", Sql.Lit(1)));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").With("except", Sql.Select(Sql.Lit(1)).From("dual")));
        Assert.Throws<ArgumentException>(() => Sql.Bind("except"));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").ForUpdateOf("except"));
    }

    [Fact]
    public void QuotedExceptIsAllowed() =>
        RoundTrip.AssertStatement(Sql.Update("t").Set("\"EXCEPT\"", Sql.Lit(1)), "UPDATE t SET \"EXCEPT\" = 1");

    [Fact]
    public void QuotedReservedWordIsAllowedAsColumnAlias()
    {
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x").As("\"level\"")), "SELECT x AS \"level\"", OracleVersion.Oracle23);
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x").As("\"ROWNUM\"")), "SELECT x AS \"ROWNUM\"", OracleVersion.Oracle23);
    }

    [Theory]
    [InlineData("offset")]
    [InlineData("join")]
    [InlineData("current_date")]
    [InlineData("comment_text")]
    public void NonReservedWordIsAllowedAsColumnAlias(string alias)
    {
        Assert.NotNull(Sql.Col("x").As(alias));
    }

    [Theory]
    [InlineData("SYSDATE")]
    [InlineData("ROWNUM")]
    [InlineData("LEVEL")]
    [InlineData("USER")]
    [InlineData("UID")]
    [InlineData("ROWID")]
    public void PseudoColumnsStayValidInExpressionPosition(string name)
    {
        RoundTrip.AssertExpression(Sql.Col(name), name);
        RoundTrip.AssertStatement(Sql.Select(Sql.Col(name)), $"SELECT {name}", OracleVersion.Oracle23);
    }

    [Theory]
    [InlineData("date")]
    [InlineData("UID")]
    [InlineData("level")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    public void UnquotedReservedWordIsRefusedAsBindName(string name)
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Bind(name));
        Assert.Contains("ORA-01745", ex.Message);
    }

    [Theory]
    [InlineData("min")]
    [InlineData("caller_uid")]
    [InlineData("\"date\"")]
    [InlineData(":\"level\"")]
    public void BindNameThatOracleAcceptsIsAllowed(string name) => Assert.IsType<BindVariable>(Sql.Bind(name));

    [Theory]
    [InlineData("level")]
    [InlineData("rowid")]
    [InlineData("date")]
    public void UnquotedReservedWordIsRefusedAsTableAlias(string alias)
    {
        Assert.Throws<ArgumentException>(() => Sql.Table("t", alias));
    }
}

/// <summary>A bare unquoted NULL, TRUE or FALSE is a literal, so it is refused as a column; quoted and dotted names are columns.</summary>
public class LiteralWordColumnTests
{
    [Theory]
    [InlineData("NULL", "Sql.Null")]
    [InlineData("null", "Sql.Null")]
    [InlineData("TRUE", "Sql.Lit(bool)")]
    [InlineData("false", "Sql.Lit(bool)")]
    public void BareLiteralWordIsRefusedAsColumn(string name, string pointer)
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Col(name));
        Assert.Contains(pointer, ex.Message);
        var part = new Identifier { Value = name.ToUpperInvariant(), Text = name };
        var ex2 = Assert.Throws<ArgumentException>(() => Sql.Col(part));
        Assert.Contains(pointer, ex2.Message);
    }

    [Theory]
    [InlineData("\"NULL\"", "\"NULL\"")]
    [InlineData("\"TRUE\"", "\"TRUE\"")]
    [InlineData("e.TRUE", "e.TRUE")]
    [InlineData("x.false", "x.false")]
    public void QuotedAndQualifiedLiteralWordsAreColumns(string name, string printed) =>
        RoundTrip.AssertExpression(Sql.Col(name), printed);

    [Fact]
    public void NullLiteralFactoryStillPrintsNull() => RoundTrip.AssertExpression(Sql.Null, "NULL");

    [Fact]
    public void BooleanLiteralFactoryStillPrintsTrue() => RoundTrip.AssertExpression(Sql.Lit(true), "TRUE", OracleVersion.Oracle23);
}

/// <summary>Unquoted reserved words are refused as a table name or a schema part, in every builder that takes a table name.</summary>
public class ReservedTableNameTests
{
    [Theory]
    [InlineData("level")]
    [InlineData("date")]
    [InlineData("rowid")]
    [InlineData("except")]
    [InlineData("table")]
    [InlineData("cluster")]
    public void UnquotedReservedWordIsRefusedAsTableName(string table)
    {
        Assert.Throws<ArgumentException>(() => Sql.Table(table));
        Assert.Throws<ArgumentException>(() => Sql.Table("hr." + table));
        Assert.Throws<ArgumentException>(() => Sql.Table(table + ".emp"));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From(table));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").CrossJoin(table));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").Join(table, Sql.Lit(1).Eq(Sql.Lit(1))));
        Assert.Throws<ArgumentException>(() => Sql.InsertInto(table));
        Assert.Throws<ArgumentException>(() => Sql.Update(table));
        Assert.Throws<ArgumentException>(() => Sql.DeleteFrom(table));
        Assert.Throws<ArgumentException>(() => Sql.MergeInto(table));
        Assert.Throws<ArgumentException>(() => Sql.MergeInto("t").Using(table));
    }

    [Fact]
    public void QuotedReservedWordIsAllowedAsTableName() =>
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x")).From("\"LEVEL\""), "SELECT x FROM \"LEVEL\"");

    [Fact]
    public void NonReservedWordIsAllowedAsTableName() =>
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x")).From("offset"), "SELECT x FROM offset");

    [Fact]
    public void TableReferenceWithReservedPartIsUsedAsGiven()
    {
        // A node the caller passes in is not inspected for reserved words; the printed SQL is what Validate and ToSql check.
        // The node is not inspected, so the builder accepts it and the FROM item is the same node that was passed in. The text is not
        // pinned: the core parser reads FROM level back, so ToSql does not refuse it, although Oracle rejects it (ORA-00903). A caller
        // who builds the table with Sql.Table gets the reserved-word check.
        var table = new NamedTable { Name = [Sql.Id("level")] };
        var statement = Sql.Select(Sql.Col("x")).From(table);
        var query = (QuerySpecification)statement.Body;
        Assert.Same(table, query.From!.Tables[0]);
        Assert.Null(Record.Exception(() => statement.ToSql()));
    }

    [Theory]
    [InlineData("hr.level", "'level' in 'hr.level'")]
    [InlineData("level.emp", "'level' in 'level.emp'")]
    [InlineData("sys.date", "'date' in 'sys.date'")]
    public void DottedNameErrorNamesTheOffendingPart(string table, string expectedPart)
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Table(table));
        Assert.Contains(expectedPart, ex.Message);
    }
}

/// <summary>Unquoted reserved words are refused in every name position that Oracle rejects them in: SET, INSERT column lists, FOR UPDATE OF, MERGE updates, CTE names and INTO targets.</summary>
public class ReservedTargetNameTests
{
    [Fact]
    public void SetRefusesUnquotedReservedColumn()
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Update("t").Set("level", Sql.Lit(1)));
        Assert.Contains("reserved word", ex.Message);
    }

    [Fact]
    public void SetAcceptsQuotedReservedColumn() =>
        RoundTrip.AssertStatement(Sql.Update("t").Set("\"LEVEL\"", Sql.Lit(1)), "UPDATE t SET \"LEVEL\" = 1");

    [Fact]
    public void InsertColumnListRefusesUnquotedReservedColumn() =>
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("level"));

    [Fact]
    public void InsertColumnListAcceptsQuotedReservedColumn() =>
        RoundTrip.AssertStatement(Sql.InsertInto("t").Columns("\"LEVEL\"").Values(Sql.Lit(1)), "INSERT INTO t (\"LEVEL\") VALUES (1)");

    [Fact]
    public void ForUpdateOfRefusesUnquotedReservedColumn() =>
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").ForUpdateOf("level"));

    [Fact]
    public void ForUpdateOfAcceptsQuotedReservedColumn() =>
        RoundTrip.AssertStatement(Sql.Select(Sql.Col("x")).From("t").ForUpdateOf("\"LEVEL\""), "SELECT x FROM t FOR UPDATE OF \"LEVEL\"");

    [Fact]
    public void ForUpdateOfColumnReferenceRefusesUnquotedReservedPart()
    {
        var level = new Identifier { Value = "LEVEL", Text = "level" };
        var column = Sql.Col(level);
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").ForUpdateOf(column));
    }

    [Fact]
    public void ForUpdateOfColumnReferenceRefusesUnquotedReservedQualifier()
    {
        // Sql.Col refuses the reserved qualifier itself, so the node is built directly to reach ForUpdateOf's own check.
        var level = new Identifier { Value = "LEVEL", Text = "level" };
        var column = new ColumnReference { Parts = [Sql.Id("e"), level] };
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").ForUpdateOf(column));
        Assert.Throws<ArgumentException>(() => Sql.Col(Sql.Id("e"), level));
    }

    [Fact]
    public void WithRefusesUnquotedReservedCteName() =>
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x")).From("t").With("level", Sql.Select(Sql.Lit(1)).From("dual")));

    [Fact]
    public void WithAcceptsQuotedReservedCteName()
    {
        var statement = Sql.Select(Sql.Col("x")).From("t").With("\"LEVEL\"", Sql.Select(Sql.Lit(1)).From("dual"));
        Assert.Equal("WITH \"LEVEL\" AS (SELECT 1 FROM dual) SELECT x FROM t", statement.ToSql());
    }

    [Fact]
    public void MergeUpdateRefusesUnquotedReservedTarget() =>
        Assert.Throws<ArgumentException>(() => Sql.MergeInto("t").Using("s").On(Sql.Lit(1).Eq(Sql.Lit(1))).WhenMatchedUpdate(("level", Sql.Lit(1))));

    [Fact]
    public void MergeInsertRefusesUnquotedReservedColumn() =>
        Assert.Throws<ArgumentException>(() => Sql.MergeInto("t").Using("s").WhenNotMatchedInsert(["level"], [Sql.Lit(1)]));

    [Fact]
    public void ReturningAllowsRowid() =>
        RoundTrip.AssertStatement(Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning(["rowid"], [":out_rowid"]),
            "INSERT INTO t (x) VALUES (1) RETURNING rowid INTO :out_rowid");

    [Fact]
    public void ReturningRefusesLevel() =>
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning(["level"], [":out"]));

    [Fact]
    public void IntoTargetRefusesUnquotedReservedName() =>
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("x").Values(Sql.Lit(1)).Returning(["x"], ["level"]));
}
