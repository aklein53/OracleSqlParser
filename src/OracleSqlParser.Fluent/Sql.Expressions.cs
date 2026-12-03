using System.Globalization;

namespace OracleSqlParser.Fluent;

public static partial class Sql
{
    /// <summary>
    /// Unquoted names the parser routes to a special form, so <see cref="Func"/> refuses them. The first group is routed
    /// when followed by <c>(</c> or in a fixed position; SOME, ANY and ALL are routed after a comparison operator; PRIOR and
    /// CONNECT_BY_ROOT are unary operators in any position.
    /// </summary>
    private static readonly HashSet<string> SpecialFormNames = new(StringComparer.Ordinal)
    {
        "CAST", "XMLCAST", "TREAT", "VALIDATE_CONVERSION", "XMLSERIALIZE", "EXTRACT", "TRIM", "CASE", "CURSOR", "EXISTS",
        "NULL", "DEFAULT", "SOME", "ANY", "ALL", "PRIOR", "CONNECT_BY_ROOT",
    };

    /// <summary>
    /// Unquoted pseudo-columns from the core README. Oracle reads them as columns, never as functions, so <c>SYSDATE()</c> is
    /// invalid; <see cref="Func"/> refuses them for any argument count, and <see cref="Col(string)"/> builds them.
    /// </summary>
    private static readonly HashSet<string> PseudoColumnNames = new(StringComparer.Ordinal)
    {
        "SYSDATE", "SYSTIMESTAMP", "CURRENT_DATE", "CURRENT_TIMESTAMP", "LOCALTIMESTAMP", "DBTIMEZONE", "SESSIONTIMEZONE",
        "USER", "UID", "ROWNUM", "ROWID", "ORA_ROWSCN", "LEVEL",
    };

    /// <summary>A bind variable such as <c>:min</c>. The name may be given with or without the leading colon.</summary>
    /// <param name="name">The bind name, such as <c>min</c> or <c>:min</c>, or a quoted name such as <c>"my name"</c>.</param>
    /// <returns>A new <see cref="BindVariable"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a bind name, or it is an unquoted reserved word such as <c>date</c>, which Oracle rejects as a bind name
    /// (ORA-01745). Quote it, as <c>"date"</c>, to use it.
    /// </exception>
    public static BindVariable Bind(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = name.Trim();
        var text = trimmed.StartsWith(':') ? trimmed : ":" + trimmed;
        if (text.Length == 1) throw new ArgumentException("A bind name is required.", nameof(name));
        Names.RejectComments(text, name, nameof(name));
        Expression parsed;
        try
        {
            parsed = SqlParser.ParseExpression(text);
        }
        catch (ParseException ex)
        {
            throw new ArgumentException($"'{name}' is not a valid bind name: {ex.Message}", nameof(name));
        }
        if (parsed is not BindVariable bind || parsed.Start != 0 || parsed.End != text.Length)
            throw new ArgumentException($"'{name}' is not a bind name.", nameof(name));
        if (bind.Name.Length == 0)
            throw new ArgumentException($"'{name}' has an empty bind name.", nameof(name));
        if (!bind.Quoted && bind.Name.Contains('.'))
            throw new ArgumentException($"'{name}' is a dotted bind name, which Oracle does not allow.", nameof(name));
        if (!bind.Quoted && ReservedWords.IsReserved(new Identifier { Value = bind.Name.ToUpperInvariant() }))
            throw new ArgumentException(
                $"'{name}' is a reserved word, which Oracle rejects as an unquoted bind name (ORA-01745). Quote it (:\"{bind.Name.ToUpperInvariant()}\") to use it.",
                nameof(name));
        return new BindVariable { Name = bind.Name, Quoted = bind.Quoted };
    }

    /// <summary>An integer literal. A negative value becomes a unary minus over a literal, as the parser reads it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="Literal"/>, or a <see cref="UnaryExpression"/> for a negative value.</returns>
    public static Expression Lit(int value) => Number(value.ToString(CultureInfo.InvariantCulture));

    /// <summary>A 64-bit integer literal. A negative value becomes a unary minus over a literal, as the parser reads it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="Literal"/>, or a <see cref="UnaryExpression"/> for a negative value.</returns>
    public static Expression Lit(long value) => Number(value.ToString(CultureInfo.InvariantCulture));

    /// <summary>A decimal literal, printed with invariant-culture formatting. A negative value becomes a unary minus.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A <see cref="Literal"/>, or a <see cref="UnaryExpression"/> for a negative value.</returns>
    public static Expression Lit(decimal value) => Number(value.ToString(CultureInfo.InvariantCulture));

