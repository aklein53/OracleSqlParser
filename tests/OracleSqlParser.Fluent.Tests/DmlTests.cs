using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

public class DmlTests
{
    [Fact]
    public void InsertWithColumnsAndValues()
    {
        RoundTrip.AssertStatement(
            Sql.InsertInto("emp").Columns("id", "name").Values(Sql.Bind("id"), Sql.Bind("name")),
            "INSERT INTO emp (id, name) VALUES (:id, :name)");
    }

    [Fact]
    public void InsertWithTwoRowValues()
    {
        RoundTrip.AssertStatement(
            Sql.InsertInto("t").Columns("a").Values(Sql.Lit(1)).Values(Sql.Lit(2)),
            "INSERT INTO t (a) VALUES (1), (2)",
            OracleVersion.Oracle23);
    }

    [Fact]
    public void InsertFromQuery()
    {
        RoundTrip.AssertStatement(
            Sql.InsertInto("t").Query((SelectStatement)SqlParser.ParseStatement("SELECT a FROM u")),
            "INSERT INTO t SELECT a FROM u");
    }

    [Fact]
    public void InsertReturningInto()
    {
        RoundTrip.AssertStatement(
            Sql.InsertInto("emp").Columns("name").Values(Sql.Bind("name"))
                .Returning(["id"], [":out_id"]),
            "INSERT INTO emp (name) VALUES (:name) RETURNING id INTO :out_id");
    }

    [Fact]
    public void UpdateWithSetAndWhere()
    {
        RoundTrip.AssertStatement(
            Sql.Update("emp", "e").Set("sal", Sql.Col("e.sal").Times(Sql.Lit(1.1m)))
                .Where(Sql.Col("e.id").Eq(Sql.Bind("id"))),
            "UPDATE emp e SET sal = e.sal * 1.1 WHERE e.id = :id");
    }

    [Fact]
    public void UpdateWithTwoSetItems()
    {
        RoundTrip.AssertStatement(
            Sql.Update("emp").Set("a", Sql.Lit(1)).Set("b", Sql.Lit("x")),
            "UPDATE emp SET a = 1, b = 'x'");
    }

    [Fact]
    public void DeleteWithWhere()
    {
        RoundTrip.AssertStatement(
            Sql.DeleteFrom("emp").Where(Sql.Col("id").Eq(Sql.Bind("id"))),
            "DELETE FROM emp WHERE id = :id");
    }

    [Fact]
    public void DeleteWithoutWhere()
    {
        RoundTrip.AssertStatement(Sql.DeleteFrom("emp"), "DELETE FROM emp");
    }

    [Fact]
    public void MergeWithMatchedUpdateAndNotMatchedInsert()
    {
        RoundTrip.AssertStatement(
            Sql.MergeInto("tgt", "t")
                .Using("src", "s")
                .On(Sql.Col("t.id").Eq(Sql.Col("s.id")))
                .WhenMatchedUpdate(("name", Sql.Col("s.name")))
                .WhenNotMatchedInsert(["id", "name"], [Sql.Col("s.id"), Sql.Col("s.name")]),
            "MERGE INTO tgt t USING src s ON (t.id = s.id) WHEN MATCHED THEN UPDATE SET name = s.name WHEN NOT MATCHED THEN INSERT (id, name) VALUES (s.id, s.name)");
    }

    [Fact]
    public void MergeWithSubqueryUsingAndWhereClauses()
    {
        RoundTrip.AssertStatement(
            Sql.MergeInto("tgt")
                .Using((SelectStatement)SqlParser.ParseStatement("SELECT id, qty FROM u"), "s")
                .On(Sql.Col("tgt.id").Eq(Sql.Col("s.id")))
                .WhenMatchedUpdate(("qty", Sql.Col("s.qty")))
                .WhenMatchedUpdateWhere(Sql.Col("s.qty").Gt(Sql.Lit(0)))
                .WhenMatchedDeleteWhere(Sql.Col("s.qty").Eq(Sql.Lit(0)))
                .WhenNotMatchedInsert(["id"], [Sql.Col("s.id")])
                .WhenNotMatchedWhere(Sql.Col("s.qty").Gt(Sql.Lit(0))),
            "MERGE INTO tgt USING (SELECT id, qty FROM u) s ON (tgt.id = s.id) WHEN MATCHED THEN UPDATE SET qty = s.qty WHERE s.qty > 0 DELETE WHERE s.qty = 0 WHEN NOT MATCHED THEN INSERT (id) VALUES (s.id) WHERE s.qty > 0");
    }

