namespace OracleSqlParser.Fluent;

/// <summary>
/// Operators and predicates on expressions. Each method returns a new node and inserts parentheses where the printed SQL
/// needs them (see the Fluent README). The receiver and the arguments are used as-is, so do not pass one node to two places.
/// </summary>
/// <remarks>
/// Oracle 19c has no boolean operands, so a condition cannot be an operand of a comparison, arithmetic, concatenation, LIKE,
/// BETWEEN, IN or IS NULL: <c>a = b = c</c>, <c>a IS NULL IS NULL</c> and <c>a = b LIKE 'x'</c> all fail with ORA-00933, even
/// with parentheses. Those methods refuse a condition operand. AND, OR and NOT take conditions and are not checked.
/// </remarks>
public static class ExpressionExtensions
{
    /// <summary><c>this = other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Eq(this Expression left, Expression right) => Binary(left, BinaryOperator.Equals, right, "=");

    /// <summary><c>this &lt;&gt; other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Ne(this Expression left, Expression right) => Binary(left, BinaryOperator.NotEquals, right, "<>");

    /// <summary><c>this &lt; other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Lt(this Expression left, Expression right) => Binary(left, BinaryOperator.LessThan, right, "<");

    /// <summary><c>this &lt;= other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Le(this Expression left, Expression right) => Binary(left, BinaryOperator.LessThanOrEqual, right, "<=");

    /// <summary><c>this &gt; other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Gt(this Expression left, Expression right) => Binary(left, BinaryOperator.GreaterThan, right, ">");

    /// <summary><c>this &gt;= other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Ge(this Expression left, Expression right) => Binary(left, BinaryOperator.GreaterThanOrEqual, right, ">=");

    /// <summary><c>this AND other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Expression And(this Expression left, Expression right) => Parens.Binary(left, BinaryOperator.And, right);

    /// <summary><c>this OR other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Expression Or(this Expression left, Expression right) => Parens.Binary(left, BinaryOperator.Or, right);

    /// <summary><c>NOT this</c>.</summary>
    /// <exception cref="ArgumentNullException">The operand is null.</exception>
    public static Expression Not(this Expression operand) => new UnaryExpression
    {
        Operator = UnaryOperator.Not,
        Operand = Parens.Wrap(operand ?? throw new ArgumentNullException(nameof(operand)), 3),
    };

    /// <summary>
    /// Unary minus, <c>-this</c>. A sum or product is grouped, as <c>-(a + b)</c>. An operand that is itself a unary minus is
    /// grouped too, so the printed text has no <c>--</c> (which would start a comment).
    /// </summary>
    /// <exception cref="ArgumentNullException">The operand is null.</exception>
    /// <exception cref="ArgumentException">The operand is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Negate(this Expression operand)
    {
        Operand(operand, nameof(operand), "unary -");
        var inner = operand is UnaryExpression { Operator: UnaryOperator.Minus }
            ? new ParenthesizedExpression { Inner = operand }
            : Parens.Wrap(operand, 7);
        return new UnaryExpression { Operator = UnaryOperator.Minus, Operand = inner };
    }

    /// <summary><c>this + other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Plus(this Expression left, Expression right) => Binary(left, BinaryOperator.Add, right, "+");

    /// <summary><c>this - other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Minus(this Expression left, Expression right) => Binary(left, BinaryOperator.Subtract, right, "-");

    /// <summary><c>this * other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Times(this Expression left, Expression right) => Binary(left, BinaryOperator.Multiply, right, "*");

    /// <summary><c>this / other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression DividedBy(this Expression left, Expression right) => Binary(left, BinaryOperator.Divide, right, "/");

    /// <summary><c>this || other</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Concat(this Expression left, Expression right) => Binary(left, BinaryOperator.Concatenate, right, "||");

    /// <summary><c>this IN (v1, v2, ...)</c>. At least one value is required.</summary>
    /// <exception cref="ArgumentException">The list is empty, or a subquery is combined with other values (use <see cref="In(Expression, SelectStatement)"/>), or a value or the tested value is a condition.</exception>
    /// <exception cref="ArgumentNullException">The tested value, or a list item, is null.</exception>
    public static Expression In(this Expression value, params Expression[] list) => InList(value, list, negated: false);

    /// <summary><c>this NOT IN (v1, v2, ...)</c>. At least one value is required.</summary>
    /// <exception cref="ArgumentException">The list is empty, or a subquery is combined with other values (use <see cref="NotIn(Expression, SelectStatement)"/>), or a value or the tested value is a condition.</exception>
    /// <exception cref="ArgumentNullException">The tested value, or a list item, is null.</exception>
    public static Expression NotIn(this Expression value, params Expression[] list) => InList(value, list, negated: true);

