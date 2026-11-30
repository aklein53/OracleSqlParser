namespace OracleSqlParser.Fluent;

public static partial class Sql
{
    /// <summary>
    /// An empty window specification for an <c>OVER</c> clause. Add the partitioning and sort keys with the
    /// <see cref="WindowExtensions"/> methods, then attach it with <see cref="FunctionExtensions.Over(FunctionCall, WindowSpec)"/>.
    /// </summary>
    /// <returns>A new <see cref="WindowSpec"/> with no clauses, which prints as <c>()</c>.</returns>
    public static WindowSpec Window() => new();
}
