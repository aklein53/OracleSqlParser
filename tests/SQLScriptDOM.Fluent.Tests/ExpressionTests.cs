using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

public class ExpressionTests
{
    private static ScalarExpression A => Sql.Col("a");
    private static ScalarExpression B => Sql.Col("b");
    private static ScalarExpression C => Sql.Col("c");

    [Fact]
    public void ComparisonsRoundTrip()
    {
        RoundTrip.AssertCondition(A.Eq(B), "a = b");
        RoundTrip.AssertCondition(A.Ne(B), "a <> b");
        RoundTrip.AssertCondition(A.Lt(B), "a < b");
        RoundTrip.AssertCondition(A.Le(B), "a <= b");
        RoundTrip.AssertCondition(A.Gt(B), "a > b");
        RoundTrip.AssertCondition(A.Ge(B), "a >= b");
    }

    [Fact]
    public void PredicatesRoundTrip()
    {
        RoundTrip.AssertCondition(A.Like(Sql.Lit("x%")), "a LIKE 'x%'");
        RoundTrip.AssertCondition(A.NotLike(Sql.Lit("x%")), "a NOT LIKE 'x%'");
        RoundTrip.AssertCondition(A.Between(Sql.Lit(1), Sql.Lit(2)), "a BETWEEN 1 AND 2");
        RoundTrip.AssertCondition(A.In(Sql.Lit(1), Sql.Lit(2)), "a IN (1, 2)");
        RoundTrip.AssertCondition(A.NotIn(Sql.Lit(1)), "a NOT IN (1)");
        RoundTrip.AssertCondition(A.IsNull(), "a IS NULL");
        RoundTrip.AssertCondition(A.IsNotNull(), "a IS NOT NULL");
    }

    [Fact]
    public void InAcceptsAQueryAsItsList()
    {
        RoundTrip.AssertCondition(A.In(Sql.Select("b").From("u")), "a IN (SELECT b\n      FROM   u)");
    }

    [Fact]
    public void EmptyInListIsRefused()
    {
        Assert.Throws<ArgumentException>(() => A.In());
        Assert.Throws<ArgumentException>(() => A.NotIn());
    }

    [Fact]
    public void ArithmeticRoundTrips()
    {
        RoundTrip.AssertExpression(A.Plus(B), "a + b");
        RoundTrip.AssertExpression(A.Minus(B), "a - b");
        RoundTrip.AssertExpression(A.Times(B), "a * b");
        RoundTrip.AssertExpression(A.DividedBy(B), "a / b");
    }

    [Fact]
    public void BooleanOperatorsRoundTrip()
    {
        RoundTrip.AssertCondition(A.Eq(B).And(B.Eq(C)), "a = b\nAND b = c");
        RoundTrip.AssertCondition(A.IsNull().Or(B.IsNotNull()), "a IS NULL\nOR b IS NOT NULL");
        RoundTrip.AssertCondition(A.Eq(B).Not(), "NOT a = b");
    }

    [Fact]
    public void OrInsideAndIsParenthesized()
    {
        RoundTrip.AssertCondition(
            A.Eq(Sql.Lit(1)).Or(B.Eq(Sql.Lit(2))).And(C.Eq(Sql.Lit(3))),
            "(a = 1\n OR b = 2)\nAND c = 3");
    }

    [Fact]
    public void RightOperandOfSameMinusIsParenthesized()
    {
        RoundTrip.AssertExpression(A.Minus(B.Minus(C)), "a - (b - c)");
    }

    [Fact]
    public void LeftOperandOfSameMinusIsNotParenthesized()
    {
        RoundTrip.AssertExpression(A.Minus(B).Minus(C), "a - b - c");
    }

    [Fact]
    public void LowerPrecedenceOperandOfTimesIsParenthesized()
    {
        RoundTrip.AssertExpression(A.Plus(B).Times(C), "(a + b) * c");
    }

    [Fact]
    public void RightAndUnderOrIsNotParenthesized()
    {
        RoundTrip.AssertCondition(A.Eq(Sql.Lit(1)).Or(B.Eq(Sql.Lit(2)).And(C.Eq(Sql.Lit(3)))), "a = 1\nOR b = 2\n   AND c = 3");
    }

    [Fact]
    public void NotOverAndIsParenthesized()
    {
        RoundTrip.AssertCondition(A.Eq(Sql.Lit(1)).And(B.Eq(Sql.Lit(2))).Not(), "NOT (a = 1\n     AND b = 2)");
    }

    [Fact]
    public void UnaryMinusOverASumIsParenthesized()
    {
        RoundTrip.AssertExpression(Sql.Lit(-1).Plus(B), "-1 + b");
        RoundTrip.AssertExpression(Sql.Lit(1).Plus(B).Times(Sql.Lit(-1)), "(1 + b) * -1");
    }

