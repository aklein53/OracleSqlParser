using System.Globalization;
using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>The char and float overloads of <see cref="Sql.Lit(char)"/> and <see cref="Sql.Lit(float)"/>.</summary>
public class LiteralOverloadTests
{
    [Fact]
    public void CharIsAOneCharacterStringLiteral()
    {
        RoundTrip.AssertExpression(Sql.Lit('Y'), "'Y'");
        Assert.IsType<Literal>(Sql.Lit('Y'));
        Assert.Equal(LiteralKind.String, ((Literal)Sql.Lit('Y')).Kind);
    }

    [Fact]
    public void CharDoesNotPrintItsCodePoint() => Assert.NotEqual("89", Sql.Lit('Y').ToSql());

    [Fact]
    public void CharQuoteIsDoubled() => RoundTrip.AssertExpression(Sql.Lit('\''), "''''");

    [Fact]
    public void CharSpaceIsAStringLiteral() => RoundTrip.AssertExpression(Sql.Lit(' '), "' '");

    [Theory]
    [InlineData(0.1f, "0.1")]
    [InlineData(1.5f, "1.5")]
    [InlineData(100f, "100")]
    [InlineData(1e-5f, "1E-05")]
    public void FloatPrintsItsShortestRoundTripForm(float value, string printed) =>
        RoundTrip.AssertExpression(Sql.Lit(value), printed);

    [Fact]
    public void NegativeFloatIsAUnaryMinus()
    {
        var expr = Sql.Lit(-0.1f);
        Assert.IsType<UnaryExpression>(expr);
        RoundTrip.AssertExpression(expr, "-0.1");
    }

    [Fact]
    public void LargestFloatPrintsWithAnExponent()
    {
        var printed = Sql.Lit(float.MaxValue).ToSql();
        Assert.Equal(float.MaxValue.ToString("R", CultureInfo.InvariantCulture), printed);
        Assert.Contains("E+38", printed);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NaNAndInfinityAreRefused(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(value));

    [Fact]
    public void FloatPrintsWithInvariantCultureInGerman()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("0.1", Sql.Lit(0.1f).ToSql());
            Assert.Equal("-2.5", Sql.Lit(-2.5f).ToSql());
            Assert.Equal("0.1", Sql.Lit(0.1).ToSql());
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }
}
