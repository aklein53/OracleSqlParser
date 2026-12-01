namespace OracleSqlParser.Fluent;

public static partial class Sql
{
    /// <summary>A <c>SELECT</c> of named columns, such as <c>e.name</c>. <c>*</c> and <c>q.*</c> become star items.</summary>
    /// <param name="columns">Column names, not SQL text. Use <see cref="Expr"/> or <c>Func</c> for expressions.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is null, or a name in it is null.</exception>
    /// <exception cref="ArgumentException">A name is not a plain name, or no name is given, or a bare <c>*</c> is combined with another item.</exception>
    /// <exception cref="ArgumentException">A name part is an unquoted reserved word, which the expression-name rules refuse (see <see cref="Sql.Col(string)"/>): ROWID, ROWNUM, SYSDATE, UID, USER and LEVEL are allowed only as a bare name.</exception>
    public static SelectStatement Select(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        return NewSelect(columns.Select(c => SelectItems.FromName(c, nameof(columns))).ToList(), nameof(columns));
    }

    /// <summary>A <c>SELECT</c> of expressions, such as <c>Sql.Col("e.sal").Times(Sql.Lit(12))</c>. A bare star becomes a star item.</summary>
    /// <param name="expressions">The select list, in order.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expressions"/> is null, or an expression in it is null.</exception>
    /// <exception cref="ArgumentException">No expression is given, or a bare <c>*</c> is combined with another item.</exception>
    public static SelectStatement Select(params Expression[] expressions)
    {
        ArgumentNullException.ThrowIfNull(expressions);
        if (expressions.Any(e => e is null)) throw new ArgumentNullException(nameof(expressions), "A select item is null.");
        return NewSelect(expressions.Select(SelectItems.FromExpression).ToList(), nameof(expressions));
    }

    /// <summary>A <c>SELECT</c> of ready-made select items, such as <c>Sql.Col("a").As("x")</c>.</summary>
    /// <param name="items">The select list, in order. The nodes are used as-is.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null, or an item in it is null.</exception>
    /// <exception cref="ArgumentException">No item is given, or a bare <c>*</c> is combined with another item.</exception>
    public static SelectStatement Select(params SelectItem[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Any(i => i is null)) throw new ArgumentNullException(nameof(items), "A select item is null.");
        return NewSelect([.. items], nameof(items));
    }

    /// <summary>
    /// A <c>SELECT</c> whose items are a mix of expressions and select items, such as
    /// <c>Sql.Select(Sql.Col("e.name"), Sql.Col("e.sal").Times(Sql.Lit(12)).As("annual"))</c>. Each expression is converted as
    /// <see cref="Select(Expression[])"/> converts it, and each select item is used as-is. Calls with only expressions or only
    /// select items still bind to those overloads.
    /// </summary>
    /// <param name="items">The select list, in order: each an <see cref="Expression"/> or a <see cref="SelectItem"/>.</param>
    /// <returns>A new <see cref="SelectStatement"/> whose body is a <see cref="QuerySpecification"/>.</returns>
    /// <exception cref="ArgumentNullException">The array or an item is null.</exception>
    /// <exception cref="ArgumentException">An item is neither an expression nor a select item, no item is given, or a bare <c>*</c> is combined with another item.</exception>
    public static SelectStatement Select(params SqlNode[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Any(i => i is null)) throw new ArgumentNullException(nameof(items), "A select item is null.");
        var list = new List<SelectItem>(items.Length);
        foreach (var node in items)
        {
            list.Add(node switch
            {
                SelectItem item => item,
                Expression expression => SelectItems.FromExpression(expression),
                _ => throw new ArgumentException(
                    $"A select item must be an expression or a select item, not a {node.GetType().Name}.", nameof(items)),
            });
        }
        return NewSelect(list, nameof(items));
    }

    private static SelectStatement NewSelect(List<SelectItem> items, string paramName)
    {
        if (items.Count == 0) throw new ArgumentException("A SELECT list needs at least one item.", paramName);
        if (SelectItems.MixesBareStar(items)) throw new ArgumentException("A bare * cannot be combined with other select items; use a qualified star such as t.* instead.", paramName);
        return new SelectStatement { Body = new QuerySpecification { SelectList = items } };
    }
}

/// <summary>
/// Bare-star rules for select items. Oracle 19c to 23ai reject a bare <c>*</c> beside other items, so the builders refuse it. T-SQL
/// (SQL Server) accepts <c>SELECT *, x</c>, which is why the T-SQL twin only reports the same shape.
/// </summary>
public static class SelectItemExtensions
{
    /// <summary>
    /// True for a bare <c>*</c>: an unqualified star select item. Oracle 19c to 23ai reject a bare <c>*</c> beside other select items, so
    /// it can only be the whole select list. A qualified <c>t.*</c> is not a bare star and may sit beside other items.
    /// </summary>
    /// <param name="item">The select item.</param>
    /// <returns>True when the item is a bare <c>*</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    public static bool IsBareStar(this SelectItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item is StarSelectItem { Qualifier.Count: 0 };
    }

    /// <summary>
    /// True when the list holds more than one item and one of them is a bare <c>*</c>. Oracle 19c to 23ai reject that shape, and the
    /// builders refuse it. A qualified <c>t.*</c> beside other items is fine.
    /// </summary>
    /// <param name="items">The select items, in any collection. They are enumerated once.</param>
    /// <returns>True when a bare <c>*</c> sits beside another item.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null, or an item in it is null.</exception>
    public static bool MixesBareStar(this IEnumerable<SelectItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        int count = 0;
        bool bare = false;
        foreach (var item in items)
        {
            count++;
            if (item.IsBareStar()) bare = true;
        }
        return count > 1 && bare;
    }
}

/// <summary>Turns select-list names and expressions into select items, the way the parser builds them.</summary>
internal static class SelectItems
{
    /// <summary>True when a list holds a bare <c>*</c> together with another item, which Oracle rejects. A qualified <c>t.*</c> is fine.</summary>
    internal static bool MixesBareStar(IReadOnlyList<SelectItem> items) => items.MixesBareStar();

    /// <summary>
    /// A name item: <c>*</c> is a plain star, <c>q.*</c> a qualified star, and anything else a column reference read by
    /// <see cref="Names"/>.
    /// </summary>
    internal static SelectItem FromName(string name, string paramName)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);
        var text = name.Trim();
        if (text == "*") return new StarSelectItem();
        // Spaces around the dot are allowed, as they are in any name (e . * is e.*).
        int dot = text.LastIndexOf('.');
        if (dot >= 0 && text[(dot + 1)..].Trim() == "*")
        {
            var qualifier = Names.Parse(text[..dot], paramName);
            ReservedWords.CheckStarQualifier(qualifier, paramName);
            return new StarSelectItem { Qualifier = qualifier };
        }
        var parts = Names.Parse(name, paramName);
        ReservedWords.CheckExpressionColumn(parts, paramName);
        return new ExpressionSelectItem { Expression = new ColumnReference { Parts = parts } };
    }

    /// <summary>An expression item. A bare <see cref="StarExpression"/> becomes a star item, as the parser builds it.</summary>
    internal static SelectItem FromExpression(Expression expression) => expression switch
    {
        StarExpression star => new StarSelectItem { Qualifier = [.. star.Qualifier] },
        _ => new ExpressionSelectItem { Expression = expression },
    };
}
