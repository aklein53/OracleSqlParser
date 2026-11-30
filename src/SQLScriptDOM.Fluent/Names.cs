using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Reads and checks names given as strings, with ScriptDom's own parser, so quoting and folding never drift from the parser.</summary>
internal static class Names
{
    /// <summary>The most parts a column or table name can have: server, database, schema and object.</summary>
    internal const int MaxParts = 4;

    /// <summary>
    /// Parses a dotted name such as <c>e.sal</c>, <c>dbo.[Order Lines]</c> or <c>"MixedCase"</c>. Each part is unquoted, <c>[...]</c>
    /// or <c>"..."</c>. The parts keep their spelling and quote type, and carry no token positions.
    /// </summary>
    /// <remarks>
    /// The text is parsed as <c>SELECT &lt;name&gt;</c>. It must read as one plain column reference that covers all of the text, so a
    /// trailing alias, a semicolon, a second item or a wildcard is refused. Comments are refused too, since the parser would drop them.
    /// </remarks>
    /// <exception cref="ArgumentException">The text is not a plain dotted name, or has more than <paramref name="maxParts"/> parts.</exception>
    internal static List<Identifier> Parse(string name, string paramName, int maxParts = MaxParts)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);
        var text = name.Trim();
        if (text.Length == 0) throw new ArgumentException("A name is required.", paramName);
        RejectComments(text, name, paramName);

        var tree = new TSql170Parser(true).Parse(new StringReader("SELECT " + text), out var errors);
        if (errors.Count > 0)
            throw new ArgumentException($"'{name}' is not a valid name: {errors[0].Message}", paramName);

        var column = PlainColumn(tree) ?? throw new ArgumentException($"'{name}' is not a plain name made of identifiers, separated by dots.", paramName);
        if (column.ColumnType != ColumnType.Regular)
            throw new ArgumentException($"'{name}' is a wildcard. Use Sql.Star for '*' or 't.*'.", paramName);

        var identifiers = column.MultiPartIdentifier.Identifiers;
        if (identifiers.Count == 0 || identifiers.Count > maxParts)
            throw new ArgumentException($"'{name}' has {identifiers.Count} parts; a name here may have 1 to {maxParts}.", paramName);
        foreach (var part in identifiers)
        {
            if (string.IsNullOrEmpty(part.Value))
                throw new ArgumentException($"'{name}' has an empty name part.", paramName);
        }

        return [.. identifiers.Select(CopyIdentifier)];
    }

    /// <summary>
    /// Returns the column reference of <c>SELECT name</c> when the whole text is that one column, with no alias, no other clause and no
    /// other item. The text is consumed when the column's first and last tokens are the first and last significant tokens after SELECT.
    /// </summary>
    private static ColumnReferenceExpression? PlainColumn(TSqlFragment? tree)
    {
        if (tree is not TSqlScript { Batches.Count: 1 } script || script.Batches[0].Statements.Count != 1) return null;
        if (script.Batches[0].Statements[0] is not SelectStatement { QueryExpression: QuerySpecification spec, WithCtesAndXmlNamespaces: null } select) return null;
        if (select.ComputeClauses.Count > 0 || select.OptimizerHints.Count > 0 || select.Into is not null) return null;
        if (spec.SelectElements.Count != 1 || spec.FromClause is not null || spec.WhereClause is not null) return null;
        if (spec.SelectElements[0] is not SelectScalarExpression { ColumnName: null, Expression: ColumnReferenceExpression column }) return null;

        // Significant tokens: everything except white space, comments and the end-of-file token. The first is SELECT.
        var significant = new List<int>();
        for (var i = 0; i < tree.ScriptTokenStream.Count; i++)
        {
            switch (tree.ScriptTokenStream[i].TokenType)
            {
                case TSqlTokenType.WhiteSpace:
                case TSqlTokenType.SingleLineComment:
                case TSqlTokenType.MultilineComment:
                case TSqlTokenType.EndOfFile:
                    continue;
                default:
                    significant.Add(i);
                    break;
            }
        }

        if (significant.Count < 2) return null;
        return column.FirstTokenIndex == significant[1] && column.LastTokenIndex == significant[^1] ? column : null;
    }

    /// <summary>
    /// The expression of <c>SELECT text</c> when the text is one plain select item, or null. Used for text that must be exactly one
    /// token, such as a bind variable, and the caller checks the result's shape.
    /// </summary>
    internal static ScalarExpression? ParseSingleItem(string text)
    {
        var tree = new TSql170Parser(true).Parse(new StringReader("SELECT " + text), out var errors);
        if (errors.Count > 0 || tree is not TSqlScript { Batches.Count: 1 } script || script.Batches[0].Statements.Count != 1) return null;
        if (script.Batches[0].Statements[0] is not SelectStatement { QueryExpression: QuerySpecification { SelectElements.Count: 1, FromClause: null, WhereClause: null } spec })
            return null;
        return spec.SelectElements[0] is SelectScalarExpression { ColumnName: null } item ? item.Expression : null;
    }

    /// <summary>Makes a copy of an identifier with its value and quote type only, so the copy carries no token positions.</summary>
    internal static Identifier CopyIdentifier(Identifier source) => new() { Value = source.Value, QuoteType = source.QuoteType };

    /// <summary>Rejects <c>--</c> or <c>/*</c> outside a quoted name: the parser would drop the rest of the text.</summary>
    internal static void RejectComments(string text, string original, string paramName)
    {
        char? closer = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (closer is not null)
            {
                if (c == closer) closer = null;
                continue;
            }

            if (c == '"') closer = '"';
            else if (c == '[') closer = ']';
            else if (i + 1 < text.Length && ((c == '-' && text[i + 1] == '-') || (c == '/' && text[i + 1] == '*')))
                throw new ArgumentException($"'{original}' contains a comment. Names cannot contain comments.", paramName);
        }
    }

    /// <summary>
    /// Checks one identifier before it is printed. The part is printed with its quote type, read back with the parser, and must read as the
    /// same single identifier. An unquoted part must also not be a reserved word.
    /// </summary>
    internal static void ValidatePart(Identifier part, string paramName)
    {
        if (part.Value is null) throw new ArgumentException("A name part has no value.", paramName);
        if (part.Value.Length == 0) throw new ArgumentException("A name part cannot be empty.", paramName);
        var printed = Quote(part.Value, part.QuoteType);
        var read = Parse(printed, paramName, maxParts: 1);
        if (read.Count != 1 || read[0].Value != part.Value || read[0].QuoteType != part.QuoteType)
            throw new ArgumentException($"'{printed}' does not read back as the name part '{part.Value}'.", paramName);
        if (part.QuoteType == QuoteType.NotQuoted) ReservedWords.Check(part.Value, paramName);
    }

    /// <summary>The text of one name part with its quote type: brackets double a <c>]</c>, and double quotes double a <c>"</c>.</summary>
    internal static string Quote(string value, QuoteType quoteType) => quoteType switch
    {
        QuoteType.SquareBracket => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]",
        QuoteType.DoubleQuote => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"",
        _ => value,
    };
}
