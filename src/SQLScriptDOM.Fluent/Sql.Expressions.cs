using System.Globalization;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Literal factories. A negative number is a unary minus over a positive literal, as ScriptDom's parser builds it.</summary>
public static partial class Sql
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>The longest character literal the parser reads as a plain string; a longer one is a large object.</summary>
    private const int MaxVarcharLiteral = 8000;

    /// <summary>An integer literal such as <c>42</c>. A negative value is a unary minus over the literal.</summary>
    /// <param name="value">The value.</param>
    /// <returns>An <see cref="IntegerLiteral"/>, or a <see cref="NumericLiteral"/> when the magnitude is outside the int range, as the parser reads it.</returns>
    public static ScalarExpression Lit(int value) => IntegerOf(value.ToString(Invariant));

    /// <summary>An integer literal such as <c>9999999999</c>. A negative value is a unary minus over the literal.</summary>
    /// <param name="value">The value.</param>
    /// <returns>An <see cref="IntegerLiteral"/> when the magnitude fits in int, otherwise a <see cref="NumericLiteral"/>, as the parser reads it.</returns>
    public static ScalarExpression Lit(long value) => IntegerOf(value.ToString(Invariant));

    /// <summary>A decimal literal such as <c>12.50</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="NumericLiteral"/>, or a unary minus over one.</returns>
    public static ScalarExpression Lit(decimal value)
    {
        // A decimal with no fraction, such as 12m, is read back as an integer literal, so it is built as one.
        var text = value.ToString(Invariant);
        if (!text.Contains('.')) return IntegerOf(text);
        return text.StartsWith('-') ? Negated(new NumericLiteral { Value = text[1..] }) : new NumericLiteral { Value = text };
    }

    /// <summary>
    /// A floating-point literal such as <c>1.5E0</c>. T-SQL reads <c>0.1</c> as a numeric literal, so the value is written in scientific
    /// notation, which the parser reads back as a real literal.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="RealLiteral"/>, or a unary minus over one.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN or infinite, which has no SQL literal.</exception>
    public static ScalarExpression Lit(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "NaN and infinity have no SQL number literal.");
        RejectSubnormal(value, nameof(value));
        return RealOf(Math.Abs(value).ToString("R", Invariant), value < 0);
    }

    /// <summary>A floating-point literal, written as <see cref="Lit(double)"/> writes a double.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="RealLiteral"/>, or a unary minus over one.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN or infinite, which has no SQL literal.</exception>
    public static ScalarExpression Lit(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "NaN and infinity have no SQL number literal.");
        RejectSubnormal(value, nameof(value));
        return RealOf(Math.Abs(value).ToString("R", Invariant), value < 0);
    }

    /// <summary>A character string literal such as <c>'abc'</c>. A single quote in the value is doubled when printed.</summary>
    /// <param name="value">The text. It is not SQL.</param>
    /// <returns>A new <see cref="StringLiteral"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static StringLiteral Lit(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        // The parser reads a literal longer than 8000 characters as a large-object (varchar(max)) literal.
        return new StringLiteral { Value = value, IsNational = false, IsLargeObject = value.Length > MaxVarcharLiteral };
    }

    /// <summary>A one-character string literal.</summary>
    /// <param name="value">The character.</param>
    /// <returns>A new <see cref="StringLiteral"/>.</returns>
    public static StringLiteral Lit(char value) => new() { Value = value.ToString(), IsNational = false, IsLargeObject = false };

    /// <summary>A Unicode string literal such as <c>N'Zürich'</c>, for <c>nvarchar</c> values.</summary>
    /// <param name="value">The text. It is not SQL.</param>
    /// <returns>A new <see cref="StringLiteral"/> that prints with the <c>N</c> prefix.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static StringLiteral LitN(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new StringLiteral { Value = value, IsNational = true, IsLargeObject = value.Length > MaxVarcharLiteral };
    }

    /// <summary>A date, as <c>CAST('2024-03-15' AS date)</c>. The text is ISO, so it does not depend on language or DATEFORMAT.</summary>
    /// <param name="value">The date.</param>
    /// <returns>A new <see cref="CastCall"/>.</returns>
    public static ScalarExpression Lit(DateOnly value) =>
        Cast(value.ToString("yyyy-MM-dd", Invariant), SqlDataTypeOption.Date, "date");

    /// <summary>A date and time, as <c>CAST('2024-03-15T14:30:00' AS datetime2)</c>, with fractional seconds when there are any.</summary>
    /// <param name="value">The value. Its kind is not used.</param>
    /// <returns>A new <see cref="CastCall"/>.</returns>
    public static ScalarExpression Lit(DateTime value) =>
        Cast(value.ToString("yyyy-MM-dd'T'HH:mm:ss", Invariant) + Fraction(value.Ticks), SqlDataTypeOption.DateTime2, "datetime2");

    /// <summary>A date, time and offset, as <c>CAST('2024-03-15T14:30:00+01:00' AS datetimeoffset)</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A new <see cref="CastCall"/>.</returns>
    public static ScalarExpression Lit(DateTimeOffset value) =>
        Cast(value.ToString("yyyy-MM-dd'T'HH:mm:ss", Invariant) + Fraction(value.Ticks) + value.ToString("zzz", Invariant),
            SqlDataTypeOption.DateTimeOffset, "datetimeoffset");

    private static ScalarExpression IntegerOf(string text)
    {
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..] : text;
        // The parser reads an integer as an IntegerLiteral only when it fits in int, and as a NumericLiteral otherwise.
        var fitsInt = digits.Length <= 10 && ulong.TryParse(digits, NumberStyles.None, Invariant, out var magnitude) && magnitude <= int.MaxValue;
        ScalarExpression literal = fitsInt ? new IntegerLiteral { Value = digits } : new NumericLiteral { Value = digits };
        return negative ? Negated(literal) : literal;
    }

    private static ScalarExpression RealOf(string roundTrip, bool negative)
    {
        var literal = new RealLiteral { Value = Scientific(roundTrip) };
        return negative ? Negated(literal) : literal;
    }

    /// <summary>
    /// SQL Server reads a non-zero value below the smallest normal double as 0, so such a literal would not mean the value it was given.
    /// </summary>
    private static void RejectSubnormal(double value, string paramName)
    {
        if (value != 0 && Math.Abs(value) < 2.2250738585072014E-308)
            throw new ArgumentOutOfRangeException(paramName, value, "A non-zero value below the smallest normal double reads back as 0 in SQL Server.");
    }

    private static ScalarExpression Negated(ScalarExpression operand) =>
        new UnaryExpression { UnaryExpressionType = UnaryExpressionType.Negative, Expression = operand };

    private static CastCall Cast(string text, SqlDataTypeOption option, string typeName)
    {
        var name = new SchemaObjectName();
        name.Identifiers.Add(new Identifier { Value = typeName, QuoteType = QuoteType.NotQuoted });
        return new CastCall
        {
            Parameter = new StringLiteral { Value = text, IsNational = false, IsLargeObject = false },
            DataType = new SqlDataTypeReference { SqlDataTypeOption = option, Name = name },
        };
    }

    /// <summary>The fractional seconds of a tick count, as <c>.fffffff</c>, or empty when there are none.</summary>
    private static string Fraction(long ticks)
    {
        var fraction = ticks % TimeSpan.TicksPerSecond;
        return fraction == 0 ? "" : "." + fraction.ToString("D7", Invariant);
    }

    /// <summary>
    /// Rewrites a non-negative number from <c>R</c> format as scientific notation with the first digit before the point, such as
    /// <c>0.1</c> as <c>1E-1</c> and <c>123.456</c> as <c>1.23456E2</c>. Zero is <c>0E0</c>.
    /// </summary>
    internal static string Scientific(string roundTrip)
    {
        var exponent = 0;
        var mantissa = roundTrip;
        var e = roundTrip.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(roundTrip[(e + 1)..], Invariant);
            mantissa = roundTrip[..e];
        }

        var dot = mantissa.IndexOf('.');
        var integerPart = dot < 0 ? mantissa : mantissa[..dot];
        var fractionPart = dot < 0 ? "" : mantissa[(dot + 1)..];
        var digits = integerPart + fractionPart;
        var leadingZeros = 0;
        while (leadingZeros < digits.Length - 1 && digits[leadingZeros] == '0') leadingZeros++;
        exponent += integerPart.Length - leadingZeros - 1;
        digits = digits[leadingZeros..].TrimEnd('0');
        if (digits.Length == 0) return "0E0";
        var text = digits.Length == 1 ? digits : digits[..1] + "." + digits[1..];
        return text + "E" + exponent.ToString(Invariant);
    }
}