    /// <summary>A floating-point literal, printed with invariant-culture round-trip formatting. A negative value becomes a unary minus.</summary>
    /// <param name="value">The value. NaN and infinities have no SQL literal, and neither does a magnitude of 1E126 or more.</param>
    /// <returns>A <see cref="Literal"/>, or a <see cref="UnaryExpression"/> for a negative value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The value is NaN or infinite, or its magnitude is 1E126 or more: Oracle NUMBER literals stop just below 1E126, and
    /// Oracle rejects 1E126 with ORA-01426. Values below 1E-130 in magnitude are accepted, since Oracle rounds them to zero.
    /// </exception>
    public static Expression Lit(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "NaN and infinity have no SQL number literal.");
        if (Math.Abs(value) >= MaxNumberLiteralMagnitude)
            throw new ArgumentOutOfRangeException(
                nameof(value), value, "Oracle NUMBER literals must be below 1E126 in magnitude (ORA-01426 otherwise).");
        return Number(value.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// A floating-point literal from a single-precision value, printed with invariant-culture shortest round-trip formatting, so
    /// <c>0.1f</c> prints <c>0.1</c>. A negative value becomes a unary minus. A single's range is well inside Oracle's NUMBER range.
    /// </summary>
    /// <param name="value">The value. NaN and infinities have no SQL literal.</param>
    /// <returns>A <see cref="Literal"/>, or a <see cref="UnaryExpression"/> for a negative value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The value is NaN or infinite.</exception>
    public static Expression Lit(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "NaN and infinity have no SQL number literal.");
        return Number(value.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// A one-character string literal, such as <c>'Y'</c>. The character is stored as text, so <c>Lit('Y')</c> is not the number 89 and
    /// <c>Lit('\'')</c> prints <c>''''</c>.
    /// </summary>
    /// <param name="value">The character.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    public static Expression Lit(char value) => Lit(value.ToString());

    /// <summary>The smallest magnitude Oracle rejects in a NUMBER literal (ORA-01426). Checked on Oracle XE 18: 9.99E125 is accepted, 1E126 is not.</summary>
    private const double MaxNumberLiteralMagnitude = 1e126;

    /// <summary>A character string literal. The text is stored unescaped; the generator quotes it.</summary>
    /// <param name="value">The text. Use <see cref="Null"/> for SQL NULL.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public static Expression Lit(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Literal { Kind = LiteralKind.String, Value = value };
    }

    /// <summary>A <c>TRUE</c> or <c>FALSE</c> literal.</summary>
    /// <param name="value">The value.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    public static Expression Lit(bool value) => new Literal { Kind = LiteralKind.Boolean, Value = value ? "TRUE" : "FALSE" };

    /// <summary>A <c>DATE</c> literal, such as <c>DATE '2024-03-15'</c>.</summary>
    /// <param name="value">The date.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    public static Expression Lit(DateOnly value) =>
        new Literal { Kind = LiteralKind.Date, Value = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };

    /// <summary>
    /// A <c>TIMESTAMP</c> literal, such as <c>TIMESTAMP '2024-03-15 14:30:00'</c>, with fractional seconds when the value has
    /// them (up to 7 digits, trailing zeros dropped). A DATE literal cannot hold a time, so use the <see cref="DateOnly"/>
    /// overload for <c>DATE '...'</c>.
    /// </summary>
    /// <param name="value">The date and time. Its <see cref="DateTime.Kind"/> is ignored: the clock time is printed as is.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    public static Expression Lit(DateTime value) =>
        new Literal { Kind = LiteralKind.Timestamp, Value = TimestampText(value) };

    /// <summary>A <c>TIMESTAMP</c> literal with a time zone offset, such as <c>TIMESTAMP '2024-03-15 14:30:00 +02:00'</c>.</summary>
    /// <param name="value">The date, time and offset.</param>
    /// <returns>A new <see cref="Literal"/>.</returns>
    public static Expression Lit(DateTimeOffset value) =>
        new Literal
        {
            Kind = LiteralKind.Timestamp,
            Value = TimestampText(value.DateTime) + " " + value.ToString("zzz", CultureInfo.InvariantCulture),
        };

    /// <summary>The <c>NULL</c> literal. A new node on every access.</summary>
    public static Literal Null => new() { Kind = LiteralKind.Null };

    /// <summary>A function call such as <c>NVL(a, 0)</c>. The name is read with the parser's name rules.</summary>
    /// <param name="name">The function name, optionally schema-qualified, such as <c>NVL</c> or <c>pkg.fn</c>.</param>
    /// <param name="args">The arguments, in order.</param>
    /// <returns>A new <see cref="FunctionCall"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="args"/> is null, or an argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a plain name; or it is a special form such as <c>CAST</c> or <c>TRIM</c>, which <see cref="Expr"/> builds; or it
    /// is an unquoted pseudo-column such as <c>SYSDATE</c>, which <see cref="Col(string)"/> builds (for any argument count).
    /// </exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word. Oracle never reads one as a function name, and the pseudo-columns are refused as functions too.</exception>
    public static FunctionCall Func(string name, params Expression[] args)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(args);
        var trimmed = name.Trim();
        bool unqualifiedUnquoted = !trimmed.Contains('.') && !trimmed.StartsWith('"');
        if (unqualifiedUnquoted && SpecialFormNames.Contains(trimmed.ToUpperInvariant()))
            throw new ArgumentException(
                $"'{name}' is a special form in SQL, not a plain function call. Use Sql.Expr for the full syntax.",
                nameof(name));
        if (unqualifiedUnquoted && PseudoColumnNames.Contains(trimmed.ToUpperInvariant()))
            throw new ArgumentException(
                $"'{name}' is a pseudo-column, not a function, so it takes no argument list. Use Sql.Col(\"{trimmed.ToUpperInvariant()}\") instead.",
                nameof(name));
        var parts = Names.Parse(name);
        ReservedWords.CheckFunctionName(parts, nameof(name));
        if (args.Any(a => a is null)) throw new ArgumentNullException(nameof(args), "An argument is null.");
        return new FunctionCall { Name = parts, Arguments = args.Select(a => new Argument { Value = a }).ToList() };
    }

