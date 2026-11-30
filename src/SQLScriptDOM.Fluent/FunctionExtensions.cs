using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Function calls: <c>Sql.Func</c>, and the DISTINCT and OVER forms of a call.</summary>
public static partial class Sql
{
    /// <summary>
    /// A function call such as <c>MAX(x)</c> or <c>GETDATE()</c>. COALESCE, NULLIF, LEFT and RIGHT are built as the nodes the parser
    /// reads them as, so they round-trip. The CAST family, CONVERT, PARSE and IIF have their own syntax and are refused here.
    /// </summary>
    /// <param name="name">The function name, one part, such as <c>MAX</c>.</param>
    /// <param name="args">The arguments, in order. Use <see cref="Star()"/> for <c>COUNT(*)</c>.</param>
    /// <returns>A new function node: a <see cref="FunctionCall"/>, or <see cref="CoalesceExpression"/>, <see cref="NullIfExpression"/>, <see cref="LeftFunctionCall"/> or <see cref="RightFunctionCall"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="args"/> is null, or an argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not one plain name or is a reserved word, a CAST-family function is named (use <see cref="Expr"/>), or the argument count does not fit the function.
    /// </exception>
    public static ScalarExpression Func(string name, params ScalarExpression[] args)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(args);
        if (args.Any(a => a is null)) throw new ArgumentNullException(nameof(args), "An argument is null.");

        var upper = name.Trim().ToUpperInvariant();
        switch (upper)
        {
            case "CAST" or "CONVERT" or "TRY_CAST" or "TRY_CONVERT" or "PARSE" or "TRY_PARSE" or "IIF":
                throw new ArgumentException(
                    $"{upper} has its own syntax, so Sql.Func does not build it. Build it with Sql.Expr, for example Sql.Expr(\"{upper}(x AS int)\"), which the parser reads back.",
                    nameof(name));
            case "COALESCE":
                if (args.Length < 2) throw new ArgumentException("COALESCE needs at least two arguments.", nameof(args));
                return Node(new CoalesceExpression(), args);
            case "NULLIF":
                RequireTwo(upper, args);
                return new NullIfExpression { FirstExpression = args[0], SecondExpression = args[1] };
            case "LEFT":
                RequireTwo(upper, args);
                return Node(new LeftFunctionCall(), args);
            case "RIGHT":
                RequireTwo(upper, args);
                return Node(new RightFunctionCall(), args);
        }

        var identifier = Names.Parse(name, nameof(name), maxParts: 1)[0];
        if (identifier.QuoteType == QuoteType.NotQuoted) ReservedWords.Check(identifier.Value, nameof(name));
        var call = new FunctionCall { FunctionName = identifier };
        foreach (var arg in args) call.Parameters.Add(arg);
        return call;
    }

    private static void RequireTwo(string name, ScalarExpression[] args)
    {
        if (args.Length != 2) throw new ArgumentException($"{name} takes exactly two arguments.", nameof(args));
    }

    private static T Node<T>(T node, ScalarExpression[] args) where T : ScalarExpression
    {
        switch (node)
        {
            case CoalesceExpression coalesce:
                foreach (var arg in args) coalesce.Expressions.Add(arg);
                break;
            case LeftFunctionCall left:
                foreach (var arg in args) left.Parameters.Add(arg);
                break;
            case RightFunctionCall right:
                foreach (var arg in args) right.Parameters.Add(arg);
                break;
        }

        return node;
    }
}

/// <summary>DISTINCT and OVER on a function call.</summary>
public static class FunctionExtensions
{
    /// <summary><c>COUNT(DISTINCT x)</c>: marks the call's arguments as distinct. Edits the call in place.</summary>
    /// <param name="call">A function call from <see cref="Sql.Func"/>, or any other function node such as <c>COUNT</c> from <see cref="Sql.Expr"/>.</param>
    /// <returns>The same call.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="call"/> is not a plain function call, such as COALESCE or LEFT, which has no DISTINCT form.</exception>
    public static ScalarExpression Distinct(this ScalarExpression call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var function = AsFunctionCall(call, "Distinct");
        if (function.OverClause is not null)
            throw new InvalidOperationException("Distinct cannot be used with OVER: SQL Server rejects DISTINCT in a windowed call.");
        function.UniqueRowFilter = UniqueRowFilter.Distinct;
        return call;
    }

    /// <summary><c>f(x) OVER ()</c>: a window over the whole result. Edits the call in place.</summary>
    /// <param name="call">A function call.</param>
    /// <returns>The same call.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="call"/> is not a plain function call.</exception>
    public static ScalarExpression Over(this ScalarExpression call) => Over(call, new OverClause());

    /// <summary><c>f(x) OVER (window)</c>. Edits the call in place. The window is used as given.</summary>
    /// <param name="call">A function call.</param>
    /// <param name="window">The window, from <see cref="Sql.Window"/> with its PartitionBy and OrderBy calls.</param>
    /// <returns>The same call.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> or <paramref name="window"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="call"/> is not a plain function call.</exception>
    public static ScalarExpression Over(this ScalarExpression call, OverClause window)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(window);
        var function = AsFunctionCall(call, "Over");
        if (function.UniqueRowFilter == UniqueRowFilter.Distinct)
            throw new InvalidOperationException("Over cannot be used with DISTINCT: SQL Server rejects DISTINCT in a windowed call.");
        function.OverClause = window;
        return call;
    }

    private static FunctionCall AsFunctionCall(ScalarExpression call, string member) =>
        call as FunctionCall
        ?? throw new InvalidOperationException($"{member} applies to a function call; the expression is a {call.GetType().Name}.");
}
