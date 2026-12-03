using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Operators and predicates on scalar expressions and conditions. Parentheses are added where the printed text needs them (see <c>Parens</c>).
/// A scalar expression and a condition are different types, so <c>a = b = c</c> does not compile.
/// </summary>
public static class ExpressionExtensions
{
    /// <summary><c>left = right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Eq(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.Equals);

    /// <summary><c>left &lt;&gt; right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Ne(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.NotEqualToBrackets);

    /// <summary><c>left &lt; right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Lt(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.LessThan);

    /// <summary><c>left &lt;= right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Le(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.LessThanOrEqualTo);

    /// <summary><c>left &gt; right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Gt(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.GreaterThan);

    /// <summary><c>left &gt;= right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanComparisonExpression Ge(this ScalarExpression left, ScalarExpression right) => Compare(left, right, BooleanComparisonType.GreaterThanOrEqualTo);

    /// <summary><c>value LIKE pattern</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanExpression Like(this ScalarExpression value, ScalarExpression pattern)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);
        return new LikePredicate { FirstExpression = value, SecondExpression = pattern, NotDefined = false };
    }

    /// <summary><c>value NOT LIKE pattern</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanExpression NotLike(this ScalarExpression value, ScalarExpression pattern)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);
        return new LikePredicate { FirstExpression = value, SecondExpression = pattern, NotDefined = true };
    }

    /// <summary><c>value BETWEEN low AND high</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanExpression Between(this ScalarExpression value, ScalarExpression low, ScalarExpression high)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(high);
        return new BooleanTernaryExpression
        {
            TernaryExpressionType = BooleanTernaryExpressionType.Between,
            FirstExpression = value,
            SecondExpression = low,
            ThirdExpression = high,
        };
    }

    /// <summary><c>value IN (a, b, ...)</c>.</summary>
    /// <param name="value">The tested value.</param>
    /// <param name="list">The values, at least one.</param>
    /// <exception cref="ArgumentNullException">The value, the list or an item is null.</exception>
    /// <exception cref="ArgumentException">The list is empty: SQL Server has no empty IN list.</exception>
    public static BooleanExpression In(this ScalarExpression value, params ScalarExpression[] list)
    {
        ArgumentNullException.ThrowIfNull(value);
        return InList(value, list, negated: false);
    }

    /// <summary><c>value NOT IN (a, b, ...)</c>.</summary>
    /// <param name="value">The tested value.</param>
    /// <param name="list">The values, at least one.</param>
    /// <exception cref="ArgumentNullException">The value, the list or an item is null.</exception>
    /// <exception cref="ArgumentException">The list is empty.</exception>
    public static BooleanExpression NotIn(this ScalarExpression value, params ScalarExpression[] list)
    {
        ArgumentNullException.ThrowIfNull(value);
        return InList(value, list, negated: true);
    }

    /// <summary><c>value IN (SELECT ...)</c>. The query's body is used as given.</summary>
    /// <param name="value">The tested value.</param>
    /// <param name="query">The subquery. It must not have a WITH clause.</param>
    /// <exception cref="ArgumentNullException">The value or the query is null.</exception>
    /// <exception cref="ArgumentException">The query has a WITH clause, or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE), or FOR BROWSE, which a subquery cannot have.</exception>
    public static BooleanExpression In(this ScalarExpression value, SelectStatement query)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new InPredicate { Expression = value, Subquery = Sql.SubqueryOf(query, nameof(query)), NotDefined = false };
    }

    /// <summary><c>value NOT IN (SELECT ...)</c>. The query's body is used as given.</summary>
    /// <param name="value">The tested value.</param>
    /// <param name="query">The subquery. It must not have a WITH clause.</param>
    /// <exception cref="ArgumentNullException">The value or the query is null.</exception>
    /// <exception cref="ArgumentException">The query has a WITH clause, or another statement-level clause (XMLNAMESPACES, OPTION, INTO, COMPUTE), or FOR BROWSE, which a subquery cannot have.</exception>
    public static BooleanExpression NotIn(this ScalarExpression value, SelectStatement query)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new InPredicate { Expression = value, Subquery = Sql.SubqueryOf(query, nameof(query)), NotDefined = true };
    }

    /// <summary><c>value IS NULL</c>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static BooleanExpression IsNull(this ScalarExpression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new BooleanIsNullExpression { Expression = value, IsNot = false };
    }

    /// <summary><c>value IS NOT NULL</c>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static BooleanExpression IsNotNull(this ScalarExpression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new BooleanIsNullExpression { Expression = value, IsNot = true };
    }

    /// <summary><c>left + right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static ScalarExpression Plus(this ScalarExpression left, ScalarExpression right) => Parens.Binary(left, BinaryExpressionType.Add, right);

    /// <summary><c>left - right</c>. Named Minus, as in Oracle Fluent: the T-SQL set operator is <c>Except</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static ScalarExpression Minus(this ScalarExpression left, ScalarExpression right) => Parens.Binary(left, BinaryExpressionType.Subtract, right);

    /// <summary><c>left * right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static ScalarExpression Times(this ScalarExpression left, ScalarExpression right) => Parens.Binary(left, BinaryExpressionType.Multiply, right);

    /// <summary><c>left / right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static ScalarExpression DividedBy(this ScalarExpression left, ScalarExpression right) => Parens.Binary(left, BinaryExpressionType.Divide, right);

    /// <summary>A select item with an alias, such as <c>a.x AS total</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias, a single name. An unquoted reserved word is refused.</param>
    /// <returns>A new <see cref="SelectScalarExpression"/>.</returns>
    /// <exception cref="ArgumentNullException">The expression or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias is not a single name, or is an unquoted reserved word.</exception>
    public static SelectScalarExpression As(this ScalarExpression expression, string alias)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(alias);
        var parts = Names.Parse(alias, nameof(alias), maxParts: 1);
        if (parts[0].QuoteType == QuoteType.NotQuoted) ReservedWords.Check(parts[0].Value, nameof(alias));
        return Aliased(expression, parts[0]);
    }

    /// <summary>A select item with an alias given as an identifier, such as <c>a.x AS [Total Sales]</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="alias">The alias identifier. It is copied.</param>
    /// <returns>A new <see cref="SelectScalarExpression"/>.</returns>
    /// <exception cref="ArgumentNullException">The expression or the alias is null.</exception>
    /// <exception cref="ArgumentException">The alias does not read back as its value, or is an unquoted reserved word.</exception>
    public static SelectScalarExpression As(this ScalarExpression expression, Identifier alias)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(alias);
        Names.ValidatePart(alias, nameof(alias));
        return Aliased(expression, Names.CopyIdentifier(alias));
    }

    /// <summary><c>left AND right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanExpression And(this BooleanExpression left, BooleanExpression right) => Parens.BooleanBinary(left, BooleanBinaryExpressionType.And, right);

    /// <summary><c>left OR right</c>.</summary>
    /// <exception cref="ArgumentNullException">An operand is null.</exception>
    public static BooleanExpression Or(this BooleanExpression left, BooleanExpression right) => Parens.BooleanBinary(left, BooleanBinaryExpressionType.Or, right);

    /// <summary><c>-operand</c>. Parentheses are added when the operand is a sum, a product or another minus, so <c>-(a + b)</c> keeps its grouping.</summary>
    /// <param name="operand">The value to negate.</param>
    /// <returns>A new unary minus.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is null.</exception>
    public static ScalarExpression Negate(this ScalarExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return Parens.Negative(operand);
    }

    /// <summary><c>NOT operand</c>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="operand"/> is null.</exception>
    public static BooleanExpression Not(this BooleanExpression operand) => Parens.Not(operand);

    private static BooleanComparisonExpression Compare(ScalarExpression left, ScalarExpression right, BooleanComparisonType type)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new BooleanComparisonExpression { FirstExpression = left, ComparisonType = type, SecondExpression = right };
    }

    private static BooleanExpression InList(ScalarExpression value, ScalarExpression[] list, bool negated)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (list.Any(item => item is null)) throw new ArgumentNullException(nameof(list), "A value in the list is null.");
        if (list.Length == 0) throw new ArgumentException("An IN list needs at least one value.", nameof(list));
        var predicate = new InPredicate { Expression = value, NotDefined = negated };
        foreach (var item in list) predicate.Values.Add(item);
        return predicate;
    }

    private static SelectScalarExpression Aliased(ScalarExpression expression, Identifier alias) =>
        new() { Expression = expression, ColumnName = new IdentifierOrValueExpression { Identifier = alias } };
}