    [Fact]
    public void MergeOnConditionIsParenthesized()
    {
        var merge = Sql.MergeInto("tgt").Using("src").On(Sql.Col("tgt.id").Eq(Sql.Col("src.id")))
            .WhenNotMatchedInsert(["id"], [Sql.Col("src.id")]);
        Assert.Equal("MERGE INTO tgt USING src ON (tgt.id = src.id) WHEN NOT MATCHED THEN INSERT (id) VALUES (src.id)",
            new SqlScriptGenerator().Generate(merge));
    }

    [Fact]
    public void InsertValuesAfterQueryThrows()
    {
        var insert = Sql.InsertInto("t").Query((SelectStatement)SqlParser.ParseStatement("SELECT a FROM u"));
        Assert.Throws<InvalidOperationException>(() => insert.Values(Sql.Lit(1)));
    }

    [Fact]
    public void InsertQueryAfterValuesThrows()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1));
        Assert.Throws<InvalidOperationException>(() => insert.Query((SelectStatement)SqlParser.ParseStatement("SELECT a FROM u")));
    }

    [Fact]
    public void ReturningIntoRejectsArbitraryText()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1));
        Assert.Throws<ArgumentException>(() => insert.Returning(["id"], ["x + 1"]));
        Assert.Throws<ArgumentException>(() => insert.Returning(["id"], ["count(*)"]));
    }

    [Fact]
    public void ColumnStringsRejectSqlText()
    {
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Columns("a; drop table t"));
        Assert.Throws<ArgumentException>(() => Sql.Update("t").Set("count(*)", Sql.Lit(1)));
    }

    [Fact]
    public void MergeMatchedWhereWithoutMatchedClauseThrows()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")))
            .WhenNotMatchedInsert(["id"], [Sql.Col("s.id")]);
        Assert.Throws<InvalidOperationException>(() => merge.WhenMatchedUpdateWhere(Sql.Col("s.id").Gt(Sql.Lit(0))));
        Assert.Throws<InvalidOperationException>(() => merge.WhenMatchedDeleteWhere(Sql.Col("s.id").Gt(Sql.Lit(0))));
    }

    [Fact]
    public void MergeNotMatchedWhereWithoutInsertThrows()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")))
            .WhenMatchedUpdate(("a", Sql.Lit(1)));
        Assert.Throws<InvalidOperationException>(() => merge.WhenNotMatchedWhere(Sql.Col("s.id").Gt(Sql.Lit(0))));
    }

    [Fact]
    public void EmptyValuesAndEmptySetThrow()
    {
        Assert.Throws<ArgumentException>(() => Sql.InsertInto("t").Values());
        Assert.Throws<ArgumentException>(() => Sql.MergeInto("t").Using("s").On(Sql.Lit(1).Eq(Sql.Lit(1)))
            .WhenMatchedUpdate());
    }

    [Fact]
    public void UpdateReturningInto()
    {
        RoundTrip.AssertStatement(
            Sql.Update("emp").Set("sal", Sql.Lit(1)).Where(Sql.Col("id").Eq(Sql.Bind("id")))
                .Returning(["sal"], [":new_sal"]),
            "UPDATE emp SET sal = 1 WHERE id = :id RETURNING sal INTO :new_sal");
    }

    [Fact]
    public void DeleteReturningInto()
    {
        RoundTrip.AssertStatement(
            Sql.DeleteFrom("emp").Where(Sql.Col("id").Eq(Sql.Bind("id")))
                .Returning(["name"], [":old_name"]),
            "DELETE FROM emp WHERE id = :id RETURNING name INTO :old_name");
    }

    [Fact]
    public void PlainWhereAcceptsWhereCurrentOf()
    {
        RoundTrip.AssertStatement(
            Sql.DeleteFrom("emp").Where(new CurrentOfExpression { Cursor = Sql.Id("c") }),
            "DELETE FROM emp WHERE CURRENT OF c");
    }

    [Fact]
    public void MergePlaceholdersKeepTheirShapeAfterDeepClone()
    {
        var merge = Sql.MergeInto("t").DeepClone<MergeStatement>();
        Assert.True(merge.Source is NamedTable { Name.Count: 0 });
        Assert.True(merge.On is ColumnReference { Parts.Count: 0 });
        var update = Sql.Update("t").DeepClone<UpdateStatement>();
        Assert.Empty(update.Set.Items);
    }

    /// <summary>Asserts that the call throws and that the statement is structurally unchanged afterwards.</summary>
    private static void AssertThrowsAndUnchanged<TNode, TException>(TNode node, Action act)
        where TNode : SqlNode
        where TException : Exception
    {
        var before = (TNode)node.DeepClone();
        Assert.Throws<TException>(act);
        Assert.True(SqlNodeComparer.StructurallyEqual(node, before), "A call that threw changed the statement.");
    }

    [Fact]
    public void WhenMatchedUpdateTwiceThrowsAndLeavesMergeUnchanged()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")))
            .WhenMatchedUpdate(("a", Sql.Lit(1)));
        AssertThrowsAndUnchanged<MergeStatement, InvalidOperationException>(merge, () => merge.WhenMatchedUpdate(("b", Sql.Lit(2))));
    }

    [Fact]
    public void WhenNotMatchedInsertTwiceThrowsAndLeavesMergeUnchanged()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")))
            .WhenNotMatchedInsert(["id"], [Sql.Col("s.id")]);
        AssertThrowsAndUnchanged<MergeStatement, InvalidOperationException>(merge,
            () => merge.WhenNotMatchedInsert(["id"], [Sql.Col("s.id")]));
    }

    [Fact]
    public void WhenMatchedUpdateWithNullValueLeavesMergeUnchanged()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")));
        AssertThrowsAndUnchanged<MergeStatement, ArgumentNullException>(merge,
            () => merge.WhenMatchedUpdate(("a", Sql.Lit(1)), ("b", null!)));
    }

    [Fact]
    public void WhenNotMatchedInsertWithMismatchedCountLeavesMergeUnchanged()
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Col("s.id")));
        AssertThrowsAndUnchanged<MergeStatement, ArgumentException>(merge,
            () => merge.WhenNotMatchedInsert(["a", "b"], [Sql.Lit(1)]));
    }

    [Fact]
    public void ColumnsThatDoNotMatchExistingRowWidthThrowAndLeaveInsertUnchanged()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1), Sql.Lit(2));
        AssertThrowsAndUnchanged<InsertStatement, InvalidOperationException>(insert, () => insert.Columns("a", "b", "c"));
    }

    [Fact]
    public void ValuesThatDoNotMatchColumnCountThrowAndLeaveInsertUnchanged()
    {
        var insert = Sql.InsertInto("t").Columns("a", "b");
        AssertThrowsAndUnchanged<InsertStatement, ArgumentException>(insert, () => insert.Values(Sql.Lit(1)));
    }

    [Fact]
    public void ValuesOfDifferentWidthThrowAndLeaveInsertUnchanged()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1), Sql.Lit(2));
        AssertThrowsAndUnchanged<InsertStatement, ArgumentException>(insert, () => insert.Values(Sql.Lit(3)));
    }

    [Fact]
    public void ValuesWithNullLeavesInsertUnchanged()
    {
        var insert = Sql.InsertInto("t").Columns("a", "b").Values(Sql.Lit(1), Sql.Lit(2));
        AssertThrowsAndUnchanged<InsertStatement, ArgumentNullException>(insert, () => insert.Values(Sql.Lit(3), null!));
    }

    [Fact]
    public void ColumnsWithInvalidNameLeavesInsertUnchanged()
    {
        var insert = Sql.InsertInto("t").Columns("a");
        AssertThrowsAndUnchanged<InsertStatement, ArgumentException>(insert, () => insert.Columns("b", "c d"));
    }

    [Fact]
    public void SetWithNullValueLeavesUpdateUnchanged()
    {
        var update = Sql.Update("t").Set("a", Sql.Lit(1));
        AssertThrowsAndUnchanged<UpdateStatement, ArgumentNullException>(update, () => update.Set("b", null!));
    }

    [Fact]
    public void ReturningCountMismatchThrowsAndLeavesStatementUnchanged()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1));
        AssertThrowsAndUnchanged<InsertStatement, ArgumentException>(insert, () => insert.Returning(["a", "b"], [":x"]));
    }

    [Fact]
    public void MergeOnWithOrConditionIsParenthesizedOnce()
    {
        RoundTrip.AssertStatement(
            Sql.MergeInto("tgt").Using("src")
                .On(Sql.Col("tgt.id").Eq(Sql.Lit(1)).Or(Sql.Col("tgt.id").Eq(Sql.Lit(2))))
                .WhenNotMatchedInsert(["id"], [Sql.Col("src.id")]),
            "MERGE INTO tgt USING src ON (tgt.id = 1 OR tgt.id = 2) WHEN NOT MATCHED THEN INSERT (id) VALUES (src.id)");
    }

    [Fact]
    public void MergeUsingSubqueryWithoutAliasRoundTrips()
    {
        RoundTrip.AssertStatement(
            Sql.MergeInto("tgt")
                .Using((SelectStatement)SqlParser.ParseStatement("SELECT id FROM u"), null)
                .On(Sql.Col("tgt.id").Eq(Sql.Lit(1)))
                .WhenNotMatchedInsert(["id"], [Sql.Lit(1)]),
            "MERGE INTO tgt USING (SELECT id FROM u) ON (tgt.id = 1) WHEN NOT MATCHED THEN INSERT (id) VALUES (1)");
    }

    [Fact]
    public void InsertColumnsAndValuesInEitherOrderRoundTrip()
    {
        RoundTrip.AssertStatement(
            Sql.InsertInto("t").Columns("a", "b").Values(Sql.Lit(1), Sql.Lit(2)).Values(Sql.Lit(3), Sql.Lit(4)),
            "INSERT INTO t (a, b) VALUES (1, 2), (3, 4)",
            OracleVersion.Oracle23);
    }

    [Theory]
    [InlineData("level")]
    [InlineData("rownum")]
    [InlineData("sysdate")]
    public void MergeUsingSubqueryRefusesAliasThatReadsAsPseudoColumn(string alias)
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Lit(1))).WhenMatchedUpdate(("y", Sql.Lit(1)));
        var query = Sql.Select("x").From("s");
        var ex = Assert.Throws<ArgumentException>(() => merge.Using(query, alias));
        Assert.Equal("alias", ex.ParamName);
        Assert.Equal("MERGE INTO t USING s ON (t.id = 1) WHEN MATCHED THEN UPDATE SET y = 1", merge.ToSql());
    }

    [Theory]
    [InlineData("level")]
    [InlineData("rownum")]
    public void MergeUsingTableRefusesAliasThatReadsAsPseudoColumn(string alias)
    {
        var merge = Sql.MergeInto("t").Using("s").On(Sql.Col("t.id").Eq(Sql.Lit(1))).WhenMatchedUpdate(("y", Sql.Lit(1)));
        var ex = Assert.Throws<ArgumentException>(() => merge.Using("s", alias));
        Assert.Equal("alias", ex.ParamName);
        Assert.Equal("MERGE INTO t USING s ON (t.id = 1) WHEN MATCHED THEN UPDATE SET y = 1", merge.ToSql());
    }

    [Fact]
    public void MergeUsingSubqueryAcceptsOrdinaryAndQuotedAliases()
    {
        RoundTrip.AssertStatement(
            Sql.MergeInto("t").Using(Sql.Select("x").From("s"), "src").On(Sql.Col("t.x").Eq(Sql.Col("src.x")))
                .WhenMatchedUpdate(("y", Sql.Lit(1))),
            "MERGE INTO t USING (SELECT x FROM s) src ON (t.x = src.x) WHEN MATCHED THEN UPDATE SET y = 1");
        RoundTrip.AssertStatement(
            Sql.MergeInto("t").Using(Sql.Select("x").From("s"), "\"LEVEL\"").On(Sql.Col("t.x").Eq(Sql.Col("\"LEVEL\".x")))
                .WhenMatchedUpdate(("y", Sql.Lit(1))),
            "MERGE INTO t USING (SELECT x FROM s) \"LEVEL\" ON (t.x = \"LEVEL\".x) WHEN MATCHED THEN UPDATE SET y = 1");
    }
}
