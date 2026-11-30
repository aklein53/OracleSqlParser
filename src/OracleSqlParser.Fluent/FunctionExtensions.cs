namespace OracleSqlParser.Fluent;

/// <summary>
/// Builders for <see cref="FunctionCall"/> that need more than a name and arguments: the <c>DISTINCT</c> keyword inside an
/// aggregate, and the <c>OVER</c> window of an analytic call. Each method changes the call in place and returns it. A method
/// that throws leaves the call unchanged.
/// </summary>
/// <remarks>
/// <c>DISTINCT</c> and <c>OVER</c> are checked against each other: Oracle allows only <c>PARTITION BY</c> in a window over a
/// <c>DISTINCT</c> call, so a call that is <c>DISTINCT</c> cannot take a window with <c>ORDER BY</c>, and a window with
/// <c>ORDER BY</c> cannot be attached to a <c>DISTINCT</c> call. Once a window is attached, adding <c>ORDER BY</c> to it through
/// <see cref="WindowExtensions"/> is not checked when it is made, but <c>ToSql</c> and <c>Validate</c> reject a <c>DISTINCT</c>
/// call whose window has <c>ORDER BY</c>, wherever the window was changed.
/// </remarks>
public static class FunctionExtensions
{
    /// <summary>
    /// Adds the <c>DISTINCT</c> keyword inside the call, so <c>COUNT(e.dept_id)</c> becomes <c>COUNT(DISTINCT e.dept_id)</c>.
    /// Replaces an existing <c>ALL</c>, <c>DISTINCT</c> or <c>UNIQUE</c> keyword.
    /// </summary>
    /// <param name="call">The call to change, which is returned.</param>
    /// <remarks>
    /// The function name is not checked. Oracle accepts <c>DISTINCT</c> in some aggregates only (it rejects it for <c>MEDIAN</c>,
    /// for example, ORA-30482), and a user-defined aggregate may accept it, so Oracle reports a wrong name when the SQL runs.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call has no argument or more than one, its argument is <c>*</c> (<c>COUNT(DISTINCT *)</c> is invalid), it has a
    /// <c>KEEP</c> clause, which Oracle rejects with <c>DISTINCT</c> (ORA-30482), or its window has <c>ORDER BY</c>, which Oracle
    /// rejects for a <c>DISTINCT</c> analytic call (ORA-30487).
    /// </exception>
    public static FunctionCall Distinct(this FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Arguments.Count == 0)
            throw new InvalidOperationException("DISTINCT needs one argument, and this call has none.");
        if (call.Arguments.Count > 1)
            throw new InvalidOperationException("DISTINCT takes one argument; a call with several arguments cannot use it.");
        if (call.Arguments[0].Value is StarExpression)
            throw new InvalidOperationException("DISTINCT cannot be combined with *, as in COUNT(DISTINCT *), which Oracle rejects.");
        if (call.Keep is not null)
            throw new InvalidOperationException(
                "DISTINCT cannot be combined with a KEEP clause: Oracle rejects it (ORA-30482).");
        if (call.Over?.OrderBy is not null)
            throw new InvalidOperationException(
                "A DISTINCT call cannot have a window with ORDER BY: Oracle allows only PARTITION BY in that window (ORA-30487).");
        call.Quantifier = QuantifierKind.Distinct;
        return call;
    }

    /// <summary>
    /// Attaches an <c>OVER</c> window to the call, such as <c>ROW_NUMBER() OVER (PARTITION BY dept_id ORDER BY sal)</c>.
    /// Replaces any window the call already has.
    /// </summary>
    /// <remarks>
    /// The window node is used as given, not copied. Attaching one <see cref="WindowSpec"/> to two calls makes both calls share
    /// it, so a later <see cref="WindowExtensions"/> change to it shows in both. Build a separate window for each call, or
    /// clone one with <c>DeepClone&lt;WindowSpec&gt;()</c>, when they should differ.
    /// </remarks>
    /// <param name="call">The call to change, which is returned.</param>
    /// <param name="window">The window, built with <see cref="Sql.Window"/> or parsed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> or <paramref name="window"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The call is <c>DISTINCT</c> and the window has <c>ORDER BY</c>, which Oracle rejects (ORA-30487).
    /// </exception>
    public static FunctionCall Over(this FunctionCall call, WindowSpec window)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(window);
        if (IsDistinct(call) && window.OrderBy is not null)
            throw new InvalidOperationException(
                "A DISTINCT call cannot take a window with ORDER BY: Oracle allows only PARTITION BY in that window (ORA-30487).");
        call.Over = window;
        return call;
    }

    /// <summary>
    /// Attaches an empty window, <c>OVER ()</c>, which makes the whole query one partition. Replaces any window the call has.
    /// </summary>
    /// <param name="call">The call to change, which is returned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="call"/> is null.</exception>
    public static FunctionCall Over(this FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        call.Over = new WindowSpec();
        return call;
    }

    private static bool IsDistinct(FunctionCall call) =>
        call.Quantifier is QuantifierKind.Distinct or QuantifierKind.Unique;
}
