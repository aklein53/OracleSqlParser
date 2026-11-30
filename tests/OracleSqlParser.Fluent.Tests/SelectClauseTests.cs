using LinqExpr = System.Linq.Expressions;
using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Mixed select lists, FOR UPDATE options, FETCH PERCENT and WITH TIES, and HAVING conditions.</summary>
public class SelectClauseTests
{
    private static SelectStatement Parse(string sql) => (SelectStatement)SqlParser.ParseStatement(sql);

    /// <summary>Runs a refused edit and checks it threw and left the statement as it was.</summary>
    private static void AssertRefusedUnchanged<TException>(SelectStatement s, Action edit, OracleVersion target = OracleVersion.Oracle19) where TException : Exception
    {
        // The clone is taken before the call; a refused edit must leave the tree structurally equal to it.
        var before = s.DeepClone<SelectStatement>();
        var text = s.ToSql(target: target);
        Assert.Throws<TException>(edit);
        Assert.True(SqlNodeComparer.StructurallyEqual(before, s), "A refused edit changed the statement.");
        Assert.Equal(text, s.ToSql(target: target));
    }

    // ---- Sql.Select: mixed select lists ----

    [Fact]
    public void MixedSelectListPrintsExpressionsAndAliasedItems()
    {
        var s = Sql.Select(Sql.Col("E.NAME"), Sql.Col("E.SAL").Times(Sql.Lit(12)).As("annual"))
            .From("EMP", "e");
        RoundTrip.AssertStatement(s, "SELECT E.NAME, E.SAL * 12 AS annual FROM EMP e");
    }

    [Fact]
    public void MixedSelectListAcceptsSelectItemsBeforeAndAfterExpressions()
    {
        SelectItem aliased = Sql.Col("A").As("x");
        var s = Sql.Select(aliased, Sql.Col("B"), Sql.Col("C").As("z"));
        RoundTrip.AssertStatement(s, "SELECT A AS x, B, C AS z", OracleVersion.Oracle23);
    }

    [Fact]
    public void MixedSelectListKeepsAQualifiedStarBesideOtherItems()
    {
        var s = Sql.Select(Sql.Star("T"), Sql.Col("X").As("y"));
        RoundTrip.AssertStatement(s, "SELECT T.*, X AS y", OracleVersion.Oracle23);
    }

    [Fact]
    public void BareStarAloneIsAllowed()
    {
        RoundTrip.AssertStatement(Sql.Select(Sql.Star()), "SELECT *", OracleVersion.Oracle23);
    }

