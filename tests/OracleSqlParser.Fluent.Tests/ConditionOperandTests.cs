using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>Oracle 19c has no boolean operands, so Fluent's operators refuse a condition used as an operand.</summary>
public class ConditionOperandTests
{
    private static Expression A => Sql.Col("a");
    private static Expression B => Sql.Col("b");
    private static Expression C => Sql.Col("c");

    [Fact]
    public void ComparisonOfAComparisonThrows() => Assert.Throws<ArgumentException>(() => A.Eq(B).Eq(C));

    [Fact]
    public void ParenthesizedComparisonAsLeftOperandThrows()
    {
        var grouped = new ParenthesizedExpression { Inner = A.Eq(B) };
        Assert.Throws<ArgumentException>(() => grouped.Eq(C));
    }

    [Fact]
    public void ComparisonAsRightOperandThrows() => Assert.Throws<ArgumentException>(() => A.Lt(B.Eq(C)));

    [Fact]
    public void IsNullOfIsNullThrows() => Assert.Throws<ArgumentException>(() => A.IsNull().IsNull());

    [Fact]
    public void BetweenOfBetweenThrows() =>
        Assert.Throws<ArgumentException>(() => A.Between(Sql.Lit(1), Sql.Lit(2)).Between(Sql.Lit(1), Sql.Lit(2)));

    [Fact]
    public void LikeOfComparisonThrows() => Assert.Throws<ArgumentException>(() => A.Eq(B).Like(Sql.Lit("x")));

    [Fact]
    public void InOfComparisonThrows() => Assert.Throws<ArgumentException>(() => A.Eq(B).In(Sql.Lit(1)));

    [Fact]
    public void ConditionInTheValueListThrows() => Assert.Throws<ArgumentException>(() => A.In(Sql.Lit(1), B.Eq(C)));

    [Fact]
    public void ConditionAsBetweenBoundThrows() =>
        Assert.Throws<ArgumentException>(() => A.Between(B.IsNull(), Sql.Lit(2)));

    [Fact]
    public void ConditionAsLikePatternThrows() => Assert.Throws<ArgumentException>(() => A.Like(B.IsNotNull()));

    [Fact]
    public void ArithmeticOverAComparisonThrows()
    {
        Assert.Throws<ArgumentException>(() => A.Eq(B).Plus(Sql.Lit(1)));
        Assert.Throws<ArgumentException>(() => Sql.Lit(1).Minus(A.Eq(B)));
        Assert.Throws<ArgumentException>(() => A.Eq(B).Times(Sql.Lit(1)));
        Assert.Throws<ArgumentException>(() => Sql.Lit(1).DividedBy(A.Eq(B)));
        Assert.Throws<ArgumentException>(() => A.Eq(B).Concat(Sql.Lit("x")));
        Assert.Throws<ArgumentException>(() => A.Eq(B).Negate());
    }

    [Fact]
    public void ArithmeticOverAnExistsOrLikeThrows()
    {
        var exists = Sql.Exists(Sql.Select(Sql.Lit(1)).From("t"));
        Assert.Throws<ArgumentException>(() => exists.Concat(Sql.Lit("x")));
        Assert.Throws<ArgumentException>(() => A.Like(Sql.Lit("x")).Plus(Sql.Lit(1)));
    }

    [Fact]
    public void AndOrAndNotStillTakeConditions()
    {
        RoundTrip.AssertExpression(A.Eq(B).And(B.Eq(C)), "a = b AND b = c");
        RoundTrip.AssertExpression(A.IsNull().Or(B.IsNotNull()), "a IS NULL OR b IS NOT NULL");
        RoundTrip.AssertExpression(A.Eq(B).Not(), "NOT a = b");
    }

    [Fact]
    public void CaseWhenTakesACondition()
    {
        RoundTrip.AssertExpression(
            Sql.Case().When(A.Eq(B), Sql.Lit(1)).Else(Sql.Lit(0)).End(),
            "CASE WHEN a = b THEN 1 ELSE 0 END");
        RoundTrip.AssertExpression(
            Sql.Case().When(A.IsNull(), Sql.Lit(1)).End(),
            "CASE WHEN a IS NULL THEN 1 END");
    }

    [Fact]
    public void ConditionAsValueFromCaseIsAllowedInAComparison()
    {
        var asValue = Sql.Case().When(A.Eq(B), Sql.Lit(1)).Else(Sql.Lit(0)).End();
        RoundTrip.AssertExpression(asValue.Eq(Sql.Lit(1)), "CASE WHEN a = b THEN 1 ELSE 0 END = 1");
    }

    [Fact]
    public void ValuesThatAreNotConditionsStillWork()
    {
        RoundTrip.AssertExpression(A.Plus(B).Times(Sql.Lit(2)).Eq(C), "(a + b) * 2 = c");
        RoundTrip.AssertExpression(A.Between(Sql.Lit(1), Sql.Lit(2)).And(B.IsNull()), "a BETWEEN 1 AND 2 AND b IS NULL");
        RoundTrip.AssertExpression(A.Like(Sql.Lit("x%")).Not(), "NOT a LIKE 'x%'");
        RoundTrip.AssertExpression(A.Concat(B).Eq(Sql.Lit("ab")), "a || b = 'ab'");
    }
}