    /// <summary><c>this IN (SELECT ...)</c>.</summary>
    /// <exception cref="ArgumentNullException">The tested value or the query is null.</exception>
    /// <exception cref="ArgumentException">The tested value is a condition, which Oracle 19c does not accept as an operand.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static Expression In(this Expression value, SelectStatement query) => InQuery(value, query, negated: false);

    /// <summary><c>this NOT IN (SELECT ...)</c>.</summary>
    /// <exception cref="ArgumentNullException">The tested value or the query is null.</exception>
    /// <exception cref="ArgumentException">The tested value is a condition, which Oracle 19c does not accept as an operand.</exception>
    /// <exception cref="InvalidOperationException">The query has a WITH FUNCTION or WITH PROCEDURE declaration, which Oracle rejects outside the top-level statement (ORA-32034).</exception>
    public static Expression NotIn(this Expression value, SelectStatement query) => InQuery(value, query, negated: true);

    /// <summary><c>this BETWEEN low AND high</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Between(this Expression value, Expression low, Expression high)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(high);
        Operand(value, nameof(value), "BETWEEN");
        Operand(low, nameof(low), "BETWEEN");
        Operand(high, nameof(high), "BETWEEN");
        return new BetweenExpression
        {
            Value = Parens.Wrap(value, 4),
            Low = Parens.Wrap(low, 5),
            High = Parens.Wrap(high, 5),
        };
    }

    /// <summary><c>this LIKE pattern</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression Like(this Expression value, Expression pattern) => Like(value, pattern, negated: false);

    /// <summary><c>this NOT LIKE pattern</c>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression NotLike(this Expression value, Expression pattern) => Like(value, pattern, negated: true);

    /// <summary><c>this IS NULL</c>.</summary>
    /// <exception cref="ArgumentNullException">The tested value is null.</exception>
    /// <exception cref="ArgumentException">The tested value is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression IsNull(this Expression value) => Is(value, IsTest.Null, negated: false);

    /// <summary><c>this IS NOT NULL</c>.</summary>
    /// <exception cref="ArgumentNullException">The tested value is null.</exception>
    /// <exception cref="ArgumentException">The tested value is a condition, which Oracle 19c does not accept as an operand.</exception>
    public static Expression IsNotNull(this Expression value) => Is(value, IsTest.Null, negated: true);

    /// <summary>The expression as a select-list item with an alias given as an identifier node, <c>this AS alias</c>.</summary>
    /// <remarks>
    /// The quoting is <see cref="Identifier.Quoted"/>: <c>new Identifier { Value = "key_", Quoted = true }</c> prints <c>AS "key_"</c>,
    /// and an unquoted identifier prints as its spelling. The checks are the same as for the string overload.
    /// </remarks>
    /// <param name="expression">The expression to alias. A bare <c>*</c> cannot take an alias.</param>
    /// <param name="alias">The alias node.</param>
    /// <returns>A new <see cref="ExpressionSelectItem"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The expression is a star, or the alias is empty, is not a valid name, or is an unquoted reserved word.
    /// </exception>
    public static ExpressionSelectItem As(this Expression expression, Identifier alias)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (expression is StarExpression)
            throw new ArgumentException("A star ('*' or 'q.*') cannot have an alias. Select the star without one.", nameof(expression));
        return new ExpressionSelectItem { Expression = expression, Alias = Sql.SingleAlias(alias, nameof(alias)) };
    }

    /// <summary>The expression as a select-list item with an alias, <c>this AS alias</c>. The alias is one name.</summary>
    /// <param name="expression">The expression to alias. A bare <c>*</c> cannot take an alias.</param>
    /// <param name="alias">The alias: one name, which is not an unquoted reserved word (quote it, as <c>"LEVEL"</c>, to use one).</param>
    /// <returns>A new <see cref="ExpressionSelectItem"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The expression is a star (<c>*</c> or <c>q.*</c>), which takes no alias; or the alias is not one plain name, or is an unquoted
    /// reserved word such as <c>level</c>, which Oracle rejects as an alias (ORA-00923).
    /// </exception>
    public static ExpressionSelectItem As(this Expression expression, string alias)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (expression is StarExpression)
            throw new ArgumentException("A star ('*' or 'q.*') cannot have an alias. Select the star without one.", nameof(expression));
        return new ExpressionSelectItem { Expression = expression, Alias = Sql.SingleName(alias, nameof(alias)) };
    }

    /// <summary>A comparison or arithmetic operator: both operands are checked, then the operator is printed with its parentheses.</summary>
    private static Expression Binary(Expression left, BinaryOperator op, Expression right, string symbol)
    {
        // Both operands are checked for null before either is checked for being a condition, so a null right operand is reported first.
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return Parens.Binary(Operand(left, nameof(left), symbol), op, Operand(right, nameof(right), symbol));
    }

    private static Expression InList(Expression value, Expression[] list, bool negated)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(list);
        if (list.Length == 0) throw new ArgumentException("IN needs at least one value.", nameof(list));
        if (list.Any(v => v is null)) throw new ArgumentNullException(nameof(list), "A value in the list is null.");
        // The parser reads IN (SELECT ...) as a query, not as a list holding one subquery, so a lone subquery is built as a query.
        if (list is [SubqueryExpression lone]) return InQuery(value, lone.Query, negated);
        // A subquery first among several values reads back as a query and a list ("Mixed subquery and list in IN"), so it is refused.
        if (list.Length > 1 && list[0] is SubqueryExpression)
            throw new ArgumentException(
                "A subquery cannot be the first of several values in IN, because the parser reads that form as a query followed by a list. Use In(SelectStatement) for IN (SELECT ...), or put the subquery after another value.",
                nameof(list));
        Operand(value, nameof(value), "IN");
        foreach (var item in list) Operand(item, nameof(list), "IN");
        return new InExpression
        {
            Value = Parens.Wrap(value, 4),
            Not = negated,
            List = [.. list],
        };
    }

    private static Expression InQuery(Expression value, SelectStatement query, bool negated)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(query);
        Validation.Throw(Validation.NestedWithFunctionError(query));
        Operand(value, nameof(value), "IN");
        return new InExpression
        {
            Value = Parens.Wrap(value, 4),
            Not = negated,
            Query = query,
        };
    }

    private static Expression Like(Expression value, Expression pattern, bool negated)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);
        Operand(value, nameof(value), "LIKE");
        Operand(pattern, nameof(pattern), "LIKE");
        return new LikeExpression
        {
            Value = Parens.Wrap(value, 4),
            Not = negated,
            Kind = LikeKind.Like,
            Pattern = Parens.Wrap(pattern, 5),
        };
    }

    private static Expression Is(Expression value, IsTest test, bool negated)
    {
        Operand(value, nameof(value), negated ? "IS NOT NULL" : "IS NULL");
        return new IsExpression
        {
            Value = Parens.Wrap(value, 4),
            Not = negated,
            Test = test,
        };
    }

    /// <summary>
    /// Returns the operand unchanged when it is an expression that Oracle 19c accepts as an operand, and throws otherwise.
    /// </summary>
    /// <exception cref="ArgumentNullException">The operand is null.</exception>
    /// <exception cref="ArgumentException">The operand is a condition.</exception>
    private static Expression Operand(Expression operand, string paramName, string context)
    {
        ArgumentNullException.ThrowIfNull(operand, paramName);
        if (IsCondition(operand))
            throw new ArgumentException(
                $"The {paramName} operand of {context} is a condition (a comparison, LIKE, BETWEEN, IN, IS NULL, EXISTS or NOT). " +
                "Oracle 19c has no boolean operands, so the printed SQL would fail (ORA-00933). " +
                "Use Sql.Case().When(condition, Sql.Lit(1)).Else(Sql.Lit(0)).End() to turn a condition into a value.",
                paramName);
        return operand;
    }

    /// <summary>
    /// True for a node that Oracle reads as a condition: a comparison, a set-membership or subset test, AND, OR, NOT, LIKE, BETWEEN,
    /// IN, IS, EXISTS or a quantified comparison. Parentheses around it do not change that.
    /// </summary>
    private static bool IsCondition(Expression expression)
    {
        var e = expression;
        while (e is ParenthesizedExpression paren) e = paren.Inner;
        return e switch
        {
            BinaryExpression { Operator: BinaryOperator.Equals or BinaryOperator.NotEquals or BinaryOperator.LessThan
                or BinaryOperator.LessThanOrEqual or BinaryOperator.GreaterThan or BinaryOperator.GreaterThanOrEqual
                or BinaryOperator.And or BinaryOperator.Or or BinaryOperator.MemberOf or BinaryOperator.NotMemberOf
                or BinaryOperator.SubmultisetOf or BinaryOperator.NotSubmultisetOf } => true,
            UnaryExpression { Operator: UnaryOperator.Not } => true,
            BetweenExpression or InExpression or LikeExpression or IsExpression or ExistsExpression or QuantifiedComparison => true,
            _ => false,
        };
    }
}