    [Fact]
    public void MixedSelectListRefusesABareStarBesideOtherItems()
    {
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Star(), Sql.Col("x")));
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("X").As("y"), Sql.Star()));
    }

    [Fact]
    public void MixedSelectListRefusesANodeThatIsNeitherExpressionNorSelectItem()
    {
        var notAnItem = new HavingClause { Condition = Sql.Lit(1) };
        Assert.Throws<ArgumentException>(() => Sql.Select(Sql.Col("x"), notAnItem));
    }

    [Fact]
    public void MixedSelectListRefusesNullsAndEmptyLists()
    {
        Assert.Throws<ArgumentNullException>(() => Sql.Select((SqlNode[])null!));
        Assert.Throws<ArgumentNullException>(() => Sql.Select(Sql.Col("x"), (SqlNode)null!));
        Assert.Throws<ArgumentException>(() => Sql.Select(Array.Empty<SqlNode>()));
    }

    [Fact]
    public void SelectCallSitesBindToTheirOwnArrayTypes()
    {
        // The SQL text is the same whichever overload binds, so the test reads the overload the compiler chose from the
        // expression tree of each call. A call that bound to SqlNode[] would fail these assertions.
        LinqExpr.Expression<Func<SelectStatement>> allExpressions = () => Sql.Select(Sql.Col("A"), Sql.Col("B"));
        LinqExpr.Expression<Func<SelectStatement>> allItems = () => Sql.Select(Sql.Col("A").As("x"), Sql.Col("B").As("y"));
        LinqExpr.Expression<Func<SelectStatement>> allNames = () => Sql.Select("A", "B");
        LinqExpr.Expression<Func<SelectStatement>> mixed = () => Sql.Select(Sql.Col("A"), Sql.Col("B").As("y"));
        Assert.Equal(typeof(Expression[]), ParameterTypeOf(allExpressions));
        Assert.Equal(typeof(SelectItem[]), ParameterTypeOf(allItems));
        Assert.Equal(typeof(string[]), ParameterTypeOf(allNames));
        Assert.Equal(typeof(SqlNode[]), ParameterTypeOf(mixed));

        // The overloads print the same SQL as an explicit array, so the array form is checked too.
        var direct = Sql.Select(Sql.Col("A"), Sql.Col("B").Plus(Sql.Lit(1)));
        var viaArray = Sql.Select(new Expression[] { Sql.Col("A"), Sql.Col("B").Plus(Sql.Lit(1)) });
        Assert.Equal(viaArray.ToSql(target: OracleVersion.Oracle23), direct.ToSql(target: OracleVersion.Oracle23));
    }

    /// <summary>The parameter type of the <c>Sql.Select</c> overload that a call expression binds to.</summary>
    private static Type ParameterTypeOf(LinqExpr.Expression<Func<SelectStatement>> call) =>
        ((LinqExpr.MethodCallExpression)call.Body).Method.GetParameters()[0].ParameterType;

    // ---- FOR UPDATE OF ----

    [Fact]
    public void ForUpdateOfNamesPrintTheColumns()
    {
        var s = Sql.Select("E.NAME", "E.SAL").From("EMP", "e").ForUpdateOf("E.SAL");
        RoundTrip.AssertStatement(s, "SELECT E.NAME, E.SAL FROM EMP e FOR UPDATE OF E.SAL");
    }

    [Fact]
    public void ForUpdateOfColumnReferencesPrintTheColumns()
    {
        var s = Sql.Select("E.NAME", "E.SAL").From("EMP", "e")
            .ForUpdateOf(Sql.Col("E.SAL"), Sql.Col("E.NAME"));
        RoundTrip.AssertStatement(s, "SELECT E.NAME, E.SAL FROM EMP e FOR UPDATE OF E.SAL, E.NAME");
    }

    [Fact]
    public void ForUpdateOfReplacesAnExistingWaitOption()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE NOWAIT");
        s.ForUpdateOf("ID");
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE OF ID");
    }

    [Fact]
    public void ForUpdateOfRefusesEmptyAndNullLists()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(Array.Empty<string>()));
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(Array.Empty<ColumnReference>()));
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.ForUpdateOf((string[])null!));
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.ForUpdateOf((ColumnReference[])null!));
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.ForUpdateOf("ID", null!));
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.ForUpdateOf((ColumnReference)null!));
    }

    [Fact]
    public void ForUpdateOfRunsTheForUpdateChecks()
    {
        var distinct = Parse("SELECT DISTINCT ID FROM T");
        AssertRefusedUnchanged<InvalidOperationException>(distinct, () => distinct.ForUpdateOf("ID"));

        var rowLimited = Parse("SELECT ID FROM T FETCH FIRST 2 ROWS ONLY");
        AssertRefusedUnchanged<InvalidOperationException>(rowLimited, () => rowLimited.ForUpdateOf("ID"));
    }

    // ---- NOWAIT, SKIP LOCKED, WAIT ----

    [Fact]
    public void NoWaitAddsNowaitToAParsedForUpdate()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE");
        s.NoWait();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE NOWAIT");
    }

    [Fact]
    public void SkipLockedAddsSkipLocked()
    {
        var s = Sql.Select("ID").From("T").ForUpdate().SkipLocked();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE SKIP LOCKED");
    }

    [Fact]
    public void WaitAddsTheSeconds()
    {
        var s = Sql.Select("ID").From("T").ForUpdate().Wait(5);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE WAIT 5");
    }

    [Fact]
    public void WaitZeroIsAcceptedBecauseOracleAcceptsIt()
    {
        var s = Sql.Select("ID").From("T").ForUpdate().Wait(0);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE WAIT 0");
    }

    [Fact]
    public void WaitOptionsReplaceEachOther()
    {
        var s = Sql.Select("ID").From("T").ForUpdate().NoWait();
        s.Wait(2);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE WAIT 2");
        s.SkipLocked();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE SKIP LOCKED");
        s.NoWait();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE NOWAIT");
    }

    [Fact]
    public void WaitOptionsCombineWithAnOfList()
    {
        var s = Sql.Select("ID", "NAME").From("T").ForUpdateOf("NAME").NoWait();
        RoundTrip.AssertStatement(s, "SELECT ID, NAME FROM T FOR UPDATE OF NAME NOWAIT");
    }

    [Fact]
    public void ForUpdateStillReplacesTheWaitOption()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE OF ID SKIP LOCKED");
        s.ForUpdate();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE");
    }

    [Fact]
    public void WaitOptionsNeedAForUpdateClause()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.NoWait());
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.SkipLocked());
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.Wait(3));
    }

    [Fact]
    public void WaitRefusesANegativeValueAndLeavesTheStatementUnchanged()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE NOWAIT");
        AssertRefusedUnchanged<ArgumentOutOfRangeException>(s, () => s.Wait(-1));
    }

    // ---- FETCH FIRST n PERCENT ROWS ONLY ----

    [Fact]
    public void FetchFirstPercentPrintsPercent()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID");
        s.FetchFirstPercent(40m);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 40 PERCENT ROWS ONLY");
    }

    [Fact]
    public void FetchFirstPercentKeepsTheScaleOfADecimal()
    {
        var s = Sql.Select("ID").From("T").OrderBy("ID").FetchFirstPercent(12.5m);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 12.5 PERCENT ROWS ONLY");
    }

    [Fact]
    public void FetchFirstPercentAcceptsAnExpression()
    {
        var s = Sql.Select("ID").From("T").OrderBy("ID").FetchFirstPercent(Sql.Bind("p"));
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST :p PERCENT ROWS ONLY");
    }

    [Fact]
    public void FetchFirstPercentReplacesAnExistingFetchIncludingWithTies()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH FIRST 2 ROWS WITH TIES");
        s.FetchFirstPercent(10m);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 10 PERCENT ROWS ONLY");
    }

    [Fact]
    public void FetchFirstPercentAllowsAPercentAboveHundred()
    {
        // Oracle 18, 21 and 23 accept a percent above 100 and return every row, so Fluent does not refuse it.
        var s = Sql.Select("ID").From("T").OrderBy("ID").FetchFirstPercent(150m);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 150 PERCENT ROWS ONLY");
    }

    [Fact]
    public void FetchFirstPercentRefusesANegativeValue()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID");
        AssertRefusedUnchanged<ArgumentOutOfRangeException>(s, () => s.FetchFirstPercent(-1m));
    }

    [Fact]
    public void FetchFirstPercentRefusesNullAndValuesBodies()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.FetchFirstPercent((Expression)null!));

        var values = new SelectStatement { Body = new ValuesQuery() };
        Assert.Throws<InvalidOperationException>(() => values.FetchFirstPercent(10m));
        Assert.Null(values.Fetch);
    }

    [Fact]
    public void FetchFirstPercentRefusesForUpdate()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.FetchFirstPercent(10m));
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.FetchFirstPercent(Sql.Bind("p")));
    }

    // ---- WITH TIES ----

    [Fact]
    public void WithTiesAddsToAFetchFirst()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH FIRST 2 ROWS ONLY");
        s.WithTies();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 2 ROWS WITH TIES");
    }

    [Fact]
    public void WithTiesAddsToAFetchFirstPercent()
    {
        var s = Sql.Select("ID").From("T").OrderBy("ID").FetchFirstPercent(40m).WithTies();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 40 PERCENT ROWS WITH TIES");
    }

    [Fact]
    public void WithTiesWithoutOrderByIsAccepted()
    {
        // Oracle 18, 21 and 23 raise no error for this; the clause has no effect without an ORDER BY.
        var s = Sql.Select("ID").From("T").FetchFirst(2).WithTies();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FETCH FIRST 2 ROWS WITH TIES");
    }

    [Fact]
    public void WithTiesRefusesAParsedForUpdateWithFetch()
    {
        // The parser reads FETCH with FOR UPDATE; WITH TIES on it would print a form Oracle rejects (ORA-02014 or ORA-01786).
        // The input itself is refused by ToSql now (FETCH with FOR UPDATE), so it is not printed here.
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH FIRST 2 ROWS ONLY FOR UPDATE");
        var before = s.DeepClone<SelectStatement>();
        Assert.Throws<InvalidOperationException>(() => s.WithTies());
        Assert.True(SqlNodeComparer.StructurallyEqual(before, s), "A refused edit changed the statement.");
    }

    [Fact]
    public void WithTiesNeedsAFetchClause()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.WithTies());
    }

    // ---- AND HAVING, OR HAVING, REMOVE HAVING ----

    [Fact]
    public void AndHavingWithoutAHavingActsAsHaving()
    {
        var s = Parse("SELECT SUM(SAL) FROM EMP");
        s.AndHaving(Sql.Func("SUM", Sql.Col("SAL")).Gt(Sql.Lit(1)));
        RoundTrip.AssertStatement(s, "SELECT SUM(SAL) FROM EMP HAVING SUM(SAL) > 1");
    }

    [Fact]
    public void AndHavingGroupsAnExistingOrCondition()
    {
        var s = Parse("SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 OR MAX(SAL) > 2");
        s.AndHaving(Sql.Func("MIN", Sql.Col("SAL")).Lt(Sql.Lit(9)));
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT HAVING (SUM(SAL) > 1 OR MAX(SAL) > 2) AND MIN(SAL) < 9");
    }

    [Fact]
    public void AndHavingKeepsAnExistingAndCondition()
    {
        var s = Parse("SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 AND MAX(SAL) > 2");
        s.AndHaving(Sql.Func("MIN", Sql.Col("SAL")).Lt(Sql.Lit(9)));
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 AND MAX(SAL) > 2 AND MIN(SAL) < 9");
    }

    [Fact]
    public void OrHavingAddsAnAlternative()
    {
        var s = Parse("SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1");
        s.OrHaving(Sql.Func("MAX", Sql.Col("SAL")).Gt(Sql.Lit(2)));
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 OR MAX(SAL) > 2");
    }

    [Fact]
    public void OrHavingOnAnOrConditionDoesNotRegroup()
    {
        var s = Parse("SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 OR MAX(SAL) > 2");
        s.OrHaving(Sql.Func("MIN", Sql.Col("SAL")).Lt(Sql.Lit(9)));
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 OR MAX(SAL) > 2 OR MIN(SAL) < 9");
    }

    [Fact]
    public void OrHavingWithoutAHavingActsAsHaving()
    {
        var s = Parse("SELECT SUM(SAL) FROM EMP");
        s.OrHaving(Sql.Func("SUM", Sql.Col("SAL")).Gt(Sql.Lit(1)));
        RoundTrip.AssertStatement(s, "SELECT SUM(SAL) FROM EMP HAVING SUM(SAL) > 1");
    }

    [Fact]
    public void RemoveHavingDropsTheClause()
    {
        var s = Parse("SELECT DEPT FROM EMP GROUP BY DEPT HAVING SUM(SAL) > 1 OR MAX(SAL) > 2");
        s.RemoveHaving();
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT");
        s.RemoveHaving();
        RoundTrip.AssertStatement(s, "SELECT DEPT FROM EMP GROUP BY DEPT");
    }

    [Fact]
    public void HavingMethodsRefuseNullsAndForUpdate()
    {
        var s = Parse("SELECT SUM(SAL) FROM EMP");
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.AndHaving(null!));
        AssertRefusedUnchanged<ArgumentNullException>(s, () => s.OrHaving(null!));

        // HAVING without GROUP BY makes an aggregate query, which Oracle 18, 21 and 23 reject with FOR UPDATE (ORA-01786).
        var locked = Parse("SELECT ID FROM T FOR UPDATE");
        AssertRefusedUnchanged<InvalidOperationException>(locked, () => locked.AndHaving(Sql.Func("SUM", Sql.Col("ID")).Gt(Sql.Lit(1))));
        AssertRefusedUnchanged<InvalidOperationException>(locked, () => locked.OrHaving(Sql.Func("SUM", Sql.Col("ID")).Gt(Sql.Lit(1))));
    }

    [Fact]
    public void HavingMethodsNeedAQueryBlock()
    {
        var union = Parse("SELECT ID FROM A UNION SELECT ID FROM B");
        AssertRefusedUnchanged<InvalidOperationException>(union, () => union.AndHaving(Sql.Lit(1).Eq(Sql.Lit(1))));
        AssertRefusedUnchanged<InvalidOperationException>(union, () => union.RemoveHaving());
    }

    [Fact]
    public void WithTiesRefusesAFetchWithTargetAccuracy()
    {
        // APPROX ... WITH TARGET ACCURACY followed by WITH TIES does not reparse, so WithTies refuses it.
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH APPROX FIRST 5 ROWS ONLY WITH TARGET ACCURACY 90 PERCENT");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.WithTies(), OracleVersion.Oracle23);
    }

    [Fact]
    public void WithTiesAcceptsApproxWithoutTargetAccuracy()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH APPROX FIRST 5 ROWS ONLY");
        s.WithTies();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH APPROXIMATE FIRST 5 ROWS WITH TIES", OracleVersion.Oracle23);
    }

    [Fact]
    public void FetchFirstPercentDropsTargetAccuracyAndApprox()
    {
        var s = Parse("SELECT ID FROM T ORDER BY ID FETCH APPROX FIRST 5 ROWS ONLY WITH TARGET ACCURACY 90 PERCENT");
        s.FetchFirstPercent(10m);
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY ID FETCH FIRST 10 PERCENT ROWS ONLY");
    }

    [Fact]
    public void ForUpdateOfAcceptsSchemaTableColumn()
    {
        var s = Sql.Select("ID").From("T").ForUpdateOf("HR.T.ID");
        RoundTrip.AssertStatement(s, "SELECT ID FROM T FOR UPDATE OF HR.T.ID");
    }

    [Fact]
    public void ForUpdateOfRefusesMoreThanThreeParts()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf("A.B.C.D"));
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(new ColumnReference { Parts = [Sql.Id("A"), Sql.Id("B"), Sql.Id("C"), Sql.Id("D")] }));
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(new ColumnReference { Parts = [] }));
    }

    [Fact]
    public void ForUpdateOfRefusesAnOuterJoinMarkerAndAnAttribute()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(new ColumnReference { Parts = [Sql.Id("A")], OuterJoin = true }));
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(new ColumnReference { Parts = [Sql.Id("C")], Attribute = "ROWCOUNT" }));
    }

    [Fact]
    public void ForUpdateOfRefusesAnEmptyQuotedPart()
    {
        var s = Parse("SELECT ID FROM T");
        AssertRefusedUnchanged<ArgumentException>(s, () => s.ForUpdateOf(new ColumnReference { Parts = [new Identifier { Value = "", Quoted = true }] }));
    }

    // ---- HAVING and FOR UPDATE refuse each other (ORA-01786 on 18, 21 and 23) ----

    [Fact]
    public void ForUpdateRefusesAParsedHaving()
    {
        var s = Parse("SELECT COUNT(*) FROM T HAVING COUNT(*) > 1");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.ForUpdate());
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.ForUpdateOf("ID"));
    }

    [Fact]
    public void ForUpdateRefusesABuiltHaving()
    {
        var s = Sql.Select(Sql.Func("COUNT", Sql.Col("ID")).As("N")).From("T")
            .Having(Sql.Func("COUNT", Sql.Col("ID")).Gt(Sql.Lit(1)));
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.ForUpdate());
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.ForUpdateOf("ID"));
    }

    [Fact]
    public void ForUpdateRefusesAHavingInsideParentheses()
    {
        var s = Parse("(SELECT COUNT(*) FROM T HAVING COUNT(*) > 1)");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.ForUpdate());
    }

    [Fact]
    public void HavingRefusesAStatementWithForUpdate()
    {
        var s = Parse("SELECT ID FROM T FOR UPDATE");
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.Having(Sql.Func("COUNT", Sql.Col("ID")).Gt(Sql.Lit(1))));
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.AndHaving(Sql.Func("COUNT", Sql.Col("ID")).Gt(Sql.Lit(1))));
        AssertRefusedUnchanged<InvalidOperationException>(s, () => s.OrHaving(Sql.Func("COUNT", Sql.Col("ID")).Gt(Sql.Lit(1))));
    }

    [Fact]
    public void ForUpdateStillAcceptsAQueryWithoutHaving()
    {
        var s = Parse("SELECT ID FROM T WHERE ID > 1");
        s.ForUpdate();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T WHERE ID > 1 FOR UPDATE");
    }

    // ---- Scenarios that combine the new methods with parsed SQL ----

    [Fact]
    public void FetchPercentWithTiesOnAParsedQuery()
    {
        var s = Parse("SELECT ID FROM T ORDER BY SAL");
        s.FetchFirstPercent(5m).WithTies();
        RoundTrip.AssertStatement(s, "SELECT ID FROM T ORDER BY SAL FETCH FIRST 5 PERCENT ROWS WITH TIES");
    }
}
