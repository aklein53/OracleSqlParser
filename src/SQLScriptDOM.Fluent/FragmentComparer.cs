using System.Collections;
using System.Reflection;
using System.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Compares two ScriptDom trees by structure: node types, every compared property, list contents, and values.
/// Position and token properties are ignored (see <c>FragmentShape.IgnoredProperties</c>). Keyword spelling is compared
/// ignoring case in the places listed in <c>FragmentShape.KeywordTextRules</c>; everything else counts, including quoting
/// and identifier case, and a null child differs from an empty list.
/// </summary>
/// <remarks>
/// <para>Builder rules that follow from this comparer. A builder that breaks one of them builds a tree that does not
/// round-trip.</para>
/// <list type="bullet">
/// <item><description>Emit built-in data type names unquoted. <c>[int]</c> and <c>int</c> are different trees (QuoteType
/// differs), and the generator prints a bracketed built-in type name without brackets.</description></item>
/// <item><description>Keep option lists in the order the builder gives them. List order is compared. The generator prints
/// CREATE QUEUE options in a fixed order, so a QUEUE builder must not rely on its own order.</description></item>
/// <item><description>Use the canonical node type for each function. A FunctionCall named COALESCE parses back as a
/// CoalesceExpression, not a FunctionCall. Hand-built FunctionCall nodes with these names parse back as the node shown:
/// COALESCE (CoalesceExpression), NULLIF (NullIfExpression), LEFT (LeftFunctionCall), RIGHT (RightFunctionCall). Any other
/// name stays a FunctionCall (for example ISNULL, FORMAT, GREATEST, LEAST, CHOOSE). These forms have their own syntax,
/// and a FunctionCall with the plain call form does not print: CAST (CastCall), CONVERT (ConvertCall), TRY_CAST
/// (TryCastCall), TRY_CONVERT (TryConvertCall), PARSE (ParseCall), TRY_PARSE (TryParseCall), IIF (IIfCall). Also
/// NEXT VALUE FOR (NextValueForExpression) and AT TIME ZONE (AtTimeZoneCall). The tests are in
/// <c>SpecialisedFunctionTests</c>.</description></item>
/// <item><description>Collation names are compared case-sensitively, so build the collation name exactly as it will be
/// printed.</description></item>
/// </list>
/// </remarks>
public static class FragmentComparer
{
    /// <summary>Which text comparison a property gets. Only keyword places are case-insensitive.</summary>
    private enum CaseScope
    {
        Sensitive,

        /// <summary>A data type name (SchemaObjectName). Its last identifier is the base name.</summary>
        TypeName,

        /// <summary>The base identifier of a data type name. Case-insensitive only when unquoted.</summary>
        TypeNameLast,

        /// <summary>A keyword literal. Its text is case-insensitive.</summary>
        LiteralText,
    }

    /// <summary>True when the two trees are structurally identical. Two nulls are equal; one null is not.</summary>
    /// <exception cref="NotSupportedException">A compared property has a type the comparer does not model.</exception>
    public static bool StructurallyEqual(TSqlFragment? a, TSqlFragment? b) => FirstDifference(a, b) is null;

    /// <summary>
    /// The path to the first difference between two trees, as <c>Path: a vs b</c>, or null when the trees are equal.
    /// The path starts with the root type name and continues with property names and list indexes.
    /// </summary>
    /// <exception cref="NotSupportedException">A compared property has a type the comparer does not model.</exception>
    public static string? FirstDifference(TSqlFragment? a, TSqlFragment? b)
    {
        var root = a?.GetType().Name ?? b?.GetType().Name ?? "null";
        return CompareFragment(a, b, new StringBuilder(root), CaseScope.Sensitive);
    }