    /// <summary>Every pair of binary operators, grouped both ways, is checked by the builder's round-trip check. Nothing here is hand-written text.</summary>
    [Fact]
    public void EveryPairOfArithmeticOperatorsRoundTripBothGroupings()
    {
        Func<ScalarExpression, ScalarExpression, ScalarExpression>[] ops =
        [
            (x, y) => x.Plus(y),
            (x, y) => x.Minus(y),
            (x, y) => x.Times(y),
            (x, y) => x.DividedBy(y),
        ];
        foreach (var outer in ops)
        {
            foreach (var inner in ops)
            {
                outer(inner(A, B), C).Validate();
                outer(A, inner(B, C)).Validate();
                outer(inner(A, B), inner(B, C)).Validate();
            }
        }
    }

    [Fact]
    public void EveryPairOfBooleanOperatorsRoundTripBothGroupings()
    {
        Func<BooleanExpression, BooleanExpression, BooleanExpression>[] ops =
        [
            (x, y) => x.And(y),
            (x, y) => x.Or(y),
        ];
        var atoms = new BooleanExpression[] { A.Eq(B), B.IsNull(), C.Eq(Sql.Lit(1)).Not() };
        foreach (var outer in ops)
        {
            foreach (var inner in ops)
            {
                outer(inner(atoms[0], atoms[1]), atoms[2]).Validate();
                outer(atoms[0], inner(atoms[1], atoms[2])).Validate();
                outer(inner(atoms[0], atoms[1]), inner(atoms[1], atoms[2])).Validate();
                outer(atoms[0], inner(atoms[1], atoms[2]).Not()).Validate();
            }
        }
    }

    [Fact]
    public void AsBuildsAnAliasedSelectItem()
    {
        var item = A.Plus(Sql.Lit(1)).As("total");
        Assert.Equal("a + 1 AS total", RoundTrip.Print(item).Trim());
    }

    [Fact]
    public void FuncBuildsAFunctionCall()
    {
        RoundTrip.AssertExpression(Sql.Func("MAX", A), "MAX(a)");
        RoundTrip.AssertExpression(Sql.Func("GETDATE"), "GETDATE()");
        RoundTrip.AssertExpression(Sql.Func("ISNULL", A, Sql.Lit(0)), "ISNULL(a, 0)");
    }

    [Fact]
    public void CoalesceNullIfLeftAndRightBuildTheirOwnNodes()
    {
        Assert.IsType<CoalesceExpression>(Sql.Func("COALESCE", A, B));
        Assert.IsType<NullIfExpression>(Sql.Func("NULLIF", A, B));
        Assert.IsType<LeftFunctionCall>(Sql.Func("LEFT", A, Sql.Lit(2)));
        Assert.IsType<RightFunctionCall>(Sql.Func("RIGHT", A, Sql.Lit(2)));
        RoundTrip.AssertExpression(Sql.Func("COALESCE", A, B, Sql.Lit(0)), "COALESCE (a, b, 0)");
        RoundTrip.AssertExpression(Sql.Func("NULLIF", A, Sql.Lit(0)), "NULLIF (a, 0)");
        RoundTrip.AssertExpression(Sql.Func("LEFT", A, Sql.Lit(2)), "LEFT(a, 2)");
        RoundTrip.AssertExpression(Sql.Func("RIGHT", A, Sql.Lit(2)), "RIGHT(a, 2)");
    }

    [Theory]
    [InlineData("CAST")]
    [InlineData("convert")]
    [InlineData("TRY_CAST")]
    [InlineData("TRY_CONVERT")]
    [InlineData("PARSE")]
    [InlineData("TRY_PARSE")]
    [InlineData("IIF")]
    public void SpecialisedFunctionNamesAreRefusedByFunc(string name)
    {
        var ex = Assert.Throws<ArgumentException>(() => Sql.Func(name, A));
        Assert.Contains("Sql.Expr", ex.Message);
    }

    [Fact]
    public void CoalesceAndNullIfRefuseTheWrongArgumentCount()
    {
        Assert.Throws<ArgumentException>(() => Sql.Func("COALESCE", A));
        Assert.Throws<ArgumentException>(() => Sql.Func("NULLIF", A));
        Assert.Throws<ArgumentException>(() => Sql.Func("LEFT", A));
    }

    [Fact]
    public void FuncRefusesAReservedOrBadName()
    {
        Assert.Throws<ArgumentException>(() => Sql.Func("select", A));
        Assert.Throws<ArgumentException>(() => Sql.Func("dbo.select", A));
        Assert.Throws<ArgumentNullException>(() => Sql.Func("MAX", null!));
    }

