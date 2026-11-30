using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Inserts <see cref="ParenthesisExpression"/> and <see cref="BooleanParenthesisExpression"/> nodes where the printed text would otherwise read
/// back as a different tree, so a built tree is the tree the parser returns for the printed text. The precedences follow T-SQL: a
/// multiplication binds tighter than an addition, a unary minus tighter than both, NOT tighter than AND, and AND tighter than OR. Every
/// operand passes through <see cref="Wrap"/> or <see cref="WrapBoolean"/> with the minimum precedence its slot needs.
/// </summary>
internal static class Parens
{
    /// <summary>Precedence of a scalar expression: higher binds tighter. A primary expression is 100.</summary>
    internal static int Precedence(ScalarExpression e) => e switch
    {
        BinaryExpression b => ScalarBinaryPrecedence(b.BinaryExpressionType),
        UnaryExpression { UnaryExpressionType: UnaryExpressionType.Negative } => 7,
        // AT TIME ZONE binds tighter than arithmetic and unary minus, as in Oracle's table, so an operand of it that is an
        // arithmetic expression needs parentheses, and it needs none as an operand of arithmetic.
        AtTimeZoneCall => 9,
        _ => 100,
    };

    /// <summary>Precedence of an arithmetic operator, as used by <see cref="Precedence"/>.</summary>
    internal static int ScalarBinaryPrecedence(BinaryExpressionType op) => op switch
    {
        BinaryExpressionType.Add or BinaryExpressionType.Subtract => 5,
        BinaryExpressionType.Multiply or BinaryExpressionType.Divide or BinaryExpressionType.Modulo => 6,
        _ => 4,
    };

    /// <summary>Precedence of a condition: NOT 3, AND 2, OR 1, and any predicate or comparison 100.</summary>
    internal static int BooleanPrecedence(BooleanExpression e) => e switch
    {
        BooleanNotExpression => 3,
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } => 2,
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.Or } => 1,
        _ => 100,
    };

    /// <summary>The operand, wrapped in parentheses when it binds looser than <paramref name="minPrecedence"/>.</summary>
    internal static ScalarExpression Wrap(ScalarExpression operand, int minPrecedence)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return Precedence(operand) < minPrecedence ? new ParenthesisExpression { Expression = operand } : operand;
    }

    /// <summary>The condition, wrapped in parentheses when it binds looser than <paramref name="minPrecedence"/>.</summary>
    internal static BooleanExpression WrapBoolean(BooleanExpression operand, int minPrecedence)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return BooleanPrecedence(operand) < minPrecedence ? new BooleanParenthesisExpression { Expression = operand } : operand;
    }

    /// <summary>
    /// An arithmetic operation. The left operand keeps the operator's precedence (the parser is left-associative); the right operand needs one more
    /// level, so <c>a - (b - c)</c> keeps its grouping.
    /// </summary>
    internal static BinaryExpression Binary(ScalarExpression left, BinaryExpressionType op, ScalarExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var p = ScalarBinaryPrecedence(op);
        return new BinaryExpression
        {
            FirstExpression = Wrap(left, p),
            BinaryExpressionType = op,
            SecondExpression = Wrap(right, p + 1),
        };
    }

    /// <summary>A unary minus. Its operand needs parentheses unless it is a primary expression, so <c>-(a + b)</c> and <c>-(-a)</c> keep their grouping.</summary>
    internal static UnaryExpression Negative(ScalarExpression operand) =>
        new() { UnaryExpressionType = UnaryExpressionType.Negative, Expression = Wrap(operand ?? throw new ArgumentNullException(nameof(operand)), 8) };

    /// <summary>AND or OR. The left operand keeps the operator's precedence; the right operand must bind tighter.</summary>
    internal static BooleanBinaryExpression BooleanBinary(BooleanExpression left, BooleanBinaryExpressionType op, BooleanExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var p = op == BooleanBinaryExpressionType.And ? 2 : 1;
        return new BooleanBinaryExpression
        {
            FirstExpression = WrapBoolean(left, p),
            BinaryExpressionType = op,
            SecondExpression = WrapBoolean(right, p + 1),
        };
    }

    /// <summary>NOT. Its operand is wrapped when it is AND or OR.</summary>
    internal static BooleanNotExpression Not(BooleanExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new BooleanNotExpression { Expression = WrapBoolean(operand, 3) };
    }
}

/// <summary>Adds a condition to an existing <c>WHERE</c> or <c>HAVING</c> condition, grouping the existing one where it needs it.</summary>
internal static class Conditions
{
    /// <summary>Combines <paramref name="added"/> with <paramref name="existing"/> using AND; returns <paramref name="added"/> when there is no existing condition.</summary>
    internal static BooleanExpression And(BooleanExpression? existing, BooleanExpression added) =>
        existing is null ? added : Parens.BooleanBinary(existing, BooleanBinaryExpressionType.And, added);

    /// <summary>Combines <paramref name="added"/> with <paramref name="existing"/> using OR; returns <paramref name="added"/> when there is no existing condition.</summary>
    internal static BooleanExpression Or(BooleanExpression? existing, BooleanExpression added) =>
        existing is null ? added : Parens.BooleanBinary(existing, BooleanBinaryExpressionType.Or, added);
}