    private static string? CompareFragment(TSqlFragment? a, TSqlFragment? b, StringBuilder path, CaseScope scope)
    {
        if (a is null && b is null)
        {
            return null;
        }

        if (a is null || b is null)
        {
            return Difference(path, Describe(a), Describe(b));
        }

        var type = a.GetType();
        if (type != b.GetType())
        {
            return Difference(path, type.Name, b.GetType().Name);
        }

        foreach (var property in FragmentShape.Properties(type))
        {
            var mark = path.Length;
            path.Append('.').Append(property.Name);
            var difference = CompareProperty(type, property, a, b, path, scope, ChildScope(a, property, scope));
            path.Length = mark;
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    /// <summary>The case scope of one property, given the scope of its owner.</summary>
    private static CaseScope ChildScope(TSqlFragment owner, PropertyInfo property, CaseScope ownerScope)
    {
        switch (FragmentShape.KeywordRuleFor(owner, property)?.Place)
        {
            case KeywordPlace.TypeName:
                return CaseScope.TypeName;
            case KeywordPlace.LiteralText:
                return CaseScope.LiteralText;
        }

        // Inside a data type name, only the base identifier can be keyword text. Its qualifiers stay case-sensitive.
        if (ownerScope == CaseScope.TypeName && owner is SchemaObjectName)
        {
            return property.Name switch
            {
                "BaseIdentifier" => CaseScope.TypeNameLast,
                "Identifiers" => CaseScope.TypeName,
                _ => CaseScope.Sensitive,
            };
        }

        return CaseScope.Sensitive;
    }

    private static string? CompareProperty(Type fragmentType, PropertyInfo property, TSqlFragment a, TSqlFragment b, StringBuilder path, CaseScope ownScope, CaseScope childScope)
    {
        var kind = FragmentShape.Classify(property);
        var valueA = property.GetValue(a);
        var valueB = property.GetValue(b);
        switch (kind)
        {
            case PropertyKind.Fragment:
                return CompareFragment((TSqlFragment?)valueA, (TSqlFragment?)valueB, path, childScope);

            case PropertyKind.FragmentList:
                return CompareList(valueA, valueB, path, childScope);

            case PropertyKind.Text:
                var caseInsensitive = IsCaseInsensitive(a, property, ownScope);
                var textA = (string?)valueA;
                var textB = (string?)valueB;
                var comparison = caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                return string.Equals(textA, textB, comparison)
                    ? null
                    : Difference(path, QuoteText(textA), QuoteText(textB));

            case PropertyKind.Value:
                return Equals(valueA, valueB) ? null : Difference(path, Describe(valueA), Describe(valueB));

            default:
                throw FragmentShape.Unsupported(fragmentType, property);
        }
    }

    private static bool IsCaseInsensitive(TSqlFragment owner, PropertyInfo property, CaseScope scope)
    {
        switch (scope)
        {
            case CaseScope.TypeNameLast:
                // The base identifier of a type name: keyword text only when it is unquoted.
                return owner is Identifier { QuoteType: QuoteType.NotQuoted };
            case CaseScope.LiteralText:
                return true;
        }

        return FragmentShape.KeywordRuleFor(owner, property)?.Place == KeywordPlace.DirectText;
    }

    private static string? CompareList(object? valueA, object? valueB, StringBuilder path, CaseScope scope)
    {
        if (valueA is null || valueB is null)
        {
            return valueA is null && valueB is null ? null : Difference(path, Describe(valueA), Describe(valueB));
        }

        var itemsA = ((IEnumerable)valueA).Cast<TSqlFragment?>().ToList();
        var itemsB = ((IEnumerable)valueB).Cast<TSqlFragment?>().ToList();
        if (itemsA.Count != itemsB.Count)
        {
            return Difference(path, $"{itemsA.Count} items", $"{itemsB.Count} items");
        }

        for (var i = 0; i < itemsA.Count; i++)
        {
            var mark = path.Length;
            path.Append('[').Append(i).Append(']');
            // Within a type name, only the last identifier is the base name.
            var itemScope = scope == CaseScope.TypeName && i == itemsA.Count - 1 ? CaseScope.TypeNameLast : CaseScope.Sensitive;
            var difference = CompareFragment(itemsA[i], itemsB[i], path, itemScope);
            path.Length = mark;
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    private static string Difference(StringBuilder path, string a, string b) => $"{path}: {a} vs {b}";

    private static string QuoteText(string? text) => text is null ? "null" : $"'{text}'";

    private static string Describe(object? value) => value switch
    {
        null => "null",
        TSqlFragment fragment => fragment.GetType().Name,
        _ => value.ToString() ?? "null",
    };
}
