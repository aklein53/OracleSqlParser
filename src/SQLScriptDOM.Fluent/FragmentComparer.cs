using System.Collections;
using System.Reflection;
using System.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// Compares two ScriptDom trees by structure: node types, every compared property, list contents, and values.
/// Position and token properties are ignored (see <c>FragmentShape.IgnoredProperties</c>). Keyword spelling is compared
/// ignoring case (see <c>FragmentShape.KeywordTextRules</c>); everything else counts, including quoting and identifier
/// case, and a null child differs from an empty list.
/// </summary>
public static class FragmentComparer
{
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
        return CompareFragment(a, b, new StringBuilder(root), ignoreCase: false);
    }

    private static string? CompareFragment(TSqlFragment? a, TSqlFragment? b, StringBuilder path, bool ignoreCase)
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
            var childIgnoreCase = ignoreCase || FragmentShape.IsKeywordText(a, property);
            var difference = CompareProperty(type, property, a, b, path, childIgnoreCase);
            path.Length = mark;
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    private static string? CompareProperty(Type fragmentType, PropertyInfo property, TSqlFragment a, TSqlFragment b, StringBuilder path, bool ignoreCase)
    {
        var kind = FragmentShape.Classify(property);
        var valueA = property.GetValue(a);
        var valueB = property.GetValue(b);
        switch (kind)
        {
            case PropertyKind.Fragment:
                return CompareFragment((TSqlFragment?)valueA, (TSqlFragment?)valueB, path, ignoreCase);

            case PropertyKind.FragmentList:
                return CompareList(valueA, valueB, path, ignoreCase);

            case PropertyKind.Text:
                // A quoted identifier is a user name even inside a keyword scope, so it stays case-sensitive.
                var caseInsensitive = ignoreCase && !(a is Identifier { QuoteType: not QuoteType.NotQuoted });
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

    private static string? CompareList(object? valueA, object? valueB, StringBuilder path, bool ignoreCase)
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
            var difference = CompareFragment(itemsA[i], itemsB[i], path, ignoreCase);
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
