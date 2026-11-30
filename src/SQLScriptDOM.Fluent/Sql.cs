using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Factories that create ScriptDom syntax-tree nodes for the fluent builders.</summary>
/// <remarks>
/// A <c>string</c> parameter here is a name, an alias or a literal value, never SQL text. The only call that takes SQL text is
/// <see cref="Expr"/>, which parses its input. Names follow ScriptDom's identifier rules: an unquoted name keeps its spelling, a
/// <c>[bracketed]</c> or <c>"double-quoted"</c> name keeps its quote type, and an unquoted SQL Server reserved word is refused.
/// </remarks>
public static partial class Sql
{
    /// <summary>A column reference such as <c>e.sal</c>, or <c>[Order Lines].[Id]</c> for names that need quotes.</summary>
    /// <param name="name">The dotted name, with one to four parts.</param>
    /// <returns>A new <see cref="ColumnReferenceExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a plain dotted name: it is empty, has a comment, a wildcard, an alias or more than four parts. An unquoted part that
    /// is a SQL Server reserved word is refused (<c>select</c>); quote it (<c>[select]</c>) to use it.
    /// </exception>
    public static ColumnReferenceExpression Col(string name) => ColumnNamed(name, nameof(name));

    /// <summary>
    /// <see cref="Col(string)"/>, reporting <paramref name="paramName"/> for a bad name. Used by the builders whose own parameter is the name (GroupBy,
    /// OrderBy, PartitionBy and the others), so the report names the caller's parameter.
    /// </summary>
    internal static ColumnReferenceExpression ColumnNamed(string name, string paramName)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);
        var parts = Names.Parse(name, paramName);
        CheckUnquotedWords(parts, paramName);
        return ColumnFromParts(parts);
    }

    /// <summary>A column reference from identifier nodes, for callers who already have them. The nodes are copied.</summary>
    /// <param name="parts">The name parts, qualifier first.</param>
    /// <returns>A new <see cref="ColumnReferenceExpression"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="parts"/> is null, or one of its parts is null.</exception>
    /// <exception cref="ArgumentException">No part is given, there are more than four, or a part does not read back as its value. An unquoted part that is a reserved word is refused.</exception>
    public static ColumnReferenceExpression Col(params Identifier[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Length == 0) throw new ArgumentException("A column reference needs at least one name part.", nameof(parts));
        if (parts.Length > Names.MaxParts) throw new ArgumentException($"A column reference has at most {Names.MaxParts} name parts.", nameof(parts));
        if (parts.Any(p => p is null)) throw new ArgumentNullException(nameof(parts), "A name part is null.");
        foreach (var part in parts) Names.ValidatePart(part, nameof(parts));
        return ColumnFromParts(parts.Select(Names.CopyIdentifier).ToList());
    }

    /// <summary>
    /// <c>*</c>, the wildcard of a select list or of <c>COUNT(*)</c>. In a select list it becomes a star item; as a function argument it prints as <c>*</c>.
    /// </summary>
    /// <returns>A new <see cref="ColumnReferenceExpression"/> with the wildcard type.</returns>
    public static ColumnReferenceExpression Star() => new() { ColumnType = ColumnType.Wildcard };

    /// <summary>A qualified wildcard such as <c>t.*</c>.</summary>
    /// <param name="qualifier">The table or alias the wildcard belongs to, such as <c>t</c> or <c>dbo.Assets</c>.</param>
    /// <returns>A new <see cref="ColumnReferenceExpression"/> with the wildcard type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="qualifier"/> is null.</exception>
    /// <exception cref="ArgumentException">The qualifier is not a plain dotted name of at most three parts.</exception>
    public static ColumnReferenceExpression Star(string qualifier)
    {
        ArgumentNullException.ThrowIfNull(qualifier);
        var parts = Names.Parse(qualifier, nameof(qualifier), Names.MaxParts - 1);
        CheckUnquotedWords(parts, nameof(qualifier));
        var column = ColumnFromParts(parts);
        column.ColumnType = ColumnType.Wildcard;
        return column;
    }

    /// <summary>An identifier for an alias, from a name such as <c>total</c> or <c>[Total Sales]</c>.</summary>
    /// <param name="name">A single name. An unquoted reserved word is refused.</param>
    /// <returns>A new <see cref="Identifier"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not one plain name, or is an unquoted reserved word.</exception>
    public static Identifier Id(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var parts = Names.Parse(name, nameof(name), maxParts: 1);
        CheckUnquotedWords(parts, nameof(name));
        return parts[0];
    }

    /// <summary>
    /// The NULL literal, such as the <c>NULL</c> in <c>WHEN x IS NULL THEN NULL</c>. A property, as in Oracle Fluent.
    /// </summary>
    public static NullLiteral Null => new() { Value = "NULL" };

    /// <summary>A bind variable such as <c>@id</c>. The name may be given with or without its <c>@</c>.</summary>
    /// <param name="name">The variable name, such as <c>id</c> or <c>@id</c>.</param>
    /// <returns>A new <see cref="VariableReference"/> whose name is <c>@</c> followed by the name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The name is not a valid variable name, such as <c>1x</c> or <c>@@ROWCOUNT</c>.</exception>
    public static VariableReference Bind(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bare = name.StartsWith('@') ? name[1..] : name;
        var text = "@" + bare;
        // ScriptDom reads @1x as a variable, but SQL Server names start with a letter or an underscore.
        var startsWell = bare.Length > 0 && (char.IsLetter(bare[0]) || bare[0] == '_');
        // SQL Server refuses a variable name longer than 128 characters (Msg 103).
        if (text.Length > 128) throw new ArgumentException($"'{name}' is longer than 128 characters, the most SQL Server allows for a variable name (Msg 103).", nameof(name));
        if (!startsWell || Names.ParseSingleItem(text) is not VariableReference variable || variable.Name != text)
            throw new ArgumentException($"'{name}' is not a bind variable name.", nameof(name));
        return variable;
    }

    /// <summary>
    /// Parses a scalar expression with ScriptDom. This is the only factory that takes SQL text. It parses scalar expressions only, so a
    /// condition such as <c>a = 1</c> is not accepted; build it with <see cref="ExpressionExtensions.Eq(ScalarExpression, ScalarExpression)"/>.
    /// </summary>
    /// <param name="sql">The expression text, such as <c>GREATEST(a, b)</c>.</param>
    /// <returns>The parsed expression, as ScriptDom's parser builds it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sql"/> is null.</exception>
    /// <exception cref="ArgumentException">The text is not a scalar expression.</exception>
    public static ScalarExpression Expr(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var expression = new TSql170Parser(true).ParseExpression(new StringReader(sql), out var errors);
        if (errors.Count > 0 || expression is null)
            throw new ArgumentException($"'{sql}' is not a valid SQL expression: {(errors.Count > 0 ? errors[0].Message : "nothing was parsed")}.", nameof(sql));
        return expression;
    }

    /// <summary>Refuses an unquoted part that is a reserved word. The parser already refuses most of them, so this is the check that makes it certain.</summary>
    private static void CheckUnquotedWords(List<Identifier> parts, string paramName)
    {
        foreach (var part in parts)
        {
            if (part.QuoteType == QuoteType.NotQuoted) ReservedWords.Check(part.Value, paramName);
        }
    }

    private static ColumnReferenceExpression ColumnFromParts(List<Identifier> parts)
    {
        var multi = new MultiPartIdentifier();
        foreach (var part in parts) multi.Identifiers.Add(part);
        return new ColumnReferenceExpression { ColumnType = ColumnType.Regular, MultiPartIdentifier = multi };
    }
}