    [Fact]
    public void CountStarRoundTrips()
    {
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()), "COUNT(*)");
    }

    [Fact]
    public void DistinctMarksTheCall()
    {
        RoundTrip.AssertExpression(Sql.Func("COUNT", A).Distinct(), "COUNT(DISTINCT a)");
    }

    [Fact]
    public void DistinctRefusesANonCall()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Func("COALESCE", A, B).Distinct());
    }

    [Fact]
    public void OverWithAWindowRoundTrips()
    {
        RoundTrip.AssertExpression(
            Sql.Func("ROW_NUMBER").Over(Sql.Window().PartitionBy("a").OrderByDesc("b")),
            "ROW_NUMBER() OVER (PARTITION BY a ORDER BY b DESC)");
        RoundTrip.AssertExpression(Sql.Func("COUNT", Sql.Star()).Over(Sql.Window()), "COUNT(*) OVER ()");
    }

    [Fact]
    public void CaseBuildsASearchedCase()
    {
        RoundTrip.AssertExpression(
            Sql.Case().When(A.Eq(Sql.Lit(1)), Sql.Lit(2)).Else(Sql.Lit(3)).End(),
            "CASE WHEN a = 1 THEN 2 ELSE 3 END");
    }

    [Fact]
    public void CaseBuilderConvertsToAnExpressionAsAnIndependentCopy()
    {
        var builder = Sql.Case().When(A.Eq(Sql.Lit(1)), Sql.Lit(2));
        ScalarExpression first = builder;
        ScalarExpression second = builder;
        Assert.False(ReferenceEquals(first, second));
        Assert.False(ReferenceEquals(((SearchedCaseExpression)first).WhenClauses[0], ((SearchedCaseExpression)second).WhenClauses[0]));
        Assert.True(FragmentComparer.StructurallyEqual(first, second));
    }

    [Fact]
    public void CaseWithoutWhenIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Sql.Case().End());
        Assert.Throws<InvalidOperationException>(() => Sql.Func("MAX", Sql.Case()));
    }

    [Fact]
    public void SubqueryAndExistsRoundTrip()
    {
        RoundTrip.AssertExpression(Sql.Subquery(Sql.Select("b").From("u")), "(SELECT b\n FROM   u)");
        RoundTrip.AssertCondition(Sql.Exists(Sql.Select("b").From("u")), "EXISTS (SELECT b\n        FROM   u)");
    }

    [Fact]
    public void SubqueryRefusesAWithClause()
    {
        var query = Sql.Select("b").From("c").With("c", Sql.Select("b").From("u"));
        Assert.Throws<ArgumentException>(() => Sql.Subquery(query));
        Assert.Throws<ArgumentException>(() => Sql.Exists(query));
        Assert.Throws<ArgumentException>(() => A.In(query));
    }

    [Fact]
    public void ExprParsesAScalarExpression()
    {
        var parsed = Sql.Expr("GREATEST(a, b)");
        Assert.IsType<FunctionCall>(parsed);
        RoundTrip.AssertExpression(parsed, "GREATEST(a, b)");
    }

    [Fact]
    public void ExprRefusesText()
    {
        Assert.Throws<ArgumentException>(() => Sql.Expr("a = = b"));
        Assert.Throws<ArgumentException>(() => Sql.Expr("SELECT 1"));
        Assert.Throws<ArgumentNullException>(() => Sql.Expr(null!));
    }

    [Fact]
    public void NullOperandsAreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => A.Eq(null!));
        Assert.Throws<ArgumentNullException>(() => ((ScalarExpression)null!).Eq(A));
        Assert.Throws<ArgumentNullException>(() => A.Between(null!, B));
        Assert.Throws<ArgumentNullException>(() => ((BooleanExpression)null!).Not());
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("1; SELECT 2")]
    [InlineData("a = 1")]
    public void ExprRefusesTextThatIsNotOneScalarExpression(string sql)
    {
        Assert.Throws<ArgumentException>(() => Sql.Expr(sql));
    }

    [Fact]
    public void NegateKeepsItsGrouping()
    {
        RoundTrip.AssertExpression(Sql.Col("a").Negate(), "-a");
        RoundTrip.AssertExpression(Sql.Col("a").Plus(Sql.Col("b")).Negate(), "-(a + b)");
        RoundTrip.AssertExpression(Sql.Col("a").Negate().Negate(), "-(-a)");
    }

    [Fact]
    public void DistinctAndOverCannotBeCombined()
    {
        var call = Sql.Func("COUNT", Sql.Col("a"));
        Assert.Throws<InvalidOperationException>(() => call.Over().Distinct());
        var windowed = Sql.Func("COUNT", Sql.Col("a")).Over();
        Assert.Throws<InvalidOperationException>(() => windowed.Distinct());
        Assert.Throws<InvalidOperationException>(() => Sql.Func("COUNT", Sql.Col("a")).Distinct().Over());
    }
}