    /// <summary>The <c>*</c> of <c>COUNT(*)</c>, or of a select list.</summary>
    /// <returns>A new <see cref="StarExpression"/>.</returns>
    public static StarExpression Star() => new();

    /// <summary>The <c>qualifier.*</c> form, such as <c>e.*</c>.</summary>
    /// <param name="qualifier">The table alias or name, possibly dotted.</param>
    /// <returns>A new <see cref="StarExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="qualifier"/> is null.</exception>
    /// <exception cref="ArgumentException">The qualifier is not a plain dotted name.</exception>
    /// <exception cref="ArgumentException">A qualifier part is an unquoted reserved word. Oracle rejects every one as a star qualifier, ROWID included (ORA-03050 or ORA-01747).</exception>
    public static StarExpression Star(string qualifier)
    {
        var parts = Names.Parse(qualifier, nameof(qualifier));
        ReservedWords.CheckStarQualifier(parts, nameof(qualifier));
        return new StarExpression { Qualifier = parts };
    }

    /// <summary><c>EXISTS (SELECT ...)</c>.</summary>
    /// <param name="query">The subquery.</param>
    /// <returns>A new <see cref="ExistsExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static ExistsExpression Exists(SelectStatement query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Validation.Throw(Validation.NestedWithFunctionError(query));
        return new ExistsExpression { Query = query };
    }

    /// <summary>A scalar subquery, <c>(SELECT ...)</c>, used as an expression.</summary>
    /// <param name="query">The subquery.</param>
    /// <returns>A new <see cref="SubqueryExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static SubqueryExpression Subquery(SelectStatement query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Validation.Throw(Validation.NestedWithFunctionError(query));
        return new SubqueryExpression { Query = query };
    }

    /// <summary>A searched <c>CASE</c> expression: <c>CASE WHEN ... THEN ... END</c>.</summary>
    /// <returns>A builder; add branches with <see cref="CaseBuilder.When"/> and finish with <see cref="CaseBuilder.End"/>.</returns>
    public static CaseBuilder Case() => new(null);

    /// <summary>A simple <c>CASE</c> expression: <c>CASE operand WHEN value THEN ... END</c>.</summary>
    /// <param name="operand">The value that each <c>WHEN</c> is compared with.</param>
    /// <returns>A builder; add branches with <see cref="CaseBuilder.When"/> and finish with <see cref="CaseBuilder.End"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is null.</exception>
    public static CaseBuilder Case(Expression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new CaseBuilder(operand);
    }

    /// <summary>
    /// An expression parsed from SQL text: the escape hatch for syntax the builders do not cover. The text goes through
    /// <see cref="SqlParser.ParseExpression(string)"/>, so it is parsed, never spliced.
    /// </summary>
    /// <param name="sql">One SQL expression, such as <c>e.sal &gt; :min</c>.</param>
    /// <returns>The parsed expression.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sql"/> is null.</exception>
    /// <exception cref="ArgumentException">The text is not one valid SQL expression.</exception>
    public static Expression Expr(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        try
        {
            return SqlParser.ParseExpression(sql);
        }
        catch (ParseException ex)
        {
            throw new ArgumentException($"'{sql}' is not a valid SQL expression: {ex.Message}", nameof(sql));
        }
    }

    private static string TimestampText(DateTime value)
    {
        var text = value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        long fraction = value.Ticks % TimeSpan.TicksPerSecond;
        return fraction == 0 ? text : text + "." + fraction.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    private static Expression Number(string text)
    {
        if (text.StartsWith('-'))
        {
            // The sign comes off the text, never by negating the value, so int.MinValue and long.MinValue work.
            return new UnaryExpression
            {
                Operator = UnaryOperator.Minus,
                Operand = new Literal { Kind = LiteralKind.Number, Value = text[1..] },
            };
        }
        return new Literal { Kind = LiteralKind.Number, Value = text };
    }
}
