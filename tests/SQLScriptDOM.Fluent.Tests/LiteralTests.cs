using System.Globalization;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>Every literal overload round-trips through the parser, including the edge cases of each type.</summary>
public class LiteralTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(42, "42")]
    [InlineData(-5, "-5")]
    [InlineData(int.MaxValue, "2147483647")]
    [InlineData(int.MinValue, "-2147483648")]
    public void IntLiteralsRoundTrip(int value, string sql) => RoundTrip.AssertExpression(Sql.Lit(value), sql);

    [Theory]
    [InlineData(42L, "42")]
    [InlineData(2147483648L, "2147483648")]
    [InlineData(9999999999L, "9999999999")]
    [InlineData(-9223372036854775807L, "-9223372036854775807")]
    [InlineData(long.MinValue, "-9223372036854775808")]
    public void LongLiteralsRoundTrip(long value, string sql) => RoundTrip.AssertExpression(Sql.Lit(value), sql);

    [Fact]
    public void LongOutsideIntRangeIsANumericLiteral()
    {
        Assert.IsType<NumericLiteral>(Sql.Lit(2147483648L));
        Assert.IsType<IntegerLiteral>(Sql.Lit(2147483647L));
    }

    [Theory]
    [InlineData("12.50", "12.50")]
    [InlineData("-1.5", "-1.5")]
    [InlineData("0.0001", "0.0001")]
    public void DecimalLiteralsRoundTrip(string value, string sql) =>
        RoundTrip.AssertExpression(Sql.Lit(decimal.Parse(value, CultureInfo.InvariantCulture)), sql);

    [Theory]
    [InlineData(1.5, "1.5E0")]
    [InlineData(0.1, "1E-1")]
    [InlineData(100.0, "1E2")]
    [InlineData(-2.5, "-2.5E0")]
    [InlineData(1e20, "1E20")]
    [InlineData(0.0, "0E0")]
    public void DoubleLiteralsAreWrittenAsRealLiterals(double value, string sql)
    {
        RoundTrip.AssertExpression(Sql.Lit(value), sql);
    }

    [Fact]
    public void DoubleAndFloatUseScientificNotation()
    {
        RoundTrip.AssertExpression(Sql.Lit(0.5f), "5E-1");
        RoundTrip.AssertExpression(Sql.Lit(-0.1f), "-1E-1");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NonFiniteDoubleIsRefused(double value) => Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(value));

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void NonFiniteFloatIsRefused(float value) => Assert.Throws<ArgumentOutOfRangeException>(() => Sql.Lit(value));

    [Theory]
    [InlineData("abc", "'abc'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("", "''")]
    public void StringLiteralsDoubleTheirQuotes(string value, string sql) => RoundTrip.AssertExpression(Sql.Lit(value), sql);

    [Fact]
    public void NullStringIsRefused() => Assert.Throws<ArgumentNullException>(() => Sql.Lit((string)null!));

    [Fact]
    public void CharLiteralIsOneCharacterString()
    {
        RoundTrip.AssertExpression(Sql.Lit('x'), "'x'");
        RoundTrip.AssertExpression(Sql.Lit('\''), "''''");
    }

    [Fact]
    public void NationalStringPrintsWithN()
    {
        RoundTrip.AssertExpression(Sql.LitN("Zürich"), "N'Zürich'");
        RoundTrip.AssertExpression(Sql.LitN("it's"), "N'it''s'");
    }

    [Fact]
    public void DateOnlyIsAnIsoCast()
    {
        RoundTrip.AssertExpression(Sql.Lit(new DateOnly(2024, 3, 15)), "CAST ('2024-03-15' AS DATE)");
    }

    [Fact]
    public void DateTimeIsAnIsoDatetime2()
    {
        RoundTrip.AssertExpression(Sql.Lit(new DateTime(2024, 3, 15, 14, 30, 0)), "CAST ('2024-03-15T14:30:00' AS DATETIME2)");
    }

    [Fact]
    public void DateTimeKeepsFractionalSeconds()
    {
        RoundTrip.AssertExpression(Sql.Lit(new DateTime(2024, 3, 15, 14, 30, 0, 123)), "CAST ('2024-03-15T14:30:00.1230000' AS DATETIME2)");
    }

    [Fact]
    public void DateTimeOffsetKeepsItsOffset()
    {
        RoundTrip.AssertExpression(
            Sql.Lit(new DateTimeOffset(2024, 3, 15, 14, 30, 0, TimeSpan.FromHours(1))),
            "CAST ('2024-03-15T14:30:00+01:00' AS DATETIMEOFFSET)");
    }

    [Fact]
    public void NullPrintsAsNullLiteral()
    {
        RoundTrip.AssertExpression(Sql.Null, "NULL");
        Assert.IsType<NullLiteral>(Sql.Null);
    }

    [Fact]
    public void ScientificHelperWritesFirstDigitBeforeThePoint()
    {
        Assert.Equal("1.23456E2", Sql.Scientific("123.456"));
        Assert.Equal("1E-5", Sql.Scientific("1E-05"));
        Assert.Equal("1.5E300", Sql.Scientific("1.5E+300"));
        Assert.Equal("0E0", Sql.Scientific("0"));
        Assert.Equal("1E-3", Sql.Scientific("0.001"));
    }

    [Theory]
    [InlineData(12, "12")]
    [InlineData(0, "0")]
    [InlineData(-3, "-3")]
    public void DecimalWithNoFractionIsAnIntegerLiteral(int whole, string sql)
    {
        RoundTrip.AssertExpression(Sql.Lit((decimal)whole), sql);
        Assert.IsType<IntegerLiteral>(whole < 0 ? ((UnaryExpression)Sql.Lit((decimal)whole)).Expression : Sql.Lit((decimal)whole));
    }

    [Fact]
    public void DecimalTooLargeForIntIsANumericLiteral()
    {
        RoundTrip.AssertExpression(Sql.Lit(100000000000000000000m), "100000000000000000000");
        RoundTrip.AssertExpression(Sql.Lit(99999999999999999999m), "99999999999999999999");
    }

    [Fact]
    public void StringLongerThan8000CharactersIsALargeObjectLiteral()
    {
        var text = new string('x', 8001);
        var literal = Sql.Lit(text);
        Assert.True(literal.IsLargeObject);
        Assert.True(FragmentComparer.StructurallyEqual(literal, new TSql170Parser(true).ParseExpression(new StringReader(literal.ToSql()), out _)));
        Assert.False(Sql.Lit(new string('x', 8000)).IsLargeObject);
    }

    [Fact]
    public void LongNationalStringRoundTrips()
    {
        var literal = Sql.LitN(new string('x', 8001));
        Assert.True(FragmentComparer.StructurallyEqual(literal, new TSql170Parser(true).ParseExpression(new StringReader(literal.ToSql()), out _)));
    }
}
